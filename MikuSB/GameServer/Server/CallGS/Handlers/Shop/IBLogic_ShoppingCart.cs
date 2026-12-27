using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Shop;

[CallGSApi("IBLogic_ShoppingCart")]
internal sealed class IBLogic_ShoppingCart : OfflineActionHandler
{
    // The cart is a client preference. The server only receives a proposed checkout.
    // Limit this to the same local goods as the IB shop, without product or payment calls.
    internal override async Task<(JsonNode Payload, NtfSyncPlayer? Sync)> Execute(
        PlayerInstance player, string api, JsonNode? args)
    {
        if (args is not JsonArray { Count: > 0 and <= 20 } cart) return (LocalTables.Error(), null);
        var lines = new List<(IbGoodsExcel Goods, List<List<uint>> Rewards)>();
        var seen = new HashSet<uint>();
        var reserved = new HashSet<ulong>();
        var sync = new NtfSyncPlayer();
        foreach (var node in cart)
        {
            IbBuyGoodsParam? req;
            try { req = node?.Deserialize<IbBuyGoodsParam>(); }
            catch (JsonException) { return (LocalTables.Error(), null); }
            if (req == null || req.GoodsId == 0 || req.Count != 1 || req.Index != 2 || !seen.Add(req.GoodsId) ||
                !GameData.IbGoodsData.TryGetValue(req.GoodsId, out var goods) || goods.Type != req.Type ||
                goods.Type is not (4 or 5) || goods.Cost2.Count < 2 || goods.Cost2[0] is not (1 or 2))
                return (LocalTables.Error(), null);
            var rewards = IBLogic_BuyGoods.BuildRewardItems(goods, req);
            if (rewards.Count == 0 || !IBLogic_BuyGoods.CanGrantParts(player, rewards, reserved))
                return (LocalTables.Error(), null);
            lines.Add((goods, rewards));
        }

        using var receipt = new ShopReceipt(player);
        if (seen.Contains(OfflineDailySupply.GoodsId)) OfflineDailySupply.Refresh(player, sync);
        foreach (var (goods, _) in lines)
        {
            var bought = player.Data.Attrs.FirstOrDefault(a => a.Gid == 26 && a.Sid == goods.GoodsId)?.Val ?? 0;
            if (bought == uint.MaxValue || goods.LimitTimes > 0 && bought >= goods.LimitTimes)
                return (LocalTables.Error("tip.Mall_Limit_Buy"), null);
        }

        var result = new JsonArray();
        foreach (var (goods, rewards) in lines)
        {
            await RewardGrant.GrantManyAsync(player, sync, rewards);
            if (goods.GoodsId == OfflineDailySupply.GoodsId)
                OfflineActivityQuests.RecordPurchasedItem(player, sync, goods.Item, 1);
            var bought = RewardGrant.GetOrCreateAttr(player, 26, goods.GoodsId);
            bought.Val++;
            RewardGrant.SyncAttr(player, sync, bought);
            var red = RewardGrant.GetOrCreateAttr(player, 113, goods.GoodsId);
            red.Val = 1;
            RewardGrant.SyncAttr(player, sync, red);
            result.Add(new JsonObject
            {
                ["nGoodsId"] = goods.GoodsId,
                ["tbGoods"] = RewardGrant.ToAwardArray(rewards)
            });
        }
        if (!receipt.Commit()) return (LocalTables.Error(), null);
        return (result, sync);
    }
}
