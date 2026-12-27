using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.Achievement;
using MikuSB.Proto;
using SqlSugar;
using Xunit;

namespace MikuSB.GameServer.Tests.Activity;

[Collection("Offline progress")]
public sealed class AchievementReadRetryTests : IDisposable
{
    private readonly SqlSugarScope? previous = DatabaseHelper.sqlSugarScope;
    private readonly SqlSugarScope db = new(new ConnectionConfig
    {
        ConnectionString = "Data Source=:memory:;Pooling=False;",
        DbType = DbType.Sqlite,
        IsAutoCloseConnection = false,
        ConfigureExternalServices = new ConfigureExternalServices { SerializeService = new CustomSerializeService() }
    });
    private readonly PlayerInstance player;
    private int writes;

    public AchievementReadRetryTests(OfflineProgressData data)
    {
        player = data.NewPlayer();
        db.CodeFirst.InitTables<PlayerGameData>();
        db.Insertable(player.Data).ExecuteCommand();
        db.Aop.OnLogExecuting = (sql, _) =>
        {
            if (sql.TrimStart().StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase))
                writes++;
        };
        DatabaseHelper.sqlSugarScope = db;
    }

    public void Dispose()
    {
        DatabaseHelper.sqlSugarScope = previous;
        db.Dispose();
    }

    private NtfSyncPlayer Read(string param, bool weekly = false) =>
        AchievementExtend_WeeklyRedDot.Apply(player, param, weekly);

    private static void Check(NtfSyncPlayer sync, uint gid, uint sid, uint expected)
    {
        Assert.Equal(expected, sync.Custom[gid * 10000 + sid]);
        Assert.Equal(expected, sync.Custom[(gid << 16) | sid]);
    }

    [Fact]
    public void Weekly_retry_echoes_only_the_requested_valid_slots_without_writing_again()
    {
        RewardGrant.GetOrCreateAttr(player, 8, 201).Val = 4;
        var first = Read("""{"tbList":[201,201,203,101,20101,299,300]}""", weekly: true);
        Assert.Equal(4, first.Custom.Count);
        Check(first, 8, 201, 5);
        Check(first, 8, 203, 1);
        Assert.Equal(1, writes);

        var retry = Read("""{"tbList":[201,201,101,299]}""", weekly: true);
        Assert.Equal(2, retry.Custom.Count);
        Check(retry, 8, 201, 5);
        Assert.Equal(1, writes);

        var mixed = Read("""{"tbList":[201,225]}""", weekly: true);
        Assert.Equal(4, mixed.Custom.Count);
        Check(mixed, 8, 201, 5);
        Check(mixed, 8, 225, 1);
        Assert.Equal(2, writes);
    }

    [Fact]
    public void Pop_retry_returns_current_masks_on_both_sides_of_the_thirty_bit_boundary()
    {
        // Three adjacent branch tasks from achievement.json, spanning slots 357 and 358.
        new DailyAchievementExcel { ID = 10708, Group = 4, Type = 75 }.Loaded();
        new DailyAchievementExcel { ID = 10709, Group = 4, Type = 130 }.Loaded();
        new DailyAchievementExcel { ID = 10710, Group = 4, Type = 1 }.Loaded();
        try
        {
            const string batch = """{"tbList":[10709,10710,10709]}""";
            var first = Read(batch);
            Assert.Equal(4, first.Custom.Count);
            Check(first, 111, 357, 1u << 29);
            Check(first, 111, 358, 1);
            Assert.Equal(1, writes);

            var mixed = Read("""{"tbList":[10709,10708,10710,0]}""");
            const uint mask = (1u << 29) | (1u << 28);
            Assert.Equal(4, mixed.Custom.Count);
            Check(mixed, 111, 357, mask);
            Check(mixed, 111, 358, 1);
            Assert.Equal(2, writes);

            var row = db.Queryable<PlayerGameData>().Single(p => p.Uid == player.Uid);
            Assert.Equal(mask, row.Attrs.Single(a => a.Gid == 111 && a.Sid == 357).Val);
            Assert.Equal(1u, row.Attrs.Single(a => a.Gid == 111 && a.Sid == 358).Val);
            var retry = AchievementExtend_WeeklyRedDot.Apply(new PlayerInstance(row), batch, false);
            Assert.Equal(4, retry.Custom.Count);
            Check(retry, 111, 357, mask);
            Check(retry, 111, 358, 1);
            Assert.Equal(2, writes);
        }
        finally
        {
            foreach (var id in new uint[] { 10708, 10709, 10710 })
                GameData.AchievementTasks.Remove(id);
        }
    }

    [Fact]
    public void Pop_retry_preserves_daily_branch_and_achievement_flags()
    {
        const string batch = """{"tbList":[101,10102,10103,20101,20101]}""";
        for (var i = 0; i < 2; i++)
        {
            var sync = Read(batch);
            Assert.Equal(6, sync.Custom.Count);
            Check(sync, 111, 4, 1u << 11);
            Check(sync, 111, 337, (1u << 22) | (1u << 23));
            Check(sync, 111, 671, 1u << 1);
            Assert.Equal(1, writes);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Unknown_ids_or_malformed_requests_do_not_sync_create_or_save(bool weekly)
    {
        var count = player.Data.Attrs.Count;
        Assert.Empty(Read("""{"tbList":[0,-1,299,4294967295,4294967296,201.5,"201",null,{},true]}""", weekly).Custom);
        Assert.Empty(Read("""{"tbList":201}""", weekly).Custom);
        Assert.Empty(Read("""{"tbList":[]}""", weekly).Custom);
        Assert.Empty(Read("{", weekly).Custom);
        Assert.Equal(count, player.Data.Attrs.Count);
        Assert.Equal(0, writes);
    }
}
