using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using MikuSB.Util;
using System.Globalization;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Shop;

internal static class ShopService
{
    public const uint BuyGroupId = 27;
    private const uint ShopStrGroupId = 1;
    private const uint GoodsStateStart = 1000;
    private static readonly Logger Logger = new("Shop");

    public static uint ReadShopId(JsonNode? node)
    {
        if (node is JsonValue value)
            return ToUInt(value);
        if (node is not JsonObject obj)
            return 0;

        foreach (var key in new[] { "nShopId", "nShopID", "nId", "nID", "shopId", "ShopId", "shopID" })
        {
            if (obj.TryGetPropertyValue(key, out var child))
            {
                var id = ToUInt(child);
                if (id > 0)
                    return id;
            }
        }

        if (obj.TryGetPropertyValue("tbParam", out var nested))
        {
            var nestedId = ReadShopId(nested);
            if (nestedId > 0)
                return nestedId;
        }

        return 0;
    }

    public static uint ReadGoodsId(JsonObject? obj)
    {
        if (obj == null)
            return 0;
        foreach (var key in new[] { "nGoodsId", "nGoodsID", "GoodsId", "nId", "nID" })
        {
            if (obj.TryGetPropertyValue(key, out var node))
            {
                var id = ToUInt(node);
                if (id > 0)
                    return id;
            }
        }

        return 0;
    }

    public static JsonObject BuildGoodsList(PlayerInstance player, uint shopId, NtfSyncPlayer sync,
        bool refresh = false, uint? dayOverride = null)
    {
        IEnumerable<ShopGoodsExcel> goods;
        var history = OfflineDlcShops.IsHistorical(shopId);
        if (history)
            goods = OfflineDlcShops.Shelf(player, shopId);
        else if (shopId > 0 && GameData.ShopGoodsByShop.TryGetValue(shopId, out var list))
            goods = list;
        else if (shopId == 0)
            goods = GameData.ShopGoodsData.Values;
        else
            goods = [];

        var state = history ? default : ReadShelf(player, shopId);
        var tab = GameData.ShopTabData.GetValueOrDefault(shopId);
        var today = dayOverride ?? OfflineActivityState.SignDayNow();
        var expired = state.Expired(tab, today);
        var refreshNumber = state.Roll;
        var used = expired ? 0u : state.Used;
        if (refresh && !history)
        {
            if (tab == null || used >= tab.RefreshLimits)
                return LocalTables.Error("tip.refresh_run_out");
            var fees = tab.RefreshFee;
            if (used >= fees.Count || tab.MoneyType is not (1 or 2 or 3))
                return LocalTables.Error("error.BadParam");
            if (!RewardGrant.TryConsumeCash(player, sync, tab.MoneyType, fees[(int)used]))
                return LocalTables.Error("tip.gold_not_enough");
            used++;
        }
        if (!history && (refresh || expired))
        {
            RestockShop(player, shopId, sync);
            refreshNumber = refreshNumber >= int.MaxValue ? 1u : refreshNumber + 1;
        }

        var availableGoods = history ? goods.ToList() : goods.Where(x => x.Deliverable && OnlineShop.IsOpen(x.ShopId)).OrderBy(x => x.GoodsId).ToList();
        var displayLimit = availableGoods.Count;
        if (tab is { Columns: > 0 })
            displayLimit = Math.Min(displayLimit, checked((int)tab.Columns));

        // Shops with Columns configured are rotating shops.  Keep the first
        // presentation deterministic, then use the persisted refresh counter
        // to select a different, reproducible set each manual refresh.
        if (refreshNumber > 0 && availableGoods.Count > 1)
        {
            var random = new Random(unchecked(
                player.Uid ^ (int)(shopId * 397u) ^ (int)(refreshNumber * 7919u)));
            for (var index = availableGoods.Count - 1; index > 0; index--)
            {
                var swapIndex = random.Next(index + 1);
                (availableGoods[index], availableGoods[swapIndex]) =
                    (availableGoods[swapIndex], availableGoods[index]);
            }
        }

        var goodsList = new JsonArray();
        var count = 0;
        foreach (var item in availableGoods.Take(displayLimit))
        {
            // The client expects an ordered table of goods records, rather than
            // a goodsId-to-buyCount map.  In particular it reads `goodsid` from
            // every row before looking up the static ShopGoods configuration.
            goodsList.Add(new JsonObject
            {
                ["goodsid"] = (int)item.GoodsId,
                ["discountindex"] = 0
            });
            SyncGoodsPurchaseState(player, sync, item.GoodsId);
            count++;
        }

        // The visible list response is not enough for the Lua buy path.  It
        // re-reads this persistent string attribute before every purchase.
        var persistedShop = new JsonObject
        {
            ["shopid"] = (int)shopId,
            ["version"] = history ? (int)OfflineDlcShops.Version(shopId) : 1,
            ["listversion"] = history ? 0 : 1,
            // Automatic rotations change the roll without using a paid refresh.
            ["refreshnum"] = used,
            ["shelfday"] = Math.Max(today, state.Day),
            ["rollnum"] = (int)refreshNumber,
            ["displaynum"] = count,
            ["refreshtime"] = 0,
            ["tbgoods"] = goodsList.DeepClone()
        };
        SetStringAttr(player, sync, ShopStrGroupId, shopId, persistedShop.ToJsonString());
        Logger.Info($"GetGoodsList shopId={shopId} count={count}");
        return new JsonObject
        {
            ["shopId"] = (int)shopId,
            ["nShopId"] = (int)shopId,
            ["goodsList"] = goodsList
        };
    }

