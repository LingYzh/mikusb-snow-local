using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server.CallGS;
using Newtonsoft.Json;
using System.Text.Json.Nodes;
using static MikuSB.GameServer.Game.Activity.LocalTables;
using static MikuSB.GameServer.Game.OnlineLocal.OnlineTables;

namespace MikuSB.GameServer.Game.OnlineLocal;

public static class OnlineShop
{
    internal static bool IsOnlineShop(uint shop) => shop is >= 301 and <= 306;

    // Called after the standard catalog has resolved item templates. Shop.lua indexes
    // dlc_goods by GoodsId; later seasons replace the earlier payload for the same key.
    // A buy request contains only that key, so two conflicting grants cannot coexist.
    public static void Register()
    {
        var tabs = Rows("dlc/dlc_shop").Where(t => IsOnlineShop(t.Number("ShopId")) &&
            t["Condition"] is not (JsonObject or JsonArray)).ToDictionary(t => t.Number("ShopId"));
        foreach (var (id, row) in tabs)
        {
            if (GameData.ShopTabData.ContainsKey(id)) continue;
            var tab = JsonConvert.DeserializeObject<ShopTabExcel>(row.ToJsonString())!;
            tab.Begin = ScriptRequest.Text(row["StartTime"]) ?? "";
            tab.End = ScriptRequest.Text(row["EndTime"]) ?? "";
            if (OfflineActivityState.Timestamp(tab.Begin) <= 0 ||
                OfflineActivityState.Timestamp(tab.End) <= OfflineActivityState.Timestamp(tab.Begin)) continue;
            tab.Loaded();
        }

        var goods = Rows("dlc/dlc_goods").Where(r => r.Number("GoodsId") > 0)
            .GroupBy(r => r.Number("GoodsId")).Select(group => group.Last());
        foreach (var row in goods)
        {
            var shopId = row.Number("ShopId");
            if (!tabs.TryGetValue(shopId, out var tab) || !GameData.ShopTabData.ContainsKey(shopId) ||
                GameData.ShopGoodsData.ContainsKey(row.Number("GoodsId")) || ScriptRequest.Text(row["Class"]) != "ordinary" ||
                row["Condition"] is JsonObject or JsonArray || row["Price1"] is not JsonArray { Count: 2 } price ||
                !Numbers(tab["ShopMoneyType"]).Contains(price.At(0)) || price.At(1) == 0 ||
                row["GDPLN"] is not JsonArray { Count: 4 or 5 }) continue;

            var normalized = row.DeepClone().AsObject();
            var item = normalized["GDPLN"]!.AsArray();
            if (item.Count == 4) item.Add(1u);
            var reward = Numbers(item);
            if (!OnlineRewards.CanGrant(reward)) continue;
            var entry = JsonConvert.DeserializeObject<ShopGoodsExcel>(normalized.ToJsonString())!;
            entry.AfterAllDone();
            if (entry.Deliverable) entry.Loaded();
        }
    }

    internal static bool IsOpen(uint shopId) => IsOpen(shopId, DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    internal static bool IsOpen(uint shopId, long now)
    {
        if (!IsOnlineShop(shopId)) return true;
        if (!GameData.ShopTabData.TryGetValue(shopId, out var tab)) return false;
        return OfflineActivityState.Timestamp(tab.Begin) <= now && now < OfflineActivityState.Timestamp(tab.End);
    }

    internal static bool CanBuy(PlayerInstance player, ShopGoodsExcel goods, uint count)
    {
        if (!IsOnlineShop(goods.ShopId)) return true;
        // ShopLogic.MaxBuyNum is the per-request cap. Period quotas remain in ShopService.
        if (count is 0 or > 99 || !IsOpen(goods.ShopId) ||
            !ReferenceEquals(GameData.ShopGoodsData.GetValueOrDefault(goods.GoodsId), goods)) return false;
        if (goods.ShopId != 304) return true;
        var templateId = GameResourceTemplateId.FromGdpl(goods.Gdpln);
        if (!GameData.OtherItemData.TryGetValue(templateId, out var chip) || chip.LuaType != "assaultops_chip_item")
            return false;
        // LimitHaveNum=1 refers to ownership at the offered quality, not a lower-quality copy.
        return count == 1 && OnlineItems.ChipLevel(new OnlineState(player, null), chip.Param1) < chip.Param2;
    }
}
