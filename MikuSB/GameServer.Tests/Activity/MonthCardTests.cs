using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database;
using MikuSB.Database.Inventory;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.Shop;
using MikuSB.Proto;
using MikuSB.Util;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SqlSugar;
using Xunit;

namespace MikuSB.GameServer.Tests.Activity;

[Collection("Offline progress")]
public sealed class MonthCardTests : IDisposable
{
    private readonly PlayerInstance player;
    private readonly ulong template = GameResourceTemplateId.FromGdpl(4, 3, 4, 1);
    private readonly OtherItemExcel? oldCard;
    private readonly List<ItemBoxExcel>? oldBox;
    private readonly IbGoodsExcel goods = JsonConvert.DeserializeObject<IbGoodsExcel>(
        """{"GoodsId":201,"Type":2,"Item":[5,11,1,4,1],"tbParam":[2,30]}""")!;
    private const long Now = 1796083200; // UTC, fixed independently of wall clock

    public MonthCardTests(OfflineProgressData data)
    {
        player = data.NewPlayer();
        oldCard = GameData.OtherItemData.GetValueOrDefault(template);
        oldBox = GameData.ItemBoxes.GetValueOrDefault(99u);
        GameData.OtherItemData[template] = JsonConvert.DeserializeObject<OtherItemExcel>(
            """{"Genre":4,"Detail":3,"Particular":4,"Level":1,"LuaType":"monthcard_box","Param1":30,"Param2":90,"Param3":1}""")!;
        GameData.ItemBoxes[99] = [new() { Index=99, ObtainType="Fix", GDPLN=[4,3,2,1,300] },
                                  new() { Index=99, ObtainType="Fix", GDPLN=[4,3,4,1,1] }];
    }
    public void Dispose()
    {
        if (oldCard == null) GameData.OtherItemData.Remove(template); else GameData.OtherItemData[template] = oldCard;
        if (oldBox == null) GameData.ItemBoxes.Remove(99); else GameData.ItemBoxes[99] = oldBox;
    }
    private uint Get(uint g, uint s) => player.Data.Attrs.FirstOrDefault(x => x.Gid == g && x.Sid == s)?.Val ?? 0;
    private void Set(uint g, uint s, uint v) => RewardGrant.GetOrCreateAttr(player, g, s).Val = v;
    private (string? Error, List<List<uint>> Rows) Buy(long now)
    {
        List<List<uint>> rows = [[5, 11, 1, 4, 1]];
        return (OfflineMonthCard.PreparePurchase(player, new NtfSyncPlayer(), goods, rows, now), rows);
    }

    [Theory]
    [InlineData(99999u, 0u)]
    [InlineData(99997u, 2u)]
    public async Task CappedCalendarMaterialsDoNotBlockTheThreeDailyCardRewards(uint held, uint room)
    {
        Set(26, 0, (uint)(Now + 86400));
        await RewardGrant.GrantAsync(player, new(), [5, 26, 1, 4, held]);
        uint[] catalogRow = [5, 26, 1, 4, 5];
        var rewards = new List<IReadOnlyList<uint>> { catalogRow, catalogRow };
        Assert.True(OfflineMonthCard.AddDaily(player, new(), Now, rewards));
        Assert.True(OfflineSignRewards.FitSupplies(player, rewards));
        Assert.Equal(5u, catalogRow[4]);
        Assert.Equal(room, (uint)rewards.Where(r => r[0] == 5 && r[1] == 26).Sum(r => (long)r[4]));
        Assert.Contains(rewards, r => r is [4, 3, 2, 1, 90]);
        Assert.Contains(rewards, r => r is [4, 2, 1, 6, 1]);
        Assert.Contains(rewards, r => r is [5, 28, 1, 1, 1]);
    }
    [Fact]
    public void PurchaseAlignsToSignDayAndRenewalStopsAtLimit()
    {
        var first = Buy(Now); Assert.Null(first.Error); Assert.Equal(new uint[] { 4, 3, 2, 1, 300 }, first.Rows.Single());
        var end = Get(26, 0);
        var boundary = ((Now + 14400) / 86400) * 86400 - 14400;
        Assert.Equal((uint)(boundary + 30 * 86400), end);
        Assert.Null(Buy(Now).Error); Assert.Equal(end + 30u * 86400u, Get(26, 0));
        Assert.Equal("tip.Mall_Limit_MonthCard", Buy(Now).Error);
        Assert.Null(Buy((long)end + 30 * 86400).Error);
    }
    [Fact]
    public void SignBeforePurchasePaysOnceAndRenewalDoesNotRepeat()
    {
        var day = OfflineActivityState.SignDay(Now); Set(50, 14, 2); Set(10009, 1, day);
        var first = Buy(Now); Assert.Null(first.Error); Assert.Equal(4, first.Rows.Count);
        Assert.Equal(new uint[] { 4, 3, 2, 1, 90 }, first.Rows[1]);
        Assert.Single(Buy(Now).Rows);
        var rows = new List<IReadOnlyList<uint>>(); OfflineMonthCard.AddDaily(player, new(), Now, rows); Assert.Empty(rows);
    }
    [Fact]
    public void SignAfterPurchasePaysOnceAndExpiryStopsIt()
    {
        Assert.Single(Buy(Now).Rows);
        var rows = new List<IReadOnlyList<uint>>(); OfflineMonthCard.AddDaily(player, new(), Now, rows); Assert.Equal(3, rows.Count);
        OfflineMonthCard.AddDaily(player, new(), Now, rows); Assert.Equal(3, rows.Count);
        rows.Clear(); OfflineMonthCard.AddDaily(player, new(), Get(26, 0), rows); Assert.Empty(rows);
    }
    [Fact]
    public void OldActiveCardAndUndatedSignDoNotRepay()
    {
        Set(26, 0, (uint)(Now + 86400)); Set(50, 14, 2);
        Assert.Single(Buy(Now).Rows);
        var rows = new List<IReadOnlyList<uint>>(); OfflineMonthCard.AddDaily(player, new(), Now, rows); Assert.Empty(rows);
    }