    internal static Task SendShelf(Connection connection, string param, bool refresh)
    {
        const string callback = "ShopLogic_GetGoodsList";
        var request = ParseNode(param);
        var id = ReadShopId(request);
        var period = LocalTables.Value(request, "nOfflinePeriod");
        var player = connection.Player!;
        var history = OfflineDlcShops.IsHistorical(id);
        if (history || request is JsonObject obj && obj.ContainsKey("nOfflinePeriod"))
        {
            if (!history || !OfflineDlcShops.Active(player, period, id))
                return HistoryError(connection, callback, period, id);
            refresh = false;
        }
        // Unknown IDs must not overwrite the string slot of another shop or a goods receipt.
        // A tab without goods and a legacy shop without a tab are both legitimate.
        if (id == 0 || !history && !GameData.ShopTabData.ContainsKey(id) && !GameData.ShopGoodsByShop.ContainsKey(id))
            return CallGSRouter.SendScript(connection, callback, """{"goodsList":[]}""");
        using var receipt = new ShopReceipt(player, inventory: false);
        var sync = new NtfSyncPlayer();
        var shelf = BuildGoodsList(player, id, sync, refresh);
        if (shelf["sErr"] != null)
            return CallGSRouter.RejectShopRequest(connection, error: ScriptRequest.Text(shelf["sErr"]));
        if (history) shelf["nOfflinePeriod"] = period;
        if (receipt.Commit()) return CallGSRouter.SendScript(connection, callback, shelf.ToJsonString(), sync);
        return history ? HistoryError(connection, callback, period, id)
            : CallGSRouter.SendScript(connection, callback, """{"goodsList":[]}""");
    }

    private static Task HistoryError(Connection connection, string api, uint period, uint shop, uint goods = 0,
        string? message = null) => CallGSRouter.SendScript(connection, api, new JsonObject
    {
        ["nOfflinePeriod"] = period, ["nShopId"] = shop, ["shopId"] = shop,
        ["nGoodsId"] = goods, ["sErr"] = message ?? "error.BadParam"
    }.ToJsonString());

    public static JsonArray BuildOpenTimes()
    {
        // Misc/Json.lua preserves object keys as strings. Shop.lua stores numeric IDs,
        // so send the sparse 1-based table as an array. A null hole decodes to nil.
        var result = new JsonArray();
        foreach (var tab in GameData.ShopTabData.Values)
        {
            if (tab.ShopId == 0 || tab.ShopId > ushort.MaxValue) continue;
            while (result.Count < tab.ShopId) result.Add(null);
            result[(int)tab.ShopId - 1] = new JsonObject
            {
                ["nBegin"] = ParseCompactTime(tab.Begin, 202109010000),
                ["nEnd"] = ParseCompactTime(tab.End, 209912310400)
            };
        }

        return result;
    }

