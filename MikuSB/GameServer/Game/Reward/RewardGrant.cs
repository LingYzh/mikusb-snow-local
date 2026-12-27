using System.Collections.Concurrent;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database;
using MikuSB.Database.Inventory;
using MikuSB.Database.Player;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Game.Reward;

public static class RewardGrant
{
    public const uint CashGroupId = 1;

    private static readonly ConcurrentDictionary<string, Dictionary<ulong, uint>> CashByResource = new();

    // The DLC token GDPLs exist only in cash/cash. A detail number is not a currency ID.
    internal static uint CashId(ulong templateId) =>
        CashByResource.GetOrAdd(OfflineActivityState.ResourceRoot, static _ =>
        {
            var ids = new Dictionary<ulong, uint>();
            foreach (var row in LocalTables.Rows("cash/cash"))
            {
                var id = LocalTables.Value(row, "ID");
                var parts = row["GDPL"]?.ToString().Split(',');
                if (id is 0 or > ushort.MaxValue || parts is not { Length: 4 } ||
                    parts[0] != "4" || !ushort.TryParse(parts[1], out var d) ||
                    !ushort.TryParse(parts[2], out var p) || !ushort.TryParse(parts[3], out var l)) continue;
                var key = GameResourceTemplateId.FromGdpl(4, d, p, l);
                if (!ids.TryAdd(key, id)) ids[key] = 0;
            }
            return ids;
        }).GetValueOrDefault(templateId);

    public static async Task GrantManyAsync(PlayerInstance player, NtfSyncPlayer sync, IEnumerable<IReadOnlyList<uint>> rewards)
    {
        var equipmentChanged = false;
        foreach (var reward in rewards)
        {
            var before = sync.Items.Count;
            await GrantAsync(player, sync, reward, 0);
            equipmentChanged |= sync.Items.Count != before && reward[0] is 1 or 2 or 3;
        }
        if (equipmentChanged)
            OfflineActivityQuests.RecordSevenDayInventory(player, sync);
    }

    public static Task GrantAsync(PlayerInstance player, NtfSyncPlayer sync, IReadOnlyList<uint> reward) =>
        GrantAsync(player, sync, reward, 0);

