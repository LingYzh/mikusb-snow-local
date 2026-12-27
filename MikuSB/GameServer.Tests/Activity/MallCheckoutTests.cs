using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database;
using MikuSB.Database.Inventory;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.Shop;
using Newtonsoft.Json;
using SqlSugar;
using Xunit;

namespace MikuSB.GameServer.Tests.Activity;

[Collection("Offline progress")]
public sealed class MallCheckoutTests : IDisposable
{
    private const long Now = 1796083200;
    private readonly SqlSugarScope? previous = DatabaseHelper.sqlSugarScope;
    private readonly SqlSugarScope db = new(new ConnectionConfig
    {
        ConnectionString = "Data Source=:memory:;Pooling=False;",
        DbType = DbType.Sqlite,
        IsAutoCloseConnection = false,
        ConfigureExternalServices = new ConfigureExternalServices { SerializeService = new CustomSerializeService() }
    });
    private readonly PlayerInstance player;
    private readonly Dictionary<uint, IbGoodsExcel?> goodsBefore = [];
    private readonly Dictionary<ulong, OtherItemExcel?> itemsBefore = [];
    private readonly List<ItemBoxExcel>? boxBefore = GameData.ItemBoxes.GetValueOrDefault(99u);

    public MallCheckoutTests(OfflineProgressData fixture)
    {
        player = fixture.NewPlayer();
        db.CodeFirst.InitTables<PlayerGameData, InventoryData>();
        db.Insertable(player.Data).ExecuteCommand();
        db.Insertable(player.InventoryManager.InventoryData).ExecuteCommand();
        DatabaseHelper.sqlSugarScope = db;
        AddGoods("""{"GoodsId":601,"Type":4,"Item":[5,26,1,4,3],"Cost":[100,10],"Cost2":[1,10]}""");
        AddGoods("""{"GoodsId":602,"Type":4,"Item":[5,26,1,4,4],"Cost2":[2,20]}""");
        AddGoods("""{"GoodsId":603,"Type":4,"Item":[5,26,1,4,2],"Cost":[100,99]}""");
        AddGoods("""{"GoodsId":604,"Type":4,"Item":[5,26,1,4,3],"Cost2":[1,10],"LimitType":1,"LimitTimes":1}""");
        AddGoods("""{"GoodsId":605,"Type":4,"Item":[5,26,1,4,1],"Cost2":[1,101],"OffRate":74.5,"OffStartTime":"[202612010400]","OffEndTime":"[202612030400]","StartTime":"[202612010400]","EndTime":"[202612040400]"}""");
        AddGoods("""{"GoodsId":210,"Type":6,"Item":[4,3,2,2,60],"Cost2":[1,6],"tbParam":[60,0]}""");
        AddGoods("""{"GoodsId":211,"Type":6,"Item":[4,3,2,3,300],"Cost2":[1,30],"tbParam":[300,30]}""");
        AddGoods("""{"GoodsId":201,"Type":2,"Item":[5,11,1,4,1],"Cost2":[1,30],"tbParam":[2,30]}""");
        AddItem("""{"Genre":4,"Detail":3,"Particular":2,"Level":2,"LuaType":"gold_box","UseMode":1,"Param1":1}""");
        AddItem("""{"Genre":4,"Detail":3,"Particular":2,"Level":3,"LuaType":"gold_box","UseMode":1,"Param1":1}""");
        AddItem("""{"Genre":4,"Detail":3,"Particular":4,"Level":1,"LuaType":"monthcard_box","Param1":30,"Param2":90,"Param3":1}""");
        GameData.ItemBoxes[99] = [new() { Index = 99, ObtainType = "Fix", GDPLN = [4,3,2,1,300] },
                                  new() { Index = 99, ObtainType = "Fix", GDPLN = [4,3,4,1,1] }];
    }

    public void Dispose()
    {
        foreach (var (id, value) in goodsBefore)
            if (value == null) GameData.IbGoodsData.Remove(id); else GameData.IbGoodsData[id] = value;
        foreach (var (id, value) in itemsBefore)
            if (value == null) GameData.OtherItemData.Remove(id); else GameData.OtherItemData[id] = value;
        if (boxBefore == null) GameData.ItemBoxes.Remove(99); else GameData.ItemBoxes[99] = boxBefore;
        DatabaseHelper.sqlSugarScope = previous;
        db.Dispose();
    }

