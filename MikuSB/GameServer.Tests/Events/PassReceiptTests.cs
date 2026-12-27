using MikuSB.Data;
using MikuSB.Database;
using MikuSB.Database.Inventory;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.BattlePass;
using MikuSB.GameServer.Tests.Activity;
using MikuSB.Proto;
using SqlSugar;
using Xunit;

namespace MikuSB.GameServer.Tests.Events;

[Collection("Offline progress")]
public sealed class PassReceiptTests : IDisposable
{
    private const string Level = "BattlePassLogic_GetPassAward";
    private const string Tasks = "BattlePassLogic_QuickGetReward";
    private static readonly DateTimeOffset Monday = new(2026, 4, 13, 4, 0, 0, TimeSpan.FromHours(8));
    private readonly SqlSugarScope? previous = DatabaseHelper.sqlSugarScope;
    private readonly SqlSugarScope db = new(new ConnectionConfig
    {
        ConnectionString = "Data Source=:memory:;Pooling=False;",
        DbType = DbType.Sqlite,
        IsAutoCloseConnection = false,
        ConfigureExternalServices = new ConfigureExternalServices { SerializeService = new CustomSerializeService() }
    });
    private readonly PlayerInstance player;
    private readonly uint[] original = GameData.BattlePassLevels[24][1].NormalAward;
    private InventoryData Bag => player.InventoryManager.InventoryData;

    public PassReceiptTests(OfflineProgressData fixture)
    {
        player = fixture.NewPlayer();
        db.CodeFirst.InitTables<PlayerGameData, InventoryData>();
        OfflineBattlePass.Refresh(player, null, OfflineActivityState.SignDay(Monday.ToUnixTimeSeconds()));
        Set(25, 3, 1000);
        db.Insertable(player.Data).ExecuteCommand();
        db.Insertable(Bag).ExecuteCommand();
        DatabaseHelper.sqlSugarScope = db;
        GameData.BattlePassLevels[24][1].NormalAward = [5, 26, 1, 4, 3];
    }

    public void Dispose()
    {
        GameData.BattlePassLevels[24][1].NormalAward = original;
        DatabaseHelper.sqlSugarScope = previous;
        db.Dispose();
    }

    private void Set(uint group, uint id, uint value) => RewardGrant.GetOrCreateAttr(player, group, id).Val = value;
    private uint Get(uint group, uint id, bool stored = false) =>
        (stored ? db.Queryable<PlayerGameData>().Single() : player.Data).Attrs
            .SingleOrDefault(a => a.Gid == group && a.Sid == id)?.Val ?? 0;
    private void Reject(string table) => db.Ado.ExecuteCommand(
        $"CREATE TRIGGER reject_pass BEFORE UPDATE ON [{table}] BEGIN SELECT RAISE(IGNORE); END");
    private void Allow() => db.Ado.ExecuteCommand("DROP TRIGGER reject_pass");

    [Fact]
    public async Task Unknown_currency_blocks_both_tracks_without_advancing_either_receipt()
    {
        GameData.BattlePassLevels[24][1].NormalAward = [4, 3, 9876, 1, 10];
        Set(25, 2, 1);
        var (reply, sync) = await BattlePassLogic_ClientRefresh.Process(player, Level, "", Monday);
        Assert.Empty(reply["tbAwards"]!.AsArray());
        Assert.Equal(0, sync.CalculateSize());
        Assert.Equal(0u, Get(25, 100));
        Assert.Equal(0u, Get(25, 200));
        Assert.Equal(0u, Get(1, 5));
    }

