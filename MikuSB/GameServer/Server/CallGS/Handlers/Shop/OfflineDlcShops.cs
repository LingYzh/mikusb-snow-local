using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.Gacha;
using Newtonsoft.Json;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Shop;

// Historical DLC shops are independent of the rotating mall. Share quotas by
// GoodsId, including the two returning tabs that appear in both DLC 35 and 36.
internal static class OfflineDlcShops
{
    private sealed record Offer(ShopGoodsExcel Goods, uint Position, uint Next, (uint Id, uint Pool)[] Choices);
    private sealed record Catalog(Dictionary<uint, uint[]> Periods, Dictionary<uint, uint> Versions,
        Dictionary<uint, Offer> Offers, Dictionary<uint, Offer[]> Tabs, Dictionary<uint, Offer> Required);
    private static readonly ExplorationCache<Catalog> Cache = new(Load);

    internal static bool IsHistorical(uint shopId) => shopId is >= 101 and <= 148;
    internal static uint Version(uint shopId) => Cache.Value.Versions.GetValueOrDefault(shopId, 1u);

    private static Catalog Load()
    {
        var periods = Rows("dlc/dlc_activities").ToDictionary(r => Value(r, "ID"), r => Numbers(r["ShopID"]));
        var versions = Rows("dlc/dlc_shop").Where(r => IsHistorical(Value(r, "ShopId")) &&
                r["Condition"] is not (JsonArray or JsonObject) && Value(r, "Coverage") == 0)
            .ToDictionary(r => Value(r, "ShopId"), r => Math.Max(1u, Value(r, "Version")));
        var offers = new Dictionary<uint, Offer>();
        foreach (var row in Rows("dlc/dlc_goods"))
        {
            if (!versions.ContainsKey(Value(row, "ShopId")) || row["Class"]?.ToString() != "ordinary" ||
                row["Condition"] is JsonArray or JsonObject || row["GDPLN"] is not JsonArray { Count: 5 } ||
                row["Price1"] is not JsonArray { Count: 2 or 5 } price) continue;
            // DLC 2's token prices use a five-field GDPLN for a cash balance.
            var source = row;
            if (price.Count == 5 && ScriptRequest.UInt(price[0]) == 4)
            {
                var cash = RewardGrant.CashId(GameResourceTemplateId.FromGdpl(Numbers(price)));
                if (cash == 0) continue;
                source = row.DeepClone().AsObject();
                source["Price1"] = new JsonArray(cash, ScriptRequest.UInt(price[4]));
            }
            var goods = JsonConvert.DeserializeObject<ShopGoodsExcel>(source.ToJsonString())!;
            goods.AfterAllDone();
            if (goods.GoodsId == 0 || GameData.ShopGoodsData.ContainsKey(goods.GoodsId) ||
                goods.Price1[^1] == 0 || !Deliverable(goods)) continue;
            var choices = row["GachaUpLimit"] is JsonObject limits
                ? limits.Select(p => (uint.TryParse(p.Key, out var id) ? id : 0u, ScriptRequest.UInt(p.Value))).ToArray()
                : [];
            offers.Add(goods.GoodsId, new Offer(goods, Value(row, "PosIndex"), Value(row, "NextID"), choices));
        }
        return new Catalog(periods, versions, offers, offers.Values.GroupBy(o => o.Goods.ShopId)
                .ToDictionary(t => t.Key, t => t.OrderBy(o => o.Position).ToArray()),
            offers.Values.Where(o => o.Next != 0).ToDictionary(o => o.Next));
    }

    // Cash-only GDPLs have no ordinary item template.
    internal static bool Deliverable(ShopGoodsExcel goods) => goods.Deliverable ||
        IsHistorical(goods.ShopId) && goods.Gdpln is [4, _, _, _, > 0] reward &&
        RewardGrant.CashId(GameResourceTemplateId.FromGdpl(reward)) != 0;

    internal static bool Active(PlayerInstance player, uint period, uint shop) =>
        period != 0 && DateTimeOffset.UtcNow.ToUnixTimeSeconds() is >= OfflineActivityState.StartUnix and < OfflineDlcHistory.EndUnix &&
        Cache.Value.Periods.TryGetValue(period, out var tabs) && tabs.Contains(shop) &&
        Cache.Value.Tabs.ContainsKey(shop) &&
        player.Data.Attrs.Any(a => a.Gid == 15 && a.Sid == 1 && a.Val == period);

    private static bool Replaced(PlayerInstance player, Offer offer) =>
        offer.Goods.LimitNum > 0 && ShopService.GetBought(player, offer.Goods.GoodsId) >= offer.Goods.LimitNum ||
        offer.Goods.Gdpln is [1, _, _, _, _] card && player.CharacterManager.CharacterData.Characters
            .Any(c => c.TemplateId == GameResourceTemplateId.FromGdpl(card));

    private static bool Visible(PlayerInstance player, Offer offer)
    {
        if (offer.Next != 0 && Replaced(player, offer)) return false;
        if (Cache.Value.Required.TryGetValue(offer.Goods.GoodsId, out var prior) && !Replaced(player, prior)) return false;
        return offer.Choices.Length == 0 || offer.Choices.Any(c => GachaPickUp.Matches(player, c.Id, c.Pool));
    }

    internal static IEnumerable<ShopGoodsExcel> Shelf(PlayerInstance player, uint shop) =>
        Cache.Value.Tabs[shop].Where(o => Visible(player, o)).Select(o => o.Goods);

    internal static ShopGoodsExcel? Find(uint id) => Cache.Value.Offers.GetValueOrDefault(id)?.Goods;
    internal static bool CanBuy(PlayerInstance player, uint period, ShopGoodsExcel goods, uint count) =>
        count is > 0 and <= 99 && Active(player, period, goods.ShopId) &&
        Visible(player, Cache.Value.Offers[goods.GoodsId]);
}
