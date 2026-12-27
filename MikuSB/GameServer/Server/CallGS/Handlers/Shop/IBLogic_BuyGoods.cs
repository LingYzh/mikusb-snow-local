using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Game.Player;
using static MikuSB.GameServer.Game.Reward.RewardGrant;
using MikuSB.GameServer.Game.Activity;
using MikuSB.Proto;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Shop;

[CallGSApi("IBLogic_BuyGoods")]
public class IBLogic_BuyGoods : ICallGSHandler
{
    private const uint BuyGroupId = 26;
    private const uint RedGroupId = 113;

    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        IbBuyGoodsParam? req;
        try { req = ScriptRequest.Parse(param)?.Deserialize<IbBuyGoodsParam>(); }
        catch (JsonException) { req = null; }
        var player = connection.Player!;
        // Pass entitlements are read from existing progress. A shop request is not a receipt.
        if (req is not { GoodsId: > 0, Count: 1, Index: 1 or 2 } || req.Type == 3 ||
            !GameData.IbGoodsData.TryGetValue(req.GoodsId, out var goods) || goods.Type != req.Type)
        {
            await CallGSRouter.RejectShopRequest(connection);
            return;
        }

        var rewardItems = BuildRewardItems(goods, req);
        if (rewardItems.Count == 0 || !CanGrantParts(player, rewardItems, []))
        {
            await CallGSRouter.RejectShopRequest(connection);
            return;
        }

        var sync = new NtfSyncPlayer();
        using var receipt = new ShopReceipt(player);
        if (goods.GoodsId == OfflineDailySupply.GoodsId) OfflineDailySupply.Refresh(player, sync);

        var bought = player.Data.Attrs.FirstOrDefault(a => a.Gid == BuyGroupId && a.Sid == req.GoodsId)?.Val ?? 0;
        if (bought == uint.MaxValue || goods.LimitTimes > 0 && bought >= goods.LimitTimes)
        {
            await CallGSRouter.RejectShopRequest(connection, error: "tip.Mall_Limit_Buy");
            return;
        }

        await RewardGrant.GrantManyAsync(player, sync, rewardItems);
        if (goods.GoodsId == OfflineDailySupply.GoodsId)
            OfflineActivityQuests.RecordPurchasedItem(player, sync, goods.Item, req.Count);

        var buyCountAttr = GetOrCreateAttr(player, BuyGroupId, req.GoodsId);
        buyCountAttr.Val += req.Count;
        SyncAttr(player, sync, buyCountAttr);

        var redAttr = GetOrCreateAttr(player, RedGroupId, req.GoodsId);
        if (redAttr.Val == 0)
        {
            redAttr.Val = 1;
            SyncAttr(player, sync, redAttr);
        }

        if (!receipt.Commit())
        {
            await CallGSRouter.RejectShopRequest(connection);
            return;
        }

        var responseGoods = new JsonArray();
        foreach (var reward in rewardItems)
        {
            var row = new JsonArray();
            foreach (var value in reward)
                row.Add((int)value);
            responseGoods.Add(row);
        }

        var rsp = new JsonObject
        {
            ["nGoodsId"] = (int)req.GoodsId,
            ["tbGoods"] = responseGoods
        };

        // A local inventory grant is never a platform product receipt.
        await CallGSRouter.SendScript(connection, "IBLogic_BuyGoods", rsp.ToJsonString(), sync);
    }

    // Fashion preview requires the matching skin and rejects a set containing any owned part.
    // A cart reserves every slot before granting the first line.
    internal static bool CanGrantParts(PlayerInstance player, List<List<uint>> rewards, HashSet<ulong> reserved)
    {
        foreach (var part in rewards.Where(r => r[0] == 20))
        {
            var key = GameResourceTemplateId.FromGdpl(part);
            var config = LocalTables.Rows("item/templates/card_skin_parts").FirstOrDefault(row =>
                LocalTables.Value(row, "Detail") == part[1] && LocalTables.Value(row, "Particular") == part[2] &&
                LocalTables.Value(row, "Level") == part[3] && LocalTables.Value(row, "Close") == 0);
            if (part[4] != 1 || !reserved.Add(key) || player.InventoryManager.GetNormalItemByTemplateId(key) != null ||
                !GameData.CardSkinPartsData.Values.Any(p => p.TemplateId == key) ||
                LocalTables.Numbers(config?["CardSkinID"]) is not [7, var d, var p, var l] ||
                player.InventoryManager.GetSkinItemByTemplateId(GameResourceTemplateId.FromGdpl(7, d, p, l)) == null)
                return false;
        }
        return true;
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

    [JsonPropertyName("tbSelectItem1")]
    public List<uint>? SelectItem1 { get; set; }

    [JsonPropertyName("tbSelectItem2")]
    public List<uint>? SelectItem2 { get; set; }
}
