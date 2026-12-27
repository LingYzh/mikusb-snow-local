using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.BossPvp;
using MikuSB.GameServer.Game.Lineup;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using Xunit;

namespace MikuSB.GameServer.Tests.Activity;

[Collection("Offline progress")]
public sealed class SeasonRewardTests(OfflineProgressData data)
{
    private readonly PlayerInstance player = data.NewPlayer();
    private readonly NtfSyncPlayer sync = new();
    private uint Value(uint sid, uint group = 25) =>
        player.Data.Attrs.SingleOrDefault(a => a.Gid == group && a.Sid == sid)?.Val ?? 0;

    [Fact]
    public async Task Boss_rewards_need_the_matching_challenge_and_reject_completed_tasks_from_other_modes()
    {
        player.LineupManager = new LineupManager(player);
        const string request = """{"tbTaskID":[9601,9601,9602,20108]}""";
        async Task<JsonArray> Claim() => (await BossPvpService.HandleGetReward(player, request)).Response["tbAward"]!.AsArray();
        uint Start() => JsonSerializer.SerializeToNode(BossPvpService.HandleEnterLevel(player,
            """{"nID":247,"nDifficulty":1,"nLevelID":518}"""))!["nSeed"]!.GetValue<uint>();
        OfflineActivityQuests.Complete(player, sync, 20108);
        Assert.Empty(await Claim());
        var battle = JsonNode.Parse("""{"nID":247,"nDiff":1,"nTime":20}""")!.AsObject();
        battle["nSeed"] = Start();
        BossPvpService.FinishAttempt(player, battle, false);
        BossPvpService.FinishAttempt(player, battle, true);
        Assert.Empty(await Claim());
        battle["nSeed"] = Start();
        battle["nDiff"] = 2u;
        BossPvpService.FinishAttempt(player, battle, true);
        Assert.Empty(await Claim());
        battle["nDiff"] = 1u;
        BossPvpService.FinishAttempt(player, battle, true);
        BossPvpService.FinishAttempt(player, battle, true);
        Assert.Single(await Claim());
        Assert.Empty(await Claim());
        Assert.Equal(6u, Value(5, 1));
        Assert.Equal(3u, Value(9601, 7));
        Assert.Equal(0u, Value(9602, 7));
        Assert.Equal(2u, Value(20108, 7));
    }

    [Fact]
    public async Task Pass_tasks_keep_separate_periods_respect_weekly_cap_and_do_not_unlock_premium()
    {
        // Day 4 is Monday in the sign-day calendar.
        JsonArray Claim(string json) => OfflineBattlePass.ClaimTasks(player, sync, JsonNode.Parse(json)!.AsArray());
        Assert.True(OfflineBattlePass.Refresh(player, sync, 4));
        Assert.False(OfflineBattlePass.Refresh(player, sync, 4));
        Assert.True(OfflineBattlePass.Refresh(player, sync, 5));
        Assert.Single(Claim("[[2,5001],[1,5001],[1,5001],[3,20108]]"));
        Assert.Equal(200u, Value(3));
        Assert.Empty(Claim("[[1,5001]]"));
        OfflineBattlePass.Refresh(player, sync, 6);
        Assert.Equal(0u, Value(4));
        Assert.Equal(200u, Value(5));
        Assert.Equal(2, Claim("[[1,5001],[2,6001]]").Count);
        Assert.Equal(1000u, Value(3));
        Assert.Equal(1000u, Value(5));
        Assert.Single(await OfflineBattlePass.ClaimLevels(player, sync));
        Assert.Equal(1u, Value(100));
        Assert.Equal(0u, Value(200));
        Assert.Equal(0u, Value(2));
        Assert.Empty(await OfflineBattlePass.ClaimLevels(player, sync));
        OfflineBattlePass.Refresh(player, sync, 7);
        Assert.Empty(Claim("[[1,5001]]"));
        OfflineActivityQuests.RecordEvent(player, sync, 118, 0, 1);
        Assert.Single(Claim("[[3,7001]]"));
        Assert.Single(await OfflineBattlePass.ClaimLevels(player, sync));
        Assert.Equal(13u, Value(5, 1));
        OfflineBattlePass.Refresh(player, sync, 11);
        Assert.Equal(0u, Value(5));
        Assert.Equal(2000u, Value(3));
        Assert.Equal(2u, Value(6001, 7));
        Assert.Equal(3u, Value(7001, 7));
    }
}
