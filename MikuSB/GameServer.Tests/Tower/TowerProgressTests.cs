using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server.CallGS.Handlers.Tower;
using MikuSB.Proto;
using Newtonsoft.Json.Linq;
using Xunit;

namespace MikuSB.GameServer.Tests.Tower;

public sealed class TowerProgressTests : IDisposable
{
    private readonly PlayerInstance player = new(new PlayerGameData());
    private readonly ClimbTowerTimeExcel cycle = new()
    {
        ID = 84, StartTime = "[202612160400]", EndTime = "[202701010400]",
        Level1 = [[301], [302]], Level2Raw = new JObject { ["3011"] = 3012 }
    };

    public TowerProgressTests()
    {
        cycle.Loaded();
        new ClimbTowerLevelOrderExcel { ID = 301, LevelID = 301 }.Loaded();
        new ClimbTowerLevelOrderExcel { ID = 3011, LevelID = 401, Reset = 1 }.Loaded();
        new ClimbTowerLevelOrderExcel { ID = 3012, LevelID = 402, Reset = 1 }.Loaded();
        new ClimbTowerDiffExcel { ID = 1 }.Loaded();
        new ClimbTowerDiffExcel { ID = 2 }.Loaded();
        player.Data.Attrs.AddRange([
            new() { Gid = 3, Sid = 2, Val = (3u << 24) | 301 },
            new() { Gid = 3, Sid = 3, Val = (2u << 24) | 3011 },
            new() { Gid = 3, Sid = 10301, Val = 63 },
            new() { Gid = 3, Sid = 101, Val = 0x111 },
            new() { Gid = 22, Sid = 301, Val = 4 }
        ]);
        foreach (var sid in new uint[] { 10, 11, 12, 20, 21, 30, 31, 40, 41, 42, 50, 51, 60, 61 })
            player.Data.Attrs.Add(new PlayerAttr { Gid = 3, Sid = sid, Val = sid });
    }

    public void Dispose()
    {
        GameData.ClimbTowerTimeData.Remove(84);
        GameData.ClimbTowerLevelOrderData.Remove(301);
        GameData.ClimbTowerLevelOrderData.Remove(3011);
        GameData.ClimbTowerLevelOrderData.Remove(3012);
        GameData.ClimbTowerDiffData.Remove(1);
        GameData.ClimbTowerDiffData.Remove(2);
        GameData.ClimbTowerAwardData.Remove(1);
        GameData.ClimbTowerAwardData.Remove(3);
    }

    [Theory]
    [InlineData(301, 301, 2)]
    [InlineData(3011, 401, 3)]
    public void Defeat_only_clears_matching_checkpoint_and_team(int tower, int level, int checkpoint)
    {
        var before = player.Data.Attrs.ToDictionary(a => (a.Gid, a.Sid), a => a.Val);
        var json = $$"""{"nTowerID":{{tower}},"nID":{{level}},"nSeed":42,"bClear":true,"tbLog":[1,"test"]}""";
        TowerProgress.Begin(player, level, 42);
        var (response, sync) = TowerLevel_LevelFail.HandleFailure(player, json);
        Assert.Null(response["sErr"]);
        Assert.Equal(TowerProgress.AttemptStatus.Finished, TowerProgress.CheckAttempt(player, tower, level, 42));
        Assert.Equal(16, sync.Custom.Count);
        foreach (var attr in player.Data.Attrs.Where(a => before.ContainsKey((a.Gid, a.Sid))))
        {
            var clear = attr.Gid == 3 && (attr.Sid == checkpoint ||
                (checkpoint == 2 ? attr.Sid is >= 10 and <= 31 : attr.Sid is >= 40 and <= 61));
            Assert.Equal(clear ? 0u : before[(attr.Gid, attr.Sid)], attr.Val);
            if (!clear) continue;
            Assert.Equal(0u, sync.Custom[player.ToShiftedAttrKey(attr.Gid, attr.Sid)]);
            Assert.Equal(0u, sync.Custom[player.ToPackedAttrKey(attr.Gid, attr.Sid)]);
        }
        Assert.Empty(TowerLevel_LevelFail.HandleFailure(player, json).Sync.Custom);
    }

    [Fact]
    public void Manual_exit_preserves_a_resumable_checkpoint()
    {
        TowerProgress.Begin(player, 301, 42);
        var (reply, sync) = TowerLevel_LevelFail.HandleFailure(player, """{"nTowerID":301,"nID":301,"nSeed":42}""");
        Assert.Null(reply["sErr"]);
        Assert.Empty(sync.Custom);
        Assert.All(player.Data.Attrs, attr => Assert.NotEqual(0u, attr.Val));
    }