    public static uint GetBought(PlayerInstance player, uint goodsId)
    {
        return player.Data.Attrs.FirstOrDefault(x => x.Gid == BuyGroupId && x.Sid == goodsId)?.Val ?? 0;
    }

    public static void AddBought(PlayerInstance player, NtfSyncPlayer sync, uint goodsId, uint count)
    {
        var attr = RewardGrant.GetOrCreateAttr(player, BuyGroupId, goodsId);
        attr.Val += count;
        RewardGrant.SyncAttr(player, sync, attr);
    }

    // A manual shop refresh is a restock in the original UI: the newly rolled
    // shelf must not retain the previous purchase counters.  Keep the attrs
    // (rather than deleting them) so an open client receives explicit zeroes.
    public static void RestockShop(PlayerInstance player, uint shopId, NtfSyncPlayer sync)
    {
        if (OnlineShop.IsOnlineShop(shopId) || OfflineDlcShops.IsHistorical(shopId)) return;
        if (!GameData.ShopGoodsByShop.TryGetValue(shopId, out var goods))
            return;

        var restocked = 0;
        foreach (var goodsId in goods.Where(x => x.LimitType != 5).Select(x => x.GoodsId).Distinct())
        {
            var attr = player.Data.Attrs.FirstOrDefault(x =>
                x.Gid == BuyGroupId && x.Sid == goodsId);
            if (attr == null || attr.Val == 0)
                continue;

            attr.Val = 0;
            RewardGrant.SyncAttr(player, sync, attr);
            SyncGoodsPurchaseState(player, sync, goodsId);
            restocked++;
        }

        Logger.Info($"Restocked shopId={shopId} goods={restocked}");
    }

    private static void SetStringAttr(PlayerInstance player, NtfSyncPlayer sync, uint gid, uint sid, string value)
    {
        player.SetStrAttr(gid, sid, value);
        sync.CustomStr[player.ToShiftedAttrKey(gid, sid)] = value;
    }

    private static void SyncGoodsPurchaseState(PlayerInstance player, NtfSyncPlayer sync, uint goodsId)
    {
        var state = new JsonObject
        {
            ["buynum"] = (int)GetBought(player, goodsId),
            ["invalidtime"] = 0
        };
        SetStringAttr(player, sync, ShopStrGroupId, GoodsStateStart + goodsId, state.ToJsonString());
    }

    private readonly record struct ShelfState(uint Roll, uint Used, uint Day)
    {
        internal bool Expired(ShopTabExcel? tab, uint today) =>
            Day > 0 && Day < today && tab is { RefreshRule: >= 1 and <= 3 } &&
            !OfflineDailySupply.SamePeriod(Day, today, tab.RefreshRule);
    }

    private static ShelfState ReadShelf(PlayerInstance player, uint shopId)
    {
        var raw = player.Data.StrAttrs
            .FirstOrDefault(x => x.Gid == ShopStrGroupId && x.Sid == shopId)?.Val;
        if (string.IsNullOrWhiteSpace(raw))
            return default;

        try
        {
            var data = JsonNode.Parse(raw) as JsonObject;
            // Migrate a shelf generated by the previous implementation once,
            // then retain the independent server-side roll counter.
            return new(ToUInt(data?["rollnum"] ?? data?["refreshnum"]),
                ToUInt(data?["refreshnum"]), ToUInt(data?["shelfday"]));
        }
        catch (System.Text.Json.JsonException)
        {
            return default;
        }
    }