    [Theory]
    [InlineData("Player")]
    [InlineData("inventory_data")]
    public async Task Failed_dual_track_commit_preserves_both_receipts_cash_and_stack(string table)
    {
        Set(25, 2, 1);
        Assert.True(DatabaseHelper.TrySaveDatabaseType(player.Data));
        var next = Bag.NextUniqueUid;
        Reject(table);
        var (reply, sync) = await BattlePassLogic_ClientRefresh.Process(player, Level, "", Monday);
        Assert.Empty(reply["tbAwards"]!.AsArray());
        Assert.Equal("ui.TxtNotOpen", reply["sErr"]!.ToString());
        Assert.Equal(reply["sErr"]!.ToString(), reply["sError"]!.ToString());
        Assert.Equal(0, sync.CalculateSize());
        foreach (var stored in new[] { false, true })
        {
            Assert.Equal(0u, Get(25, 100, stored));
            Assert.Equal(0u, Get(25, 200, stored));
            Assert.Equal(0u, Get(1, 5, stored));
            var bag = stored ? db.Queryable<InventoryData>().Single() : Bag;
            Assert.Empty(bag.Items);
            Assert.Equal(next, bag.NextUniqueUid);
        }
        Allow();
        var retry = await BattlePassLogic_ClientRefresh.Process(player, Level, "", Monday);
        Assert.Equal(2, retry.Reply["tbAwards"]!.AsArray().Count);
        Assert.Equal(3u, Assert.Single(db.Queryable<InventoryData>().Single().Items.Values).ItemCount);
        Assert.Equal(20u, Get(1, 5, true));
        Assert.Empty((await BattlePassLogic_ClientRefresh.Process(player, Level, "", Monday)).Reply["tbAwards"]!.AsArray());
    }

    [Fact]
    public async Task Task_failure_at_week_boundary_restores_day_marker_weekly_caps_and_old_receipt()
    {
        const string request = """{"tbIdList":[[1,5001],[1,5001]]}""";
        var sunday = OfflineActivityState.SignDay(Monday.AddSeconds(-1).ToUnixTimeSeconds());
        Set(OfflineActivityQuests.LoginDayGroup, 2, sunday);
        Set(25, 5, 1000);
        Set(7, 5001, 3);
        Set(7, 6001, 5);
        Assert.True(DatabaseHelper.TrySaveDatabaseType(player.Data));
        Reject("Player");
        var fail = await BattlePassLogic_ClientRefresh.Process(player, Tasks, request, Monday);
        Assert.Empty(fail.Reply["tbAwards"]!.AsArray());
        Assert.Equal(0, fail.Sync.CalculateSize());
        foreach (var stored in new[] { false, true })
        {
            Assert.Equal(sunday, Get(OfflineActivityQuests.LoginDayGroup, 2, stored));
            Assert.Equal(5u, Get(7, 6001, stored));
            Assert.Equal(3u, Get(7, 5001, stored));
            Assert.Equal(1000u, Get(25, 5, stored));
            Assert.Equal(1000u, Get(25, 3, stored));
        }
        Allow();
        var retry = await BattlePassLogic_ClientRefresh.Process(player, Tasks, request, Monday);
        Assert.Single(retry.Reply["tbAwards"]!.AsArray());
        Assert.Equal(1200u, Get(25, 3, true));
        Assert.Equal(200u, Get(25, 5, true));
        Assert.Equal(2u, Get(7, 6001, true));
        Assert.Empty((await BattlePassLogic_ClientRefresh.Process(player, Tasks, request, Monday)).Reply["tbAwards"]!.AsArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Legacy_uid_collision_and_full_stack_leave_the_level_payable(bool collision)
    {
        var uid = Bag.NextUniqueUid;
        var template = GameResourceTemplateId.FromGdpl(5, 26, 1, 4);
        var old = new BaseGameItemInfo { UniqueId = uid, TemplateId = collision ? 123 : template, ItemCount = 99997 };
        Bag.Items[uid] = old;
        if (!collision) Bag.NextUniqueUid++;
        var action = LocalPassRewards.Options(player, "pass", Monday).Single(o => o.Id == 10002);
        var sync = new NtfSyncPlayer();
        await LocalPassRewards.Claim(player, sync, "pass", action.Id, action.Key, Monday);
        Assert.Equal(0, sync.CalculateSize());
        var native = await BattlePassLogic_ClientRefresh.Process(player, Level, "", Monday);
        Assert.Empty(native.Reply["tbAwards"]!.AsArray());
        Assert.Equal(0, native.Sync.CalculateSize());
        Assert.Equal(0u, Get(25, 100));
        Assert.Same(old, Bag.Items[uid]);
        Assert.Equal(99997u, old.ItemCount);
        if (collision) Bag.NextUniqueUid++;
        else old.ItemCount--;
        await LocalPassRewards.Claim(player, sync, "pass", action.Id, action.Key, Monday);
        Assert.Equal(1u, Get(25, 100, true));
        Assert.Equal(collision ? 3u : 99999u, Bag.Items.Values.Single(i => i.TemplateId == template).ItemCount);
    }
}