    [Theory]
    [InlineData("""{"nTowerID":301,"nID":301,"nSeed":13,"bClear":true}""")]
    [InlineData("""{"nTowerID":301,"nID":401,"nSeed":42,"bClear":true}""")]
    [InlineData("""{"nTowerID":301,"nID":301,"nSeed":42,"bClear":"true"}""")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("[")]
    public void Invalid_or_stale_failure_does_not_discard_the_new_run(string json)
    {
        TowerProgress.Begin(player, 301, 42);
        var (reply, sync) = TowerLevel_LevelFail.HandleFailure(player, json);
        Assert.Equal("error.BadParam", reply["sErr"]!.GetValue<string>());
        Assert.Empty(sync.Custom);
        Assert.All(player.Data.Attrs, attr => Assert.NotEqual(0u, attr.Val));
        Assert.Equal(TowerProgress.AttemptStatus.Running, TowerProgress.CheckAttempt(player, 301, 301, 42));
    }

    [Fact]
    public void Clearing_another_level_in_the_same_section_is_a_no_op()
    {
        Assert.False(TowerProgress.ClearCheckpoint(player, new NtfSyncPlayer(), 1, 302));
        Assert.All(player.Data.Attrs, attr => Assert.NotEqual(0u, attr.Val));
    }

    [Fact]
    public void A_finished_run_cannot_change_the_checkpoint_after_reconnecting()
    {
        TowerProgress.Begin(player, 301, 42);
        TowerLevel_LevelFail.HandleFailure(player, """{"nTowerID":301,"nID":301,"nSeed":42}""");
        var reconnected = new PlayerInstance(player.Data);
        const string duplicate = """{"nTowerID":301,"nID":301,"nSeed":42,"bClear":true}""";
        var (_, sync) = TowerLevel_LevelFail.HandleFailure(reconnected, duplicate);
        Assert.Empty(sync.Custom);
        Assert.Equal((3u << 24) | 301, player.Data.Attrs.Single(a => a.Gid == 3 && a.Sid == 2).Val);
        var (_, settlementSync) = TowerLevel_LevelSettlement.HandleSettlement(reconnected,
            System.Text.Json.Nodes.JsonNode.Parse(duplicate));
        Assert.Empty(settlementSync.Custom);
        Assert.Equal(4u, player.Data.Attrs.Single(a => a.Gid == 22 && a.Sid == 301).Val);
        Assert.False(TowerProgress.Playing(reconnected, 301));
    }

    [Fact]
    public void Difficulty_is_fixed_within_a_cycle_and_all_advanced_rooms_are_required_to_unlock_the_next()
    {
        var sync = new NtfSyncPlayer();
        Assert.False(TowerProgress.SelectDifficulty(player, sync, 2));
        Assert.True(TowerProgress.SelectDifficulty(player, sync, 1));
        player.Data.Attrs.Add(new PlayerAttr { Gid = 22, Sid = 401, Val = 1 });
        Assert.False(TowerProgress.UpdateHistory(player, sync, cycle));
        player.Data.Attrs.Add(new PlayerAttr { Gid = 22, Sid = 402, Val = 1 });
        Assert.True(TowerProgress.UpdateHistory(player, sync, cycle));
        Assert.Equal(1u, sync.Custom[player.ToShiftedAttrKey(3, 5)]);
        Assert.False(TowerProgress.SelectDifficulty(player, sync, 2));
        Assert.False(TowerProgress.UpdateHistory(player, sync, cycle));
    }

    [Fact]
    public void Cycle_rollover_only_resets_rotating_rooms_and_retains_highest_difficulty()
    {
        var sync = new NtfSyncPlayer();
        player.Data.Attrs.AddRange([
            new() { Gid = 3, Sid = 1, Val = 83 },
            new() { Gid = 3, Sid = 4, Val = 1 },
            new() { Gid = 3, Sid = 103, Val = 0x1111 },
            new() { Gid = 3, Sid = 13011, Val = 511 },
            new() { Gid = 22, Sid = 401, Val = 2 },
            new() { Gid = 22, Sid = 402, Val = 1 },
            new() { Gid = 22, Sid = 908, Val = 8 }
        ]);
        TowerProgress.Begin(player, 401, 17);
        Assert.True(TowerProgress.UpdateCycle(player, sync, cycle));
        uint Read(uint group, uint sid) => player.Data.Attrs.Single(a => a.Gid == group && a.Sid == sid).Val;
        Assert.Equal(84u, Read(3, 1));
        Assert.Equal(1u, Read(3, 5));
        Assert.Equal(0x111u, Read(3, 101));
        Assert.Equal(63u, Read(3, 10301));
        Assert.Equal(4u, Read(22, 301));
        Assert.Equal(8u, Read(22, 908));
        Assert.Equal(11u, Read(3, 11));
        foreach (var sid in new uint[] { 3, 4, 40, 41, 42, 50, 51, 60, 61, 103, 13011 })
        {
            Assert.Equal(0u, Read(3, sid));
            Assert.Equal(0u, sync.Custom[player.ToShiftedAttrKey(3, sid)]);
        }
        Assert.Equal(0u, Read(22, 401));
        Assert.Equal(0u, Read(22, 402));
        Assert.False(TowerProgress.Playing(player, 3011));
        Assert.False(TowerProgress.UpdateCycle(player, new NtfSyncPlayer(), cycle));
        Assert.True(TowerProgress.SelectDifficulty(player, sync, 2));
    }