    private void AddGoods(string json)
    {
        var row = JsonConvert.DeserializeObject<IbGoodsExcel>(json)!;
        goodsBefore[row.GoodsId] = GameData.IbGoodsData.GetValueOrDefault(row.GoodsId);
        row.Loaded();
    }
    private void AddItem(string json)
    {
        var row = JsonConvert.DeserializeObject<OtherItemExcel>(json)!;
        var id = row.GetId();
        itemsBefore[id] = GameData.OtherItemData.GetValueOrDefault(id);
        row.Loaded();
    }
    private void Set(uint g, uint s, uint value) => RewardGrant.GetOrCreateAttr(player, g, s).Val = value;
    private uint Get(uint g, uint s, bool stored = false) => (stored ? db.Queryable<PlayerGameData>().Single() : player.Data)
        .Attrs.FirstOrDefault(a => a.Gid == g && a.Sid == s)?.Val ?? 0;
    private uint Count(bool stored = false) => (stored ? db.Queryable<InventoryData>().Single() : player.InventoryManager.InventoryData)
        .Items.Values.FirstOrDefault(i => i.TemplateId == GameResourceTemplateId.FromGdpl(5, 26, 1, 4))?.ItemCount ?? 0;
    private void Save() { Assert.True(DatabaseHelper.TrySaveDatabaseType(player.Data)); Assert.True(DatabaseHelper.TrySaveDatabaseType(player.InventoryManager.InventoryData)); }
    private static JsonObject Order(uint id, int type = 4, int index = 2, uint? currency = null, uint? price = null)
    {
        var result = new JsonObject { ["nGoodsId"] = id, ["nType"] = type, ["nCount"] = 1, ["nIndex"] = index };
        if (currency.HasValue) result["nLocalCurrency"] = currency.Value;
        if (price.HasValue) result["nLocalPrice"] = price.Value;
        return result;
    }
    private Task<(JsonNode Payload, MikuSB.Proto.NtfSyncPlayer? Sync)> Single(JsonObject row, long now = Now) =>
        IBLogic_BuyGoods.Checkout(player, row, false, now);
    private Task<(JsonNode Payload, MikuSB.Proto.NtfSyncPlayer? Sync)> Cart(params JsonObject[] rows) =>
        IBLogic_BuyGoods.Checkout(player, new JsonArray(rows), true, Now);
    private static void Failed((JsonNode Payload, MikuSB.Proto.NtfSyncPlayer? Sync) result) { Assert.NotNull(result.Payload["sErr"]); Assert.Null(result.Sync); }

    [Fact]
    public async Task SinglePurchasesDeductTheConfiguredCurrencyAndPersistDelivery()
    {
        Set(1, 3, 100); Set(1, 5, 100); Save();
        Failed(await Single(Order(601, index: 1)));
        Assert.Equal(100u, Get(1, 3));
        Assert.NotNull((await Single(Order(601, currency: 1, price: 10))).Sync);
        Assert.NotNull((await Single(Order(602, currency: 2, price: 20))).Sync);
        Assert.NotNull((await Single(Order(603, index: 1, currency: 0, price: 0))).Sync);
        foreach (var stored in new[] { false, true })
        {
            Assert.Equal(90u, Get(1, 3, stored)); Assert.Equal(80u, Get(1, 5, stored));
            Assert.Equal(9u, Count(stored)); Assert.Equal(1u, Get(26, 601, stored));
        }
    }

    [Fact]
    public async Task CartChargesAllLinesTogetherAndRejectsInvalidOrUnaffordableOrders()
    {
        Set(1, 3, 100); Set(1, 5, 19); Save();
        Failed(await Cart(Order(601), Order(602)));
        Failed(await Cart(Order(601), Order(601)));
        Failed(await Cart(Order(601, currency: 1, price: 9), Order(602)));
        foreach (var stored in new[] { false, true })
        { Assert.Equal(100u, Get(1, 3, stored)); Assert.Equal(19u, Get(1, 5, stored)); Assert.Equal(0u, Count(stored)); }
        Set(1, 5, 20); Save();
        var result = await Cart(Order(601), Order(602));
        Assert.Equal(2, result.Payload.AsArray().Count); Assert.NotNull(result.Sync);
        foreach (var stored in new[] { false, true })
        { Assert.Equal(90u, Get(1, 3, stored)); Assert.Equal(0u, Get(1, 5, stored)); Assert.Equal(7u, Count(stored)); }
    }

    [Fact]
    public async Task CartCapacityFailureRestoresAllBalancesAndPurchases()
    {
        Set(1, 3, 100); Set(1, 5, 100);
        await RewardGrant.GrantAsync(player, new(), [5, 26, 1, 4, 99993]); Save();
        Failed(await Cart(Order(601), Order(602)));
        foreach (var stored in new[] { false, true })
        { Assert.Equal(100u, Get(1, 3, stored)); Assert.Equal(100u, Get(1, 5, stored)); Assert.Equal(99993u, Count(stored)); Assert.Equal(0u, Get(26, 601, stored)); }
    }

    [Fact]
    public async Task RecheckingTheSameOrderDoesNotReparentOrMutateIt()
    {
        var order = Order(604);
        Set(1, 3, 25);
        Save();
        var first = await Single(order);
        Assert.NotNull(first.Sync);
        Assert.Null(first.Payload.Parent);
        Assert.Null(order.Parent);
        Failed(await Single(order));
        Assert.Equal(15u, Get(1, 3, true));
    }

    [Fact]
    public async Task CartSumsPricesOfTheSameCurrencyBeforeCharging()
    {
        Set(1, 3, 19); Save();
        Failed(await Cart(Order(601), Order(604)));
        Assert.Equal(19u, Get(1, 3)); Assert.Equal(0u, Count());
        Set(1, 3, 20); Save();
        Assert.NotNull((await Cart(Order(601), Order(604))).Sync);
        Assert.Equal(0u, Get(1, 3, true)); Assert.Equal(6u, Count(true));
    }