    private static async Task GrantAsync(PlayerInstance player, NtfSyncPlayer sync, IReadOnlyList<uint> reward,
        int boxDepth)
    {
        if (reward.Count < 4)
            return;

        var itemType = (ItemTypeEnum)reward[0];
        var detail = reward[1];
        var particular = reward[2];
        var level = reward[3];
        var count = reward.Count >= 5 ? Math.Max(1u, reward[4]) : 1u;

        switch (itemType)
        {
            case ItemTypeEnum.TYPE_CARD:
                for (var i = 0u; i < count; i++)
                {
                    var character = await player.CharacterManager.AddCharacter(itemType, detail, particular, level, sendPacket: false);
                    if (character != null)
                        sync.Items.Add(character.ToProto());
                }
                break;
            case ItemTypeEnum.TYPE_WEAPON:
                for (var i = 0u; i < count; i++)
                {
                    var weapon = await player.InventoryManager.AddWeaponItem(itemType, detail, particular, level, sendPacket: false);
                    if (weapon != null)
                        sync.Items.Add(weapon.ToProto());
                }
                break;
            case ItemTypeEnum.TYPE_SUPPORT:
                var before = sync.Items.Count;
                for (var i = 0u; i < count; i++)
                {
                    var support = await player.InventoryManager.AddSupportCardItem(detail, particular, level, sendPacket: false);
                    if (support != null)
                        sync.Items.Add(support.ToProto());
                }
                if (sync.Items.Count > before)
                    OfflineActivityQuests.RecordEvent(player, sync, 3, 3, (uint)(sync.Items.Count - before));
                break;
            case ItemTypeEnum.TYPE_SUPPLIES:
            {
                var templateId = GameResourceTemplateId.FromGdpl(reward[0], detail, particular, level);
                if (!GameData.SuppliesData.TryGetValue(templateId, out var supplies))
                    break;
                var item = await player.InventoryManager.AddSuppliesItem(supplies, count, sendPacket: false);
                if (item != null)
                    sync.Items.Add(item.ToProto());
                break;
            }
            case ItemTypeEnum.TYPE_USEABLE:
            {
                var templateId = GameResourceTemplateId.FromGdpl(reward);
                if (!GameData.OtherItemData.TryGetValue(templateId, out var template))
                {
                    if (CashId(templateId) is > 0 and var currency)
                        GrantCash(player, sync, currency, count);
                    break;
                }
                if (OnlineItems.TryGrant(player, sync, template, count)) break;
                if (template is { UseMode: 1, LuaType: "fishexp_box", Param1: > 0 })
                {
                    // Mission experience counts towards the fishing level, not today's catch quota.
                    var experience = GetOrCreateAttr(player, 32, 1);
                    experience.Val += (uint)Math.Min(uint.MaxValue - experience.Val, (ulong)template.Param1 * count);
                    SyncAttr(player, sync, experience);
                    break;
                }
                if (template.LuaType == "riki_souvenir_box")
                    LocalCollection.Souvenir(player, sync, template.Param1);
                if (template is { UseMode: 1, LuaType: "itembox" } && boxDepth < 4 &&
                    ItemBoxRewards.Resolve(template.Param1, count) is { } contents)
                {
                    foreach (var child in contents)
                        await GrantAsync(player, sync, child, boxDepth + 1);
                }
                else if (template.UseMode == 2 || !TryGrantCashBox(player, sync, template, count))
                {
                    var item = AddOtherItem(player.InventoryManager.InventoryData, templateId, template, count);
                    sync.Items.Add(item.ToProto());
                }
                break;
            }
            case ItemTypeEnum.TYPE_WEAPON_PART:
                for (var i = 0u; i < count; i++)
                {
                    var item = await player.InventoryManager.AddWeaponPartItem(itemType, detail, particular, level, sendPacket: false);
                    if (item != null)
                        sync.Items.Add(item.ToProto());
                }
                break;
            case ItemTypeEnum.TYPE_CARD_SKIN:
                for (var i = 0u; i < count; i++)
                {
                    var item = await player.InventoryManager.AddSkinItem(itemType, detail, particular, level, sendPacket: false);
                    if (item != null)
                        sync.Items.Add(item.ToProto());
                }
                break;
            case ItemTypeEnum.TYPE_HOUSE:
                for (var i = 0u; i < count; i++)
                {
                    var item = await player.InventoryManager.AddHouseFurnitureItem(itemType, detail, particular, level, sendPacket: false);
                    if (item != null)
                        sync.Items.Add(item.ToProto());
                }
                break;
            case ItemTypeEnum.TYPE_HOUSE_PHOTO:
            case ItemTypeEnum.TYPE_HOUSE_COMMON_PHOTO:
            {
                var template = GameResourceTemplateId.FromGdpl(reward);
                var inventory = player.InventoryManager.InventoryData;
                if (!GameData.HousePhotoTemplates.Contains(template) ||
                    inventory.Items.Values.Any(entry => entry.TemplateId == template))
                    break;
                var photo = new BaseGameItemInfo
                {
                    UniqueId = inventory.NextUniqueUid++, TemplateId = template, ItemType = itemType, ItemCount = 1
                };
                inventory.Items[photo.UniqueId] = photo;
                sync.Items.Add(photo.ToProto());
                break;
            }
            case ItemTypeEnum.TYPE_PROFILE:
            case ItemTypeEnum.TYPE_FRAME:
            case ItemTypeEnum.TYPE_BADGE:
            case ItemTypeEnum.TYPE_COVER:
            case ItemTypeEnum.TYPE_NAMECARD:
            case ItemTypeEnum.TYPE_EXPRESSION:
            case ItemTypeEnum.TYPE_BUBBLE:
            case ItemTypeEnum.TYPE_ANALYST:
                for (var i = 0u; i < count; i++)
                {
                    var item = await player.InventoryManager.AddProfileItem(itemType, detail, particular, level, sendPacket: false);
                    if (item != null)
                        sync.Items.Add(item.ToProto());
                }
                break;
            case ItemTypeEnum.TYPE_WEAPON_SKIN:
                for (var i = 0u; i < count; i++)
                {
                    var item = await player.InventoryManager.AddWeaponSkinItem(itemType, detail, particular, level, sendPacket: false);
                    if (item != null)
                        sync.Items.Add(item.ToProto());
                }
                break;
            case ItemTypeEnum.TYPE_MANIFESTATION:
                for (var i = 0u; i < count; i++)
                {
                    var item = await player.InventoryManager.AddManifestationItem(itemType, detail, particular, level, sendPacket: false);
                    if (item != null)
                        sync.Items.Add(item.ToProto());
                }
                break;
            case ItemTypeEnum.TYPE_CARD_SKIN_PART:
                for (var i = 0u; i < count; i++)
                {
                    var item = await player.InventoryManager.AddSkinPartItem(itemType, detail, particular, level, sendPacket: false);
                    if (item != null)
                        sync.Items.Add(item.ToProto());
                }
                break;
            case ItemTypeEnum.TYPE_AR:
                for (var i = 0u; i < count; i++)
                {
                    var item = await player.InventoryManager.AddArItem(itemType, detail, particular, level, sendPacket: false);
                    if (item != null)
                        sync.Items.Add(item.ToProto());
                }
                break;
            case ItemTypeEnum.TYPE_CALL:
                for (var i = 0u; i < count; i++)
                {
                    var item = await player.InventoryManager.AddCallItem(itemType, detail, particular, level, sendPacket: false);
                    if (item != null)
                        sync.Items.Add(item.ToProto());
                }
                break;
        }
    }

