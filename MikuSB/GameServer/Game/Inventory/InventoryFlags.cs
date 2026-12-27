using MikuSB.Database.Inventory;
using MikuSB.Enums.Item;
using MikuSB.Data;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Inventory;

internal static class InventoryFlags
{
    // Old saves may have a stale cursor, or a dictionary key different from the
    // ID sent to the client. Reserve both before any grant snapshots the cursor.
    internal static void RepairNextUniqueUid(PlayerInstance player)
    {
        const uint first = 100_000;
        var bag = player.InventoryManager.InventoryData;
        uint highest = first - 1;
        List<uint>? occupied = null;

        void Visit(uint id)
        {
            highest = Math.Max(highest, id);
            occupied?.Add(id);
        }
        void Scan<T>(Dictionary<uint, T> entries) where T : BaseGameItemInfo
        {
            foreach (var (key, item) in entries)
            {
                Visit(key);
                if (item != null && item.UniqueId != key) Visit(item.UniqueId);
            }
        }
        void ScanAll()
        {
            Scan(bag.Items);
            Scan(bag.Weapons);
            Scan(bag.SupportCards);
            Scan(bag.Skins);
            foreach (var role in player.CharacterManager.CharacterData.Characters) Visit(role.Guid);
        }

        ScanAll();
        if (Math.Max(highest, bag.NextUniqueUid) < uint.MaxValue - first)
        {
            bag.NextUniqueUid = Math.Max(bag.NextUniqueUid, highest + 1);
            return;
        }

        // Near uint overflow, choose the widest free run. Multi-item grants and
        // their rollback loops advance through consecutive IDs.
        occupied = [uint.MaxValue];
        ScanAll();
        occupied.Sort();
        uint start = first, longest = 0;
        foreach (var used in occupied)
        {
            if (used < start) continue;
            if (used - start > longest)
            {
                longest = used - start;
                bag.NextUniqueUid = start;
            }
            if (used == uint.MaxValue) break;
            start = used + 1;
        }
    }

    internal static BaseGameItemInfo? Find(InventoryData bag, uint id)
    {
        if (bag.Items.TryGetValue(id, out var item))
            return GameData.WeaponParts.IsDisabled(item.TemplateId) ? null : item;
        if (bag.Weapons.TryGetValue(id, out var weapon)) return weapon;
        if (bag.SupportCards.TryGetValue(id, out var card)) return card;
        return bag.Skins.GetValueOrDefault(id);
    }

    internal static bool Protected(BaseGameItemInfo item) =>
        item.Expiration != 0 && item is GrowableItemInfo or GameSupportCardInfo ||
        (item.Flag & (ItemFlagEnum.FLAG_LOCK | ItemFlagEnum.FLAG_USE)) != 0 ||
        item is GrowableItemInfo { IsLocked: true } or GrowableItemInfo { EquipAvatarId: > 0 };

    internal static bool Equipped(PlayerInstance player, uint id) =>
        player.CharacterManager.CharacterData.Characters.Any(c =>
            c.WeaponUniqueId == id || c.SupportSlots.ContainsValue(id));

    internal static bool Update(PlayerInstance player, NtfSyncPlayer sync, uint id, ItemFlagEnum mask, bool set)
    {
        if (id == 0) return false;
        var item = Find(player.InventoryManager.InventoryData, id);
        if (item != null)
        {
            var value = set ? item.Flag | mask : item.Flag & ~mask;
            if (mask == ItemFlagEnum.FLAG_LOCK && item is GrowableItemInfo equipment) equipment.IsLocked = set;
            if (value == item.Flag) return true;
            item.Flag = value;
            sync.Items.Add(item is GameWeaponInfo weapon
                ? player.InventoryManager.InventoryData.VisibleWeapon(weapon) : item.ToProto());
            return true;
        }
        if (mask != ItemFlagEnum.FLAG_READED || player.CharacterManager.GetCharacterByGUID(id) is not { } role)
            return false;
        var flag = set ? role.Flag | mask : role.Flag & ~mask;
        if (flag != role.Flag)
        {
            role.Flag = flag;
            sync.Items.Add(role.ToProto());
        }
        return true;
    }
}
