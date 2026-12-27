using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Shop;

[CallGSApi("IBLogic_BuyGoods")]
internal sealed class IBLogic_BuyGoods : OfflineActionHandler
{
    internal override Task<(JsonNode Payload, NtfSyncPlayer? Sync)> Execute(
        PlayerInstance player, string api, JsonNode? args) =>
        Checkout(player, args, false, DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    // A cart and a single purchase have the same grant, cost and limit rules.
    // Neither path creates a platform order, receipt or charge-progress entry.
    internal static async Task<(JsonNode Payload, NtfSyncPlayer? Sync)> Checkout(
        PlayerInstance player, JsonNode? args, bool cart, long now)
    {
        static (JsonNode, NtfSyncPlayer?) Reject(string reason = "error.BadParam") =>
            (LocalTables.Error(reason), null);

        if (cart ? args is not JsonArray { Count: > 0 and <= 20 } : args is not JsonObject)
            return Reject();
        IEnumerable<JsonNode?> requests = cart ? args!.AsArray() : new[] { args };
        var lines = new List<(IbGoodsExcel Goods, List<List<uint>> Rewards)>();
        var seen = new HashSet<uint>();
        var prices = new Dictionary<uint, uint>();
        foreach (var node in requests)
        {
            IbBuyGoodsParam? req;
            try { req = node?.Deserialize<IbBuyGoodsParam>(); }
            catch (JsonException) { return Reject(); }
            if (req is not { GoodsId: > 0, Count: 1, Index: 1 or 2, Type: 1 or 2 or 4 or 5 or 6 } ||
                !seen.Add(req.GoodsId) || !GameData.IbGoodsData.TryGetValue(req.GoodsId, out var goods) ||
                goods.Type != req.Type || cart && (goods.Type is not (4 or 5) || req.Index != 2))
                return Reject();
            if (!MallPrice.Available(goods, now)) return Reject("tip.ItemExpirated");
            if (MallPrice.Quote(goods, now) is not { } quote || req.Index != quote.Index ||
                (req.LocalCurrency.HasValue || req.LocalPrice.HasValue) &&
                    (req.LocalCurrency != quote.Currency || req.LocalPrice != quote.Amount))
                return Reject("local.MallPriceChanged");
            if (quote.Amount > 0)
            {
                var total = prices.GetValueOrDefault(quote.Currency);
                if (quote.Amount > uint.MaxValue - total) return Reject();
                prices[quote.Currency] = total + quote.Amount;
            }
            var rewards = BuildRewardItems(goods, req);
            if (rewards.Count == 0) return Reject();
            lines.Add((goods, rewards));
        }

        var all = lines.SelectMany(line => line.Rewards);

        var today = OfflineActivityState.SignDay(now);
        var sync = new NtfSyncPlayer();
        using var receipt = new ShopReceipt(player);
        OfflineDailySupply.Refresh(player, sync, today);
        foreach (var (goods, rewards) in lines)
        {
            var bought = RewardGrant.GetOrCreateAttr(player, 26, goods.GoodsId).Val;
            if (bought == uint.MaxValue || goods.LimitTimes > 0 && bought >= goods.LimitTimes)
                return Reject("tip.Mall_Limit_Buy");
            if (goods.Type == 2 && OfflineMonthCard.PreparePurchase(player, sync, goods, rewards, now) is { } error)
                return Reject(error);
            if (goods.Type == 6 && goods.Parameters is [var first, var repeat, ..])
            {
                var item = rewards[0];
                var bonus = bought == 0 && first > 0 ? first : repeat;
                if ((ulong)item[4] + bonus > int.MaxValue) return Reject();
                item[4] += bonus;
            }
        }

        // Charge the complete order before granting anything. An earlier cart line
        // cannot finance a later line. ShopReceipt restores all balances on failure.
        foreach (var (currency, amount) in prices)
            if (!RewardGrant.TryConsumeCash(player, sync, currency, amount))
                return Reject("tip.gold_not_enough");
        if (!await ShopDelivery.GrantAsync(player, sync, all, hasReceipt: true))
            return Reject("local.MallItemUnavailable");

        JsonNode? result = cart ? new JsonArray() : null;
        foreach (var (goods, rewards) in lines)
        {
            var id = goods.GoodsId;
            if (id == OfflineDailySupply.GoodsId)
                OfflineActivityQuests.RecordPurchasedItem(player, sync, goods.Item, 1);
            var bought = RewardGrant.GetOrCreateAttr(player, 26, id);
            bought.Val++;
            RewardGrant.SyncAttr(player, sync, bought);
            OfflineDailySupply.MarkPeriod(player, id, today);
            var red = RewardGrant.GetOrCreateAttr(player, 113, id);
            red.Val = 1;
            RewardGrant.SyncAttr(player, sync, red);
            var line = new JsonObject { ["nGoodsId"] = id, ["tbGoods"] = RewardGrant.ToAwardArray(rewards) };
            if (cart) result!.AsArray().Add(line);
            else result = line;
        }
        if (!receipt.Commit()) return Reject();
        return (result!, sync);
    }

    internal static List<List<uint>> BuildRewardItems(IbGoodsExcel goods, IbBuyGoodsParam req)
    {
        if (req.Count != 1) return [];
        var rewards = new List<List<uint>>();
        if (goods.Item.Count >= 4)
            rewards.Add(WithCount(goods.Item, req.Count));

        if (goods.DiyItem == 0)
            return req.SelectItem1 == null && req.SelectItem2 == null ? rewards : [];

        var choices = LocalTables.Rows("purchase/diy_item").FirstOrDefault(row => LocalTables.Value(row, "ID") == goods.DiyItem);
        if (choices == null) return [];
        for (var slot = 1; slot <= 2; slot++)
        {
            var requested = slot == 1 ? req.SelectItem1 : req.SelectItem2;
            if (choices[$"DIYlist{slot}"] is not JsonArray options || requested is not { Count: 4 or 5 }) return [];
            var entry = options.Select(LocalTables.Numbers).FirstOrDefault(row => row.Length >= 4 &&
                row.Take(4).SequenceEqual(requested.Take(4)));
            if (entry == null || requested.Count == 5 && requested[4] != (entry.Length > 4 ? entry[4] : 1)) return [];
            rewards.Add(WithCount(entry, req.Count));
        }
        return rewards;
    }

    private static List<uint> WithCount(IReadOnlyList<uint> item, uint buyCount)
    {
        var reward = item.Take(5).ToList();
        while (reward.Count < 5)
            reward.Add(1);

        reward[4] = Math.Max(1u, reward[4]) * Math.Max(1u, buyCount);
        return reward;
    }
}

internal sealed class IbBuyGoodsParam
{
    [JsonPropertyName("nType")]
    public int Type { get; set; }

    [JsonPropertyName("nGoodsId")]
    public uint GoodsId { get; set; }

    [JsonPropertyName("nCount")]
    public uint Count { get; set; }

    [JsonPropertyName("nIndex")]
    public int Index { get; set; }

    [JsonPropertyName("nLocalCurrency")]
    public uint? LocalCurrency { get; set; }

    [JsonPropertyName("nLocalPrice")]
    public uint? LocalPrice { get; set; }

    [JsonPropertyName("tbSelectItem1")]
    public List<uint>? SelectItem1 { get; set; }

    [JsonPropertyName("tbSelectItem2")]
    public List<uint>? SelectItem2 { get; set; }
}