    public static bool TryConsume(PlayerInstance player, NtfSyncPlayer sync, IReadOnlyList<uint> cost)
    {
        if (cost.Count < 4)
            return true;

        var count = cost.Count >= 5 ? Math.Max(1u, cost[4]) : 1u;
        var templateId = GameResourceTemplateId.FromGdpl(cost);
        if (cost[0] == (uint)ItemTypeEnum.TYPE_USEABLE && CashId(templateId) is > 0 and var currency)
            return TryConsumeCash(player, sync, currency, count);
        return TryConsumeItem(player, sync, templateId, count);
    }

    public static bool TryConsumeItem(PlayerInstance player, NtfSyncPlayer sync, ulong templateId, uint count)
    {
        var item = player.InventoryManager.InventoryData.Items.Values.FirstOrDefault(x => x.TemplateId == templateId);
        return item != null && TryConsumeItem(player, sync, item, count);
    }

    internal static bool TryConsumeItem(PlayerInstance player, NtfSyncPlayer sync, BaseGameItemInfo item, uint count,
        bool recordSpend = true)
    {
        if (count == 0 || item.ItemCount < count || player.InventoryManager.GetNormalItem(item.UniqueId) != item)
            return false;

        item.ItemCount -= count;
        if (item.ItemCount == 0)
            player.InventoryManager.InventoryData.Items.Remove(item.UniqueId);
        sync.Items.Add(item.ToProto());
        if (recordSpend) OfflineSeasonProgress.RecordItemSpent(player, sync, item.TemplateId, count);
        return true;
    }

    public static bool TryConsumeCash(PlayerInstance player, NtfSyncPlayer sync, uint moneyId, uint amount)
    {
        if (moneyId == 0 || amount == 0)
            return true;

        var sid = moneyId * 2 + 1;
        var attr = GetOrCreateAttr(player, CashGroupId, sid);
        if (attr.Val < amount)
            return false;

        attr.Val -= amount;
        SyncAttr(player, sync, attr);
        if (moneyId == 3)
            OfflineActivityQuests.RecordEvent(player, sync, 4, moneyId, amount);
        if (moneyId == 62)
            OnlineItems.RecordSpend(player, sync, amount);
        if (moneyId == 1)
        {
            foreach (var (key, value) in player.BuildMoneySync())
                sync.Money[key] = value;
        }

        return true;
    }

    public static JsonArray ToAwardArray(IEnumerable<IReadOnlyList<uint>> rewards)
    {
        var array = new JsonArray();
        foreach (var reward in rewards)
        {
            if (reward.Count < 4)
                continue;
            var row = new JsonArray();
            var count = Math.Min(5, reward.Count);
            for (var i = 0; i < count; i++)
                row.Add((int)reward[i]);
            if (count < 5)
                row.Add(1);
            array.Add(row);
        }

        return array;
    }