    [Fact]
    public void Relative_advanced_layer_and_absolute_layer_share_one_claim_state()
    {
        new ClimbTowerAwardExcel
        {
            ID = 3, DiffRaw = 1, FirstAward = [[4, 3, 2, 1, 100]], StarCount1 = 3, StarAward1 = [[4, 3, 2, 1, 40]]
        }.Loaded();
        var sync = new NtfSyncPlayer();
        player.Data.Attrs.AddRange([
            new() { Gid = 3, Sid = 4, Val = 1 },
            new() { Gid = 22, Sid = 401, Val = 1 },
            new() { Gid = 3, Sid = 13011, Val = 0x1007 }
        ]);
        var relative = new ClimbTowerGetRewardParam { Type = 2, Layer = 1 };
        var absolute = new ClimbTowerGetRewardParam { Layer = 3 };
        var first = ClimbTowerLogic_GetReward.Claim(player, sync, cycle, relative, false)!;
        Assert.Equal(40u, Assert.Single(first)[4]);
        Assert.Equal(0x10u, sync.Custom[player.ToPackedAttrKey(3, 103)]);
        Assert.Empty(ClimbTowerLogic_GetReward.Claim(player, sync, cycle, absolute, false)!);
        player.Data.Attrs.Add(new PlayerAttr { Gid = 22, Sid = 402, Val = 1 });
        Assert.Equal(100u, Assert.Single(ClimbTowerLogic_GetReward.Claim(player, sync, cycle, absolute, false)!)[4]);
        Assert.Empty(ClimbTowerLogic_GetReward.Claim(player, sync, cycle, relative, false)!);
        Assert.Equal(0x11u, sync.Custom[player.ToPackedAttrKey(3, 103)]);
    }

    [Fact]
    public void Batch_groups_keep_first_clear_and_star_rewards_independent()
    {
        new ClimbTowerAwardExcel
        {
            ID = 1, FirstAward = [[4, 3, 2, 1, 10]], StarCount1 = 3, StarAward1 = [[4, 3, 2, 1, 20]],
            StarCount2 = 6, StarAward2 = [[4, 3, 2, 1, 30]], StarCount3 = 9, StarAward3 = [[4, 3, 2, 1, 40]]
        }.Loaded();
        var sync = new NtfSyncPlayer();
        player.Data.Attrs.Single(a => a.Gid == 3 && a.Sid == 101).Val = 0;
        var request = new ClimbTowerGetRewardParam { Type = 1, Group = 2 };
        var starAwards = ClimbTowerLogic_GetReward.Claim(player, sync, cycle, request, true)!;
        Assert.Equal(new uint[] { 20, 30 }, starAwards.Select(item => item[4]));
        Assert.Empty(ClimbTowerLogic_GetReward.Claim(player, sync, cycle, request, true)!);
        request.Group = 1;
        Assert.Equal(10u, Assert.Single(ClimbTowerLogic_GetReward.Claim(player, sync, cycle, request, true)!)[4]);
        Assert.Equal(0x111u, sync.Custom[player.ToPackedAttrKey(3, 101)]);
        request.Group = 0;
        Assert.Null(ClimbTowerLogic_GetReward.Claim(player, sync, cycle, request, true));
        request.Layer = int.MaxValue;
        Assert.Null(ClimbTowerLogic_GetReward.Claim(player, sync, cycle, request, false));
    }

    [Fact]
    public void Cycle_selection_and_star_merge_keep_existing_offline_semantics()
    {
        var next = new ClimbTowerTimeExcel { ID = 85, StartTime = "[202701010400]", EndTime = "[202701160400]" };
        ClimbTowerTimeExcel[] rows = [next, new(), cycle];
        Assert.Same(cycle, TowerProgress.ResolveCycle(rows, new DateTime(2026, 10, 1)));
        Assert.Same(cycle, TowerProgress.ResolveCycle(rows, new DateTime(2027, 1, 1, 3, 59, 59)));
        Assert.Same(next, TowerProgress.ResolveCycle(rows, new DateTime(2027, 1, 1, 4, 0, 0)));
        Assert.Same(next, TowerProgress.ResolveCycle(rows, new DateTime(2028, 1, 1)));
        Assert.Null(TowerProgress.ResolveCycle([], DateTime.Now));
        Assert.Equal(2, TowerProgress.Section(cycle, 3012));
        Assert.Equal(0x11ffu, TowerProgress.MergeStars(0x103f, 3, 7));
        Assert.Equal(0x11ffu, TowerProgress.MergeStars(0x11ff, 1, 1));
    }
}