    internal static async Task<(List<uint>? Reward, string? Error)> BuyAsync(
        PlayerInstance player, NtfSyncPlayer sync, ShopGoodsExcel goods, uint count, bool hasReceipt = false)
    {
        const string invalid = "error.BadParam";
        if (!OnlineShop.CanBuy(player, goods, count)) return (null, invalid);
        var bought = GetBought(player, goods.GoodsId);
        if (!OfflineDlcShops.Deliverable(goods) || count == 0 || (ulong)bought + count > int.MaxValue)
            return (null, invalid);
        if (goods.LimitNum > 0 && bought + count > goods.LimitNum)
            return (null, "tip.Mall_Limit_Buy");

        var price = goods.Price1;
        if (price.Count == 0)
            price = goods.Price2;
        var reward = goods.Gdpln;
        if (price.Count is not (0 or 2 or 5) || reward.Count != 5 || reward[4] == 0 ||
            (ulong)reward[4] * count > int.MaxValue ||
            (price.Count > 0 && (price[0] == 0 || (ulong)price[^1] * count > uint.MaxValue)))
            return (null, invalid);

        var amount = price.Count > 0 ? price[^1] * count : 0;
        var bag = player.InventoryManager.InventoryData.Items.Values;
        var material = price.Count == 5 ? GameResourceTemplateId.FromGdpl(price) : 0;
        if (price.Count == 2 && !player.Data.Attrs.Any(a => a.Gid == RewardGrant.CashGroupId &&
                a.Sid == price[0] * 2 + 1 && a.Val >= amount))
            return (null, "tip.gold_not_enough");
        var costItem = price.Count == 5 ? bag.FirstOrDefault(item => item.TemplateId == material &&
            item.ItemCount >= amount && !InventoryFlags.Protected(item) &&
            !InventoryExpiry.Expired(item, DateTimeOffset.UtcNow.ToUnixTimeSeconds())) : null;
        if (price.Count == 5 && costItem == null)
            return (null, "tip.NotEnoughItem");

        reward[4] *= count;
        if (reward[0] == 5)
        {
            var template = GameResourceTemplateId.FromGdpl(reward);
            var owned = bag.FirstOrDefault(item => item.TemplateId == template)?.ItemCount ?? 0;
            if (!GameData.SuppliesData.TryGetValue(template, out var supplies) ||
                (ulong)owned + reward[4] > InventoryManager.GetSuppliesMaxCount(supplies))
                return (null, invalid);
        }

        // Purchases are processed sequentially on this connection. A duplicate unique item,
        // closed template or missing resource produces no grant and must never consume the price.
        var oldItems = sync.Items.Count;
        var oldCustom = sync.Custom.Count;
        var oldCore = sync.Core.Count;
        if (reward[0] == 1 && OfflineDlcShops.IsHistorical(goods.ShopId))
        {
            // Include the new character, initial weapon and skin in one committed sync.
            var card = new SimpleItem { G = 1, D = reward[1], P = reward[2], L = reward[3], Count = reward[4] };
            var template = GameResourceTemplateId.FromGdpl(reward);
            if (!MailEquipment.CanGrant(card, template) ||
                !await MailEquipment.Grant(player, sync, card, template, Random.Shared)) return (null, invalid);
        }
        else if (!await ShopDelivery.GrantAsync(player, sync, [reward], hasReceipt)) return (null, invalid);
        if (reward[0] == 1 && OfflineDlcShops.IsHistorical(goods.ShopId) &&
            sync.Items.Count == oldItems && sync.Custom.Count == oldCustom && sync.Core.Count == oldCore)
            return (null, invalid);

        if (amount > 0 && (price.Count == 2 && !RewardGrant.TryConsumeCash(player, sync, price[0], amount) ||
            costItem != null && !RewardGrant.TryConsumeItem(player, sync, costItem, amount)))
            return (null, invalid);
        OfflineActivityQuests.RecordEvent(player, sync, 8, 0, 1);
        AddBought(player, sync, goods.GoodsId, count);
        SyncGoodsPurchaseState(player, sync, goods.GoodsId);
        return (reward, null);
    }