    public static void Save(PlayerInstance player)
    {
        DatabaseHelper.SaveDatabaseType(player.Data);
        DatabaseHelper.SaveDatabaseType(player.InventoryManager.InventoryData);
        DatabaseHelper.SaveDatabaseType(player.CharacterManager.CharacterData);
    }

    public static PlayerAttr GetOrCreateAttr(PlayerInstance player, uint gid, uint sid)
    {
        var attr = player.Data.Attrs.FirstOrDefault(x => x.Gid == gid && x.Sid == sid);
        if (attr != null)
            return attr;

        attr = new PlayerAttr { Gid = gid, Sid = sid };
        player.Data.Attrs.Add(attr);
        return attr;
    }

    public static void SyncAttr(PlayerInstance player, NtfSyncPlayer sync, PlayerAttr attr)
    {
        sync.Custom[player.ToPackedAttrKey(attr.Gid, attr.Sid)] = attr.Val;
        sync.Custom[player.ToShiftedAttrKey(attr.Gid, attr.Sid)] = attr.Val;
    }

    public static void GrantCash(PlayerInstance player, NtfSyncPlayer sync, uint moneyType, uint amount)
    {
        if (moneyType == 0 || amount == 0)
            return;

        if (moneyType == 4)
        {
            player.Data.Vigor += Math.Min(amount, uint.MaxValue - player.Data.Vigor);
            sync.Core[(uint)PlayerCoreAttribute.Vigor] = player.Data.Vigor;
            return;
        }

        var sid = moneyType * 2 + 1;
        var attr = GetOrCreateAttr(player, CashGroupId, sid);
        attr.Val = uint.MaxValue - attr.Val < amount ? uint.MaxValue : attr.Val + amount;
        SyncAttr(player, sync, attr);
        if (moneyType == 1)
        {
            foreach (var (key, value) in player.BuildMoneySync())
                sync.Money[key] = value;
        }
    }

    private static bool TryGrantCashBox(PlayerInstance player, NtfSyncPlayer sync, OtherItemExcel otherItem, uint count)
    {
        if (otherItem.LuaType == "playerexp_box" && otherItem.Param1 > 0)
        {
            OfflinePlayerGrowth.GrantExperience(player, sync, (long)otherItem.Param1 * count);
            return true;
        }

        uint moneyType = otherItem.LuaType switch
        {
            "money_box" => 1,
            "gold_box" => 2,
            "silver_box" => 3,
            "vigor_box" => 4,
            "cashbox" => otherItem.Param1,
            "sevenDay_Box1" => OfflineSevenDay.PointCurrency,
            _ => 0
        };

        if (moneyType == 0 || otherItem.Param1 == 0)
            return false;

        var unit = otherItem.LuaType == "cashbox" ? Math.Max(1u, otherItem.Param2) : otherItem.Param1;
        var amount = (uint)Math.Min(uint.MaxValue, (ulong)unit * count);
        GrantCash(player, sync, moneyType, amount);

        return true;
    }

    private static BaseGameItemInfo AddOtherItem(InventoryData inventory, ulong templateId, OtherItemExcel otherItem, uint count)
    {
        var maxCount = otherItem.GMnum > 0 ? otherItem.GMnum : 99999u;
        var expiry = InventoryExpiry.ExpiresAt(otherItem.Expiration, DateTimeOffset.UtcNow);
        var existing = inventory.Items.Values.FirstOrDefault(x => x.TemplateId == templateId && x.Expiration == expiry);
        if (existing != null)
        {
            existing.ItemCount = (uint)Math.Min((ulong)existing.ItemCount + count, maxCount);
            return existing;
        }

        var item = new BaseGameItemInfo
        {
            TemplateId = templateId,
            UniqueId = inventory.NextUniqueUid++,
            ItemType = ItemTypeEnum.TYPE_USEABLE,
            Expiration = expiry,
            ItemCount = Math.Min(count, maxCount)
        };
        inventory.Items[item.UniqueId] = item;
        return item;
    }
}
