using System.Collections.Concurrent;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database.Character;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Game.Support;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Community;

internal static class MailEquipment
{
    // These inventory methods do not expose the resource's Close flag. Index only the
    // requested table, so even a correctly shaped GDPL cannot unlock a disabled item.
    private static readonly ConcurrentDictionary<(string Root, string Name), HashSet<ulong>> Open = new();

    private static bool Listed(string table, ulong template) =>
        Open.GetOrAdd((OfflineActivityState.ResourceRoot, table), static key =>
            LocalTables.Rows("item/templates/" + key.Name).Where(r => LocalTables.Value(r, "Close") == 0)
                .Select(r => GameResourceTemplateId.FromGdpl(LocalTables.Value(r, "Genre"),
                    LocalTables.Value(r, "Detail"), LocalTables.Value(r, "Particular"), LocalTables.Value(r, "Level")))
                .ToHashSet()).Contains(template);

    internal static CardExcel? Character(SimpleItem item) => GameData.CardData.Values.FirstOrDefault(c =>
        c.Genre == 1 && c.Detail == item.D && c.Particular == item.P && c.Level == item.L);

    private static bool Weapon(uint d, uint p, uint l) => GameData.WeaponData.Values.Any(w =>
        w.Genre == 2 && w.Detail == d && w.Particular == p && w.Level == l && !w.IsClosed);

    internal static bool CanGrant(SimpleItem item, ulong template)
    {
        if (item.Count > 64 || item.Count != 1 && item.G is not (2 or 3)) return false;
        return item.G switch
        {
            1 => Character(item)?.DefaultWeaponGPDL is [2, var d, var p, var l] && Weapon(d, p, l) &&
                GameData.CardSkinData.Values.Any(s => s.Genre == 7 && s.Detail == item.D &&
                    s.Particular == item.P && s.Level == item.L),
            2 => Weapon(item.D, item.P, item.L),
            3 => GameData.SupportCardData.FirstOrDefault(c => c.TemplateId == template) is { IsClosed: false } card &&
                card.AffixPool.Count >= card.InitialAffixCount && card.AffixPool.Take(card.InitialAffixCount)
                    .All(id => GameData.SupportAffixPoolData.TryGetValue(id, out var pool) && pool.Groups.Any()),
            6 => Listed("weapon_parts", template),
            7 => Listed("card_skin", template),
            8 => Listed("dorm_gift", template),
            >= 9 and <= 16 => Listed("profile", template),
            17 => Listed("weapon_skin", template),
            19 => Listed("manifestation", template),
            20 => Listed("card_skin_parts", template),
            22 or 23 => GameData.HousePhotoTemplates.Contains(template),
            24 => Listed("ar_item", template),
            25 => Listed("call_item", template),
            _ => false
        };
    }

    private static bool Free(PlayerInstance player, uint uid) => uid is > 0 and < uint.MaxValue &&
        InventoryFlags.Find(player.InventoryManager.InventoryData, uid) == null &&
        player.CharacterManager.GetCharacterByGUID(uid) == null;

    internal static async Task<bool> Grant(PlayerInstance player, NtfSyncPlayer sync, SimpleItem item, ulong template, Random roll)
    {
        if (item.G == 1) return await AddCharacter(player, sync, item, template);
        var manager = player.InventoryManager;
        for (var i = 0; i < item.Count; i++)
        {
            var uid = manager.InventoryData.NextUniqueUid;
            if (!Free(player, uid)) return false;
            var before = sync.Items.Count;
            if (item.G == 3)
            {
                var card = await manager.AddSupportCardItem(item.D, item.P, item.L, sendPacket: false, random: roll);
                var config = GameData.SupportCardData.First(c => c.TemplateId == template);
                if (card == null || !Enumerable.Range(1, config.InitialAffixCount)
                        .All(slot => SupportAffixStateService.HasAffix(card, slot))) return false;
                if (config.InitialAffixCount == 2)
                {
                    var first = SupportAffixStateService.GetAffix(card, 1).AffixId;
                    if (SupportAffixStateService.GetAffix(card, 2).AffixId == first)
                    {
                        var (other, tier) = SupportAffixService.GenerateRandomAffix(config.AffixPool[1], [first], roll);
                        if (other == 0 || other == first || tier == 0) return false;
                        SupportAffixStateService.SetAffix(card, 2, other, tier);
                    }
                }
                sync.Items.Add(card.ToProto());
            }
            else await RewardGrant.GrantAsync(player, sync, [item.G, item.D, item.P, item.L, 1]);
            if (sync.Items.Count != before + 1 || sync.Items[^1].Id != uid ||
                manager.InventoryData.NextUniqueUid != uid + 1 ||
                InventoryFlags.Find(manager.InventoryData, uid) is not { ItemCount: 1 } awarded ||
                awarded.TemplateId != template || awarded.UniqueId != uid) return false;
        }
        return true;
    }

    // CharacterManager.AddCharacter pushes the default gear immediately. Stage it here so
    // a failed mail transaction cannot leak a weapon or a skin to the client.
    private static async Task<bool> AddCharacter(PlayerInstance player, NtfSyncPlayer sync, SimpleItem item, ulong template)
    {
        var roster = player.CharacterManager.CharacterData;
        var manager = player.InventoryManager;
        var guid = roster.NextCharacterGuid;
        var weaponId = manager.InventoryData.NextUniqueUid;
        var card = Character(item);
        if (card?.DefaultWeaponGPDL is not [2, var detail, var part, var level] ||
            !Free(player, guid) || !Free(player, weaponId) || weaponId == guid ||
            player.CharacterManager.GetCharacter(template) != null) return false;
        var basic = await manager.AddWeaponItem(ItemTypeEnum.TYPE_WEAPON, detail, part, level, sendPacket: false);
        if (basic == null || basic.UniqueId != weaponId) return false;
        var skin = manager.GetSkinItemGDPL(ItemTypeEnum.TYPE_CARD_SKIN, item.D, item.P, item.L);
        if (skin == null)
        {
            var skinId = manager.InventoryData.NextUniqueUid;
            if (!Free(player, skinId) || skinId == guid) return false;
            skin = await manager.AddSkinItem(ItemTypeEnum.TYPE_CARD_SKIN, item.D, item.P, item.L, sendPacket: false);
            if (skin == null || skin.UniqueId != skinId) return false;
            sync.Items.Add(skin.ToProto());
        }
        if (skin.UniqueId == 0 || manager.GetSkinItem(skin.UniqueId) != skin || skin.Expiration != 0) return false;
        var character = new CharacterInfo
        {
            Guid = roster.NextCharacterGuid++, TemplateId = template, Level = 1, Break = card.InitBreak,
            Timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), WeaponUniqueId = weaponId, SkinId = skin.UniqueId
        };
        basic.EquipAvatarId = guid;
        roster.Characters.Add(character);
        sync.Items.Add(basic.ToProto());
        sync.Items.Add(character.ToProto());
        return true;
    }
}