    public static async Task HandleBuyAsync(Connection connection, string param)
    {
        var obj = ParseNode(param) as JsonObject;
        var goodsId = ReadGoodsId(obj);
        var count = obj != null && (obj.ContainsKey("nCount") || obj.ContainsKey("Count"))
            ? ToUInt(obj["nCount"] ?? obj["Count"]) : 1u;
        var player = connection.Player!;
        const string callback = "ShopLogic_BuyGoods";
        var period = LocalTables.Value(obj, "nOfflinePeriod");
        var history = obj?.ContainsKey("nOfflinePeriod") == true;
        ShopGoodsExcel? goods;
        if (history)
        {
            goods = OfflineDlcShops.Find(goodsId);
            if (goods == null || !OfflineDlcShops.CanBuy(player, period, goods, count))
            {
                await HistoryError(connection, callback, period, goods?.ShopId ?? 0, goodsId);
                return;
            }
        }
        else if (goodsId == 0 || !GameData.ShopGoodsData.TryGetValue(goodsId, out goods))
        {
            await CallGSRouter.RejectShopRequest(connection);
            return;
        }
        var sync = new NtfSyncPlayer();
        if (!history && GameData.ShopTabData.TryGetValue(goods.ShopId, out var tab) &&
            ReadShelf(player, goods.ShopId).Expired(tab, OfflineActivityState.SignDayNow()))
        {
            // A purchase can race the free rotation. Show the new shelf first.
            await SendShelf(connection, new JsonObject { ["nShopId"] = goods.ShopId }.ToJsonString(), false);
            return;
        }
        using var receipt = new ShopReceipt(player);
        var (reward, error) = await BuyAsync(player, sync, goods, count, hasReceipt: true);
        if (history && reward != null && goods.Gdpln[0] == 1)
            BuildGoodsList(player, goods.ShopId, sync);
        if (reward == null || !receipt.Commit())
        {
            if (history) await HistoryError(connection, callback, period, goods.ShopId, goodsId, error);
            else await CallGSRouter.RejectShopRequest(connection, error: error);
            return;
        }

        var rsp = new JsonObject
        {
            ["nShopId"] = (int)goods.ShopId,
            ["nGoodsId"] = (int)goods.GoodsId,
            ["nCount"] = (int)count,
            ["nBuyCount"] = (int)GetBought(player, goods.GoodsId),
            // Shop.lua passes tbGoods directly to GetActualItemsUseMode(),
            // which expects one GDPLN row rather than an array of rows.
            ["tbGoods"] = ToJsonArray(reward)
        };
        if (history) rsp["nOfflinePeriod"] = period;
        await CallGSRouter.SendScript(connection, callback, rsp.ToJsonString(), sync);
    }

    private static JsonArray ToJsonArray(IEnumerable<uint> values)
    {
        var result = new JsonArray();
        foreach (var value in values)
            result.Add((int)value);
        return result;
    }

    public static JsonNode? ParseNode(string? param)
    {
        if (string.IsNullOrWhiteSpace(param))
            return new JsonObject();
        try
        {
            return JsonNode.Parse(param);
        }
        catch
        {
            return new JsonObject();
        }
    }

    public static uint ToUInt(JsonNode? node)
    {
        if (node is not JsonValue value)
            return 0;
        if (value.TryGetValue<uint>(out var u))
            return u;
        if (value.TryGetValue<int>(out var i) && i > 0)
            return (uint)i;
        if (value.TryGetValue<long>(out var l) && l is > 0 and <= uint.MaxValue)
            return (uint)l;
        if (value.TryGetValue<string>(out var s) && uint.TryParse(s, out var parsed))
            return parsed;
        return 0;
    }

    private static long ParseCompactTime(string raw, long fallback)
    {
        var normalized = (raw ?? "").Trim().Trim('[', ']');
        if (normalized.Length >= 12 && long.TryParse(normalized.AsSpan(0, 12), out var compact))
            return compact;
        if (long.TryParse(normalized, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0)
            return value;
        return fallback;
    }
}

[CallGSApi("ShopLogic_GetGoodsList")]
public class ShopLogic_GetGoodsList : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        ShopService.SendShelf(connection, param, refresh: false);
}

[CallGSApi("ShopLogic_RefreshGoods")]
public class ShopLogic_RefreshGoods : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        ShopService.SendShelf(connection, param, refresh: true);
}

[CallGSApi("ShopLogic_UpdateShop")]
public class ShopLogic_UpdateShop : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        ShopService.SendShelf(connection, param, refresh: true);
}

[CallGSApi("ShopLogic_BuyGoods")]
public class ShopLogic_BuyGoods : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
        => ShopService.HandleBuyAsync(connection, param);
}

[CallGSApi("ShopLogic_Buy")]
public class ShopLogic_Buy : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
        => ShopService.HandleBuyAsync(connection, param);
}

[CallGSApi("ShopLogic_BuyItem")]
public class ShopLogic_BuyItem : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
        => ShopService.HandleBuyAsync(connection, param);
}

[CallGSApi("ShopLogic_ExchangeGoods")]
public class ShopLogic_ExchangeGoods : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
        => ShopService.HandleBuyAsync(connection, param);
}