    [Theory]
    [InlineData("Player")]
    [InlineData("inventory_data")]
    public async Task FailedDatabaseCommitRestoresAndCanRetry(string table)
    {
        Set(1, 3, 100); Save();
        db.Ado.ExecuteCommand($"CREATE TRIGGER reject_mall BEFORE UPDATE ON [{table}] BEGIN SELECT RAISE(IGNORE); END");
        Failed(await Single(Order(601)));
        foreach (var stored in new[] { false, true })
        { Assert.Equal(100u, Get(1, 3, stored)); Assert.Equal(0u, Count(stored)); Assert.Equal(0u, Get(26, 601, stored)); }
        db.Ado.ExecuteCommand("DROP TRIGGER reject_mall");
        Assert.NotNull((await Single(Order(601))).Sync);
        Assert.Equal(90u, Get(1, 3, true)); Assert.Equal(3u, Count(true));
    }

    [Fact]
    public async Task DailyLimitResetsOnTheNextChinaDay()
    {
        Set(1, 3, 100); Save();
        Assert.NotNull((await Single(Order(604))).Sync);
        Failed(await Single(Order(604)));
        Assert.NotNull((await Single(Order(604), Now + 86400)).Sync);
        Assert.Equal(80u, Get(1, 3, true)); Assert.Equal(1u, Get(26, 604, true)); Assert.Equal(6u, Count(true));
    }

    [Fact]
    public async Task FractionalDiscountAndAvailabilityAreCheckedAgainstServerTime()
    {
        Set(1, 3, 1000); Save();
        var inside = new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        Failed(await Single(Order(605, currency: 1, price: 74), inside));
        Assert.NotNull((await Single(Order(605, currency: 1, price: 75), inside)).Sync);
        var noDiscount = new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        Assert.NotNull((await Single(Order(605, currency: 1, price: 101), noDiscount)).Sync);
        var closed = new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        Failed(await Single(Order(605), closed));
        Assert.Equal(824u, Get(1, 3, true)); Assert.Equal(2u, Count(true));
    }

    [Theory]
    [InlineData(210u, 6u, 120u, 60u)]
    [InlineData(211u, 30u, 600u, 330u)]
    public async Task CurrencyProductsGrantFirstAndRepeatBonuses(uint id, uint price, uint first, uint repeat)
    {
        Set(1, 3, 100); Save();
        Assert.NotNull((await Single(Order(id, type: 6))).Sync);
        Assert.Equal(first, Get(1, 5, true));
        Assert.NotNull((await Single(Order(id, type: 6))).Sync);
        Assert.Equal(first + repeat, Get(1, 5, true)); Assert.Equal(100u - 2 * price, Get(1, 3, true));
        Assert.Equal(2u, Get(26, id, true));
    }

    [Fact]
    public async Task InsufficientMonthCardBalanceDoesNotChangeExpiryOrGrant()
    {
        Set(1, 3, 29); Set(26, 0, (uint)(Now + 86400)); Save();
        Failed(await Single(Order(201, type: 2)));
        foreach (var stored in new[] { false, true })
        { Assert.Equal((uint)(Now + 86400), Get(26, 0, stored)); Assert.Equal(29u, Get(1, 3, stored)); Assert.Equal(0u, Get(1, 5, stored)); Assert.Equal(0u, Get(26, 201, stored)); }
    }

    [Fact]
    public async Task LobbySyncSeedsNewBalancesOnceAndPreservesSpendingAfterReload()
    {
        player.BuildPlayerAttr();
        Assert.Equal(999_999_999u, Get(1, 3));
        Assert.Equal(999_999_999u, Get(1, 5));
        Set(1, 3, 10);
        Set(1, 5, 25);
        Save();
        var cart = new JsonArray(Order(601), Order(602));
        Assert.NotNull((await IBLogic_BuyGoods.Checkout(player, cart, true, Now)).Sync);
        var reloaded = new PlayerInstance(db.Queryable<PlayerGameData>().Single());
        reloaded.BuildPlayerAttr();
        reloaded.BuildPlayerAttr(true);
        Assert.Equal(0u, reloaded.Data.Attrs.Single(a => a.Gid == 1 && a.Sid == 3).Val);
        Assert.Equal(5u, reloaded.Data.Attrs.Single(a => a.Gid == 1 && a.Sid == 5).Val);
        Assert.Equal(0, reloaded.BuildMoneySync()["."]);
    }

    [Fact]
    public async Task MonthCardPurchaseChargesAndPersistsEntitlementAndImmediateReward()
    {
        Set(1, 3, 30); Save();
        Assert.NotNull((await Single(Order(201, type: 2))).Sync);
        var boundary = ((Now + 14400) / 86400) * 86400 - 14400;
        foreach (var stored in new[] { false, true })
        { Assert.Equal(0u, Get(1, 3, stored)); Assert.Equal(300u, Get(1, 5, stored)); Assert.Equal((uint)(boundary + 30 * 86400), Get(26, 0, stored)); Assert.Equal(1u, Get(26, 201, stored)); }
    }
}
