using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Lineup;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.Chapter;
using Xunit;

namespace MikuSB.GameServer.Tests.Activity;

[Collection("Offline progress")]
public sealed class StageAttemptTests(OfflineProgressData data)
{
    private readonly PlayerInstance player = data.NewPlayer();

    private uint Value(uint group, uint sid) =>
        player.Data.Attrs.SingleOrDefault(a => a.Gid == group && a.Sid == sid)?.Val ?? 0;

    private static JsonObject Result(uint level, uint seed) => new() { ["nID"] = level, ["nSeed"] = seed };

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("""{"nID":211,"nMultiple":1}""")]
    [InlineData("""{"nLevelID":211,"nMultiple":0,"nMultiple":1}""")]
    [InlineData("""{"nLevelID":211,"nMultiple":-1}""")]
    [InlineData("""{"nLevelID":211,"nMultiple":0}""")]
    [InlineData("""{"nLevelID":211,"nMultiple":10}""")]
    [InlineData("""{"nLevelID":211,"nMultiple":4294967296}""")]
    [InlineData("""{"nLevelID":211,"nMultiple":1.5}""")]
    [InlineData("""{"nLevelID":211,"nTeamID":-1}""")]
    public void Daily_sweeps_reject_invalid_requests_before_granting(string request) =>
        Assert.Null(StageSweep.Parse(request, daily: true));

    [Fact]
    public void Sweeps_use_their_own_level_key_and_accept_the_configured_limit()
    {
        const string both = """{"nID":40525,"nLevelID":211,"nMultiple":9,"nTeamID":2}""";
        Assert.Equal(new StageSweep(211, 9, 2), StageSweep.Parse(both, daily: true));
        Assert.Equal(new StageSweep(40525, 9, 1), StageSweep.Parse(both, daily: false));
        Assert.Equal(new StageSweep(211, 1, 1), StageSweep.Parse("""{"nLevelID":211}""", daily: true));
        Assert.Null(StageSweep.Parse("""{"nID":40525}""", daily: false));
    }

    [Fact]
    public async Task Favor_follows_the_entry_roster_and_sweeps_use_the_selected_current_team()
    {
        player.LineupManager = new LineupManager(player);
        var cards = player.CharacterManager.CharacterData.Characters;
        cards.Add(new() { Guid = 10, TemplateId = GameResourceTemplateId.FromGdpl(1, 1, 1, 1) });
        cards.Add(new() { Guid = 11, TemplateId = GameResourceTemplateId.FromGdpl(1, 1, 2, 1) });
        cards.Add(new() { Guid = 12, TemplateId = GameResourceTemplateId.FromGdpl(1, 2, 1, 1) });
        await player.LineupManager.UpdateLineup(2, 10, 11, 12, false);
        var result = Result(212, StageAttempt.Begin(player, "Daily_EnterLevel", 212, 2));
        await player.LineupManager.UpdateLineup(2, 12, 12, 9999, false);
        const string api = "Daily_LevelSettlement";
        await StageAttempt.Settle(player, api, result);
        Assert.Equal(40u, Value(101, 56));
        Assert.Equal(20u, Value(101, 106));
        Assert.Equal(1u | (6u << 11), Value(101, 3100));
        await StageAttempt.Settle(player, api, result);
        var failed = Result(212, StageAttempt.Begin(player, "Daily_EnterLevel", 212, 2));
        StageAttempt.Fail(player, failed);
        await StageAttempt.Settle(player, api, failed);
        Assert.Equal(1u | (20u << 11), Value(101, 100));
        var request = new JsonObject { ["nLevelID"] = 212, ["nTeamID"] = 2 };
        await StageSettlement.GrantMoppingUpAsync(player, request, 3);
        Assert.Equal(180u, Value(101, 106));
        Assert.Equal(1u | (200u << 11), Value(101, 100));
        Assert.Equal(1u | (24u << 11), Value(101, 3100));
        request["nLevelID"] = 211;
        await StageSettlement.GrantMoppingUpAsync(player, request, 1);
        Assert.Equal(0u, Value(101, 106));
        Assert.Equal(1u | (200u << 11), Value(101, 100));
    }

    [Fact]
    public async Task Daily_category_is_distinct_from_level_and_reconnect_cannot_grant_twice()
    {
        const string api = "Daily_LevelSettlement";
        var level = StageSettlement.ReadLevelId(JsonNode.Parse("""{"nID":1,"nLevelID":211}"""));
        Assert.Equal(211u, level);
        var seed = StageAttempt.Begin(player, "Daily_EnterLevel", level);
        Assert.NotEqual(0u, seed);
        var result = Result(level, seed);
        var (awards, _) = await StageAttempt.Settle(player, api, result);
        Assert.Equal(2, Assert.Single(awards.AsArray())!.AsArray().Count);
        Assert.Equal(20u, Value(1, 7));
        Assert.Equal(5u, Value(1, 5));
        Assert.Equal(2u, Value(2, 102));
        Assert.Equal(2u, Value(7, 12010));
        var (duplicate, delta) = await StageAttempt.Settle(player, api, result);
        Assert.Empty(duplicate.AsArray());
        Assert.Empty(delta.Custom);
        Assert.Equal(20u, Value(1, 7));
        var next = StageAttempt.Begin(player, "Daily_EnterLevel", level);
        await StageAttempt.Settle(player, api, Result(level, next));
        Assert.Equal(40u, Value(1, 7));
        Assert.Equal(5u, Value(1, 5));
        Assert.Equal(4u, Value(2, 102));
    }

    [Fact]
    public async Task Stale_results_and_an_unrelated_failure_leave_the_current_attempt_active()
    {
        Assert.Equal(0u, StageAttempt.Begin(player, "Daily_EnterLevel", 10101));
        var old = StageAttempt.Begin(player, "Chapter_EnterLevel", 10101);
        var seed = StageAttempt.Begin(player, "Chapter_EnterLevel", 10101);
        Assert.NotEqual(old, seed);
        StageAttempt.Fail(player, Result(10101, old));
        StageAttempt.Fail(player, JsonNode.Parse("""{"nID":211}"""));
        foreach (var request in new JsonNode?[] { Result(10101, old), Result(211, seed), Result(10101, 0),
                     JsonNode.Parse("""{"nID":10101}"""), null })
            Assert.Empty((await StageAttempt.Settle(player, "Chapter_LevelSettlement", request)).Payload.AsArray());
        await StageAttempt.Settle(player, "Daily_LevelSettlement", Result(10101, seed));
        Assert.False(OfflineActivityQuests.HasStageClear(player, 10101));
        await StageAttempt.Settle(player, "Chapter_LevelSettlement", Result(10101, seed));
        Assert.True(OfflineActivityQuests.HasStageClear(player, 10101));
        Assert.Equal(2u, Value(2, 102));
    }

    [Fact]
    public async Task Failed_or_replayed_role_battle_never_charges_twice()
    {
        const string api = "Role_LevelSettlement";
        RewardGrant.GetOrCreateAttr(player, 1, 15).Val = 6;
        JsonObject Enter() => Result(40525, StageAttempt.Begin(player, "Role_EnterLevel", 40525));
        var lost = Enter();
        StageAttempt.Fail(player, JsonNode.Parse("""{"nID":40525}"""));
        await StageAttempt.Settle(player, api, lost);
        var failed = Enter();
        failed["bWin"] = false;
        await StageAttempt.Settle(player, api, failed);
        failed.Remove("bWin");
        await StageAttempt.Settle(player, api, failed);
        Assert.Equal(6u, Value(1, 15));
        Assert.Equal(0u, Value(7, 12004));
        var won = Enter();
        await StageAttempt.Settle(player, api, won);
        await StageAttempt.Settle(player, api, won);
        Assert.Equal(4u, Value(1, 15));
        Assert.Equal(1u, Value(9, 50525));
        Assert.Equal(2u, Value(7, 12004));
    }

    [Fact]
    public async Task Only_guide_stages_can_finish_without_an_entry_and_keep_the_wait_callback()
    {
        const string api = "Chapter_NewPrologueSettlement";
        var skipped = JsonNode.Parse("""{"nID":10121,"bWaitServer":true}""");
        await StageAttempt.Settle(player, api, skipped);
        Assert.True(OfflineActivityQuests.HasStageClear(player, 10121));
        var duplicate = (await StageAttempt.Settle(player, api, skipped)).Payload;
        Assert.True(duplicate["bWaitServer"]!.GetValue<bool>());
        Assert.Empty(duplicate["tbShowAward"]!.AsArray());
        await StageAttempt.Settle(player, api, Result(10101, 0));
        Assert.False(OfflineActivityQuests.HasStageClear(player, 10101));
        Assert.Equal(2u, Value(2, 102));
    }
}
