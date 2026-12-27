using System.Globalization;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Reward;

namespace MikuSB.GameServer.Game.House;

internal sealed partial class OfflineHouse
{
    private const uint FurnitureMoney = 13;
    private const uint Gold = 2;

    // Special areas have their own storage. The arcade is sixth in the client's sorted area table.
    internal static (uint Sid, int Shift) FurnitureBits(HouseFurnitureExcel row)
    {
        var start = row.AreaId switch
        {
            <= 50 => row.AreaId * 50 + 10,
            51 => 10010u,
            60 => 15001u,
            70 => 16101u,
            80 => 17101u,
            90 => 30050u,
            _ => 0u
        };
        return start == 0 || row.Index is 0 or >= 100 ? default :
            (start + row.Index / 10, (int)(row.Index % 10) * 3);
    }

    internal bool HasFurniture(uint furnitureId)
    {
        if (!GameData.HouseFurniture.TryGetValue(furnitureId, out var row))
            return false;
        var (sid, shift) = FurnitureBits(row);
        return sid != 0 && ((Read(sid) >> shift) & 7) != 0;
    }

    internal static HouseGiftExcel? ResolveGift(IReadOnlyList<uint> item)
    {
        if (item.Count < 4 || item[0] != 8 || item[1] > 255 || item[2] > 255 || item[3] > 255)
            return null;
        var key = DormGiftExcel.Key(item[0], item[1], item[2], item[3]);
        return GameData.DormGiftData.TryGetValue(key, out var gift)
            ? GameData.HouseGifts.GetValueOrDefault(gift.Param1) : null;
    }

    public List<uint> Give(uint area, IReadOnlyList<uint[]> gifts)
    {
        if (sync == null || gifts.Count == 0 || gifts.Count > GameData.HouseFurniture.Count ||
            (area is > 0 and <= 50 && !IsResident(area)))
            return [];

        var pending = new List<(ulong Template, uint Id, uint Sid, int Shift)>();
        var seen = new HashSet<uint>();
        uint favor = 0, warmth = 0;
        var owned = player.InventoryManager.InventoryData.Items.Values
            .Where(item => item.ItemCount > 0).Select(item => item.TemplateId).ToHashSet();
        foreach (var item in gifts)
        {
            if (item.Length != 5 || item[4] != 1 || ResolveGift(item) is not { } gift ||
                !gift.SupportTargets.Contains(area) || !seen.Add(gift.FurnitureTmpId) ||
                !GameData.HouseFurniture.TryGetValue(gift.FurnitureTmpId, out var row) ||
                row.AreaId != area || HasFurniture(row.FurnitureTmpId))
                return [];
            var template = GameResourceTemplateId.FromGdpl(item);
            var (sid, shift) = FurnitureBits(row);
            if (sid == 0 || !owned.Remove(template))
                return [];
            pending.Add((template, row.FurnitureTmpId, sid, shift));
            favor += gift.AddLoveNum ?? 0;
            warmth += gift.AddHouseLoveNum ?? 0;
        }

        // Validate the complete batch before touching either the bag or the room.
        foreach (var entry in pending)
        {
            RewardGrant.TryConsumeItem(player, sync, entry.Template, 1);
            Set(entry.Sid, Read(entry.Sid) | (1u << entry.Shift));
        }
        ApplyFavorPoints(area, favor, warmth);
        RecordProgress();
        OfflineActivityQuests.RecordEvent(player, sync, 122, area, (uint)pending.Count);
        return pending.Select(entry => entry.Id).ToList();
    }

    private static uint Price(GiftExchangeExcel offer, bool gold, DateTimeOffset now)
    {
        var amount = gold ? offer.NeedGold ?? 0 : offer.NeedMoney;
        if (offer.SaleOffScale is not (> 0 and < 100))
            return amount;
        var local = now.UtcDateTime.AddHours(8);
        if (TryTime(offer.SaleOffBeginTime, out var start) && TryTime(offer.SaleOffEndTime, out var end) &&
            local >= start && local < end)
            return (uint)((ulong)amount * offer.SaleOffScale.Value / 100);
        return amount;

        static bool TryTime(string? value, out DateTime when) => DateTime.TryParseExact(
            value?.Trim('[', ']'), "yyyyMMddHHmm", CultureInfo.InvariantCulture, DateTimeStyles.None, out when);
    }

    public async Task<uint[]> Exchange(GiftExchangeExcel? offer, bool gold, DateTimeOffset now)
    {
        if (sync == null || offer == null || offer.ShopBan != 0 || offer.Gift is not [var genre, _, _, _] item)
            return [];
        var template = GameResourceTemplateId.FromGdpl(item);
        var bag = player.InventoryManager.InventoryData.Items.Values;
        var existing = bag.FirstOrDefault(entry => entry.TemplateId == template);
        if (genre == 8)
        {
            if (existing != null || ResolveGift(item) is not { } gift || gift.GiftId != offer.GiftId ||
                HasFurniture(gift.FurnitureTmpId))
                return [];
        }
        else if (genre != 5 || !GameData.SuppliesData.TryGetValue(template, out var supplies) ||
                 (existing?.ItemCount ?? 0) >= InventoryManager.GetSuppliesMaxCount(supplies))
            return [];

        // Limit 1 was written at offset 136 in the original client, before the house base was added.
        var limit = offer.LimitId ?? 0;
        var sid = limit == 1 ? 136u : 3135u + limit;
        if (limit > 29 || (limit > 0 && Read(sid) >= (offer.LimitCount ?? 1)))
            return [];

        // The current furniture shop quotes a single currency. Material-only offers use the older UI.
        var price = Price(offer, gold, now);
        if (price > 0)
        {
            if (!RewardGrant.TryConsumeCash(player, sync, gold ? Gold : FurnitureMoney, price))
                return [];
        }
        else
        {
            var costs = offer.NeedItems;
            if (gold || costs.Count == 0 || costs.Any(cost => cost.Count != 5 || cost[4] == 0))
                return [];
            var totals = costs.GroupBy(GameResourceTemplateId.FromGdpl)
                .ToDictionary(g => g.Key, g => g.Sum(cost => (long)cost[4]));
            if (totals.Any(pair => !bag.Any(entry => entry.TemplateId == pair.Key && entry.ItemCount >= pair.Value)))
                return [];
            foreach (var cost in totals)
                RewardGrant.TryConsumeItem(player, sync, cost.Key, (uint)cost.Value);
        }

        uint[] award = [.. item, 1];
        await RewardGrant.GrantAsync(player, sync, award);
        if (limit > 0)
            Set(sid, Read(sid) + 1);
        OfflineActivityQuests.RecordPurchasedItem(player, sync, item, 1);
        return award;
    }
}
