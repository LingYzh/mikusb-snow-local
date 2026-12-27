using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server.CallGS.Handlers.Activity;
using MikuSB.GameServer.Server.CallGS.Handlers.Chapter;
using MikuSB.GameServer.Server.CallGS.Handlers.Misc;
using Xunit;

namespace MikuSB.GameServer.Tests.Activity;

[Collection("Offline progress")]
public sealed class TrialAndGuideTests(OfflineProgressData data)
{
    private readonly PlayerInstance player = data.NewPlayer();

    private JsonObject Enter()
    {
        var request = JsonNode.Parse("""{"nActId":12,"nGirlIdx":1,"nLevelID":5004}""")!.AsObject();
        var trial = GachaTryRequest.Read(request)!.Value;
        request["nSeed"] = StageAttempt.BeginTrial(player, trial.Girl.LevelId, trial.Slot);
        return request;
    }

    [Fact]
    public async Task Only_matching_trial_slot_and_seed_can_pay_and_each_slot_pays_once()
    {
        var stale = Enter();
        var current = Enter();
        Assert.Empty((await GachaTry_LevelSettlement.Settle(player, stale)).Payload.AsArray());
        current["nGirlIdx"] = 2u;
        Assert.Empty((await GachaTry_LevelSettlement.Settle(player, current)).Payload.AsArray());
        current["nGirlIdx"] = 1u;
        var (award, sync) = await GachaTry_LevelSettlement.Settle(player, current);
        Assert.NotNull(sync);
        Assert.Single(award.AsArray());
        Assert.Empty((await GachaTry_LevelSettlement.Settle(player, current)).Payload.AsArray());
        Assert.Empty((await GachaTry_LevelSettlement.Settle(player, Enter())).Payload.AsArray());
        Assert.Equal(2u, player.Data.Attrs.Single(a => a.Gid == 50 && a.Sid == 123).Val);
        Assert.Equal(15u, player.Data.Attrs.Single(a => a.Gid == 1 && a.Sid == 5).Val);
    }

    [Fact]
    public async Task Failed_and_superseded_trials_cannot_be_replayed()
    {
        var failed = Enter();
        var abort = failed.DeepClone().AsObject();
        abort.Remove("nSeed");
        GachaTry_LevelFail.Fail(player, abort);
        Assert.Empty((await GachaTry_LevelSettlement.Settle(player, failed)).Payload.AsArray());
        var lost = Enter();
        lost["bWin"] = false;
        Assert.Empty((await GachaTry_LevelSettlement.Settle(player, lost)).Payload.AsArray());
        lost.Remove("bWin");
        Assert.Empty((await GachaTry_LevelSettlement.Settle(player, lost)).Payload.AsArray());
        var old = Enter();
        StageAttempt.Begin(player, "Chapter_EnterLevel", 10101);
        Assert.Empty((await GachaTry_LevelSettlement.Settle(player, old)).Payload.AsArray());
    }

    [Theory]
    [InlineData("12|8|跳过\"剧情\n|1")]
    [InlineData("")]
    public void Guide_queues_can_match_the_exact_sent_string(string logstr)
    {
        var echo = GuideLogic_WriteGuideLog.Acknowledge(JsonSerializer.Serialize(new { logstr }));
        Assert.Equal(logstr, JsonNode.Parse(echo)!["logstr"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("{")]
    [InlineData("""{"logstr":32}""")]
    [InlineData("""{"logstr":"first","logstr":"second"}""")]
    [InlineData("""{"logstr":"\uD800"}""")]
    public void Invalid_guide_log_still_advances_the_queue(string param) =>
        Assert.True(JsonNode.Parse(GuideLogic_WriteGuideLog.Acknowledge(param))!["error"]!.GetValue<bool>());
}