    [Fact]
    public void AbandonedPurchaseRollsBackExpiryAndDailyReceipt()
    {
        var day = OfflineActivityState.SignDay(Now); Set(50, 14, 2); Set(10009, 1, day);
        using (var receipt = new ShopReceipt(player))
        {
            Assert.Equal(4, Buy(Now).Rows.Count);
            Assert.True(Get(26, 0) > Now);
        }
        Assert.Equal(0u, Get(26, 0));
        Assert.Equal(4, Buy(Now).Rows.Count);
    }
    [Fact]
    public void ChinaFourAmBoundaryStartsTheNextThirtySignDays()
    {
        var boundary = new DateTimeOffset(2026, 12, 1, 20, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        Assert.Null(Buy(boundary - 1).Error);
        Assert.Equal((uint)(boundary + 29 * 86400), Get(26, 0));
        Set(26, 0, 0);
        Assert.Null(Buy(boundary).Error);
        Assert.Equal((uint)(boundary + 30 * 86400), Get(26, 0));
    }

    [Fact]
    public async Task ActivityRequiresActiveCardAndClaimIsTransactionalAndOnceOnly()
    {
        var activity = new ActivityExcel { Id = 51, Class = "monthcard_reward", CustomData = JArray.Parse("[[7,10,1,3,1]]") };
        var (notActive, _) = await OfflineMonthCard.ClaimActivity(player, activity, Now);
        Assert.NotNull(notActive["sErr"]); Assert.Equal(0u, Get(50, 513));
        Assert.Null(Buy(Now).Error);
        var previousRoot = ConfigManager.Config.Path.ResourcePath;
        using var temp = new TestResources();
        ConfigManager.Config.Path.ResourcePath = temp.Path;
        var file = Path.Combine(temp.Path, "item", "templates", "card_skin.json");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, """[{"Genre":7,"Detail":10,"Particular":1,"Level":3,"Close":0}]""");
        const uint icon = 98989898;
        GameData.CardSkinData[icon] = new CardSkinExcel { Genre = 7, Detail = 10, Particular = 1, Level = 3, Icon = icon };
        var bag = player.InventoryManager.InventoryData;
        using var db = new SqlSugarScope(new ConnectionConfig
        {
            ConnectionString = "Data Source=:memory:;Pooling=False;",
            DbType = DbType.Sqlite,
            IsAutoCloseConnection = false,
            ConfigureExternalServices = new ConfigureExternalServices { SerializeService = new CustomSerializeService() }
        });
        db.CodeFirst.InitTables<PlayerGameData, InventoryData>();
        db.Insertable(player.Data).ExecuteCommand(); db.Insertable(bag).ExecuteCommand();
        var previous = DatabaseHelper.sqlSugarScope; DatabaseHelper.sqlSugarScope = db;
        try
        {
            db.Ado.ExecuteCommand("CREATE TRIGGER refuse BEFORE UPDATE ON [Player] BEGIN SELECT RAISE(ABORT,'refused'); END");
            var (failed, _) = await OfflineMonthCard.ClaimActivity(player, activity, Now);
            Assert.NotNull(failed["sErr"]); Assert.Equal(0u, Get(50, 513)); Assert.Empty(bag.Skins);
            db.Ado.ExecuteCommand("DROP TRIGGER refuse");
            var originalCursor = bag.NextUniqueUid;
            bag.NextUniqueUid = uint.MaxValue;
            var (full, _) = await OfflineMonthCard.ClaimActivity(player, activity, Now);
            Assert.NotNull(full["sErr"]); Assert.Equal(0u, Get(50, 513)); Assert.Empty(bag.Skins);
            bag.NextUniqueUid = originalCursor;
            var (ok, sync) = await OfflineMonthCard.ClaimActivity(player, activity, Now);
            Assert.Null(ok["sErr"]); Assert.Single(bag.Skins); Assert.Equal(1u, Get(50, 513)); Assert.NotEmpty(sync.Items);
            var (repeat, _) = await OfflineMonthCard.ClaimActivity(player, activity, Now);
            Assert.NotNull(repeat["sErr"]); Assert.Single(bag.Skins);
            Set(50, 513, 0); // A legacy save can own the skin without this activity flag.
            var (owned, ownedSync) = await OfflineMonthCard.ClaimActivity(player, activity, Now);
            Assert.Null(owned["sErr"]); Assert.Single(bag.Skins); Assert.Empty(ownedSync.Items); Assert.Equal(1u, Get(50, 513));
        }
        finally { DatabaseHelper.sqlSugarScope = previous; GameData.CardSkinData.Remove(icon); ConfigManager.Config.Path.ResourcePath = previousRoot; }
    }

    private sealed class TestResources : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("monthcard-test-");
        internal string Path => directory.FullName;
        public void Dispose() => directory.Delete(true);
    }
}
