using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Rogue;
using Xunit;

namespace MikuSB.GameServer.Tests.Rogue;

public sealed partial class RogueContracts
{
    private sealed class ClaimProbe(Game.Player.PlayerInstance player) : RoguePlayer(player, 124, 56)
    {
        internal Task<JsonObject> Collect(JsonObject activity) => Claim(new JsonArray(20114, 20114), activity);
        internal void Play(JsonObject activity) => Progress(activity, (type, _) => type == 270 ? 1u : 0);
    }

    [Fact]
    public async Task Shared_quest_progress_clamps_and_claims_once()
    {
        var run = new ClaimProbe(player);
        var activity = new JsonObject { ["ManualTask"] = new JsonArray(20114) };
        run.Play(activity);
        Assert.Empty((await run.Collect(activity))["tbAwardList"].List());
        run.Play(activity);
        Assert.Single((await run.Collect(activity))["tbAwardList"].List());
        run.Play(activity);
        Assert.Empty((await run.Collect(activity))["tbAwardList"].List());
        Assert.Equal(5u, Get(7, 20114));
    }

    [Fact]
    public async Task Collection_decodes_compressed_buff_numbers_without_rewriting_the_save()
    {
        await Call("Rogue3D_EnterLevel", """{"nDiffId":1}""");
        var data = """{"a":3,"q":2,"o":[["1b",1],[1001,0],[98765,1]],"l":[[1,2],[99999,1]]}""";
        var request = "{\"tbData\":" + data + "}";
        await Call("Rogue3D_SaveFightData", request);
        Assert.Equal(1u, Get(137, 1101));
        Assert.Equal(1u, Get(137, 1001));
        Assert.Equal(1u, Get(137, 1));
        Assert.Equal(0u, Get(137, 98765));
        await Call("Rogue3D_SaveFightData", request);
        Assert.Equal(3, player.Data.Attrs.Count(a => a.Gid == 137));
        Assert.Equal(data, Read(56, 1).ToJsonString());
    }

    [Fact]
    public async Task Journey_line_visit_convert_and_exchange()
    {
        Set(124, 1001, 2);
        Assert.Equal(300u, (await Call("Rogue3D_RecoverJourneySan")).U("nSan"));
        Assert.Equal(300u, Get(124, 2301));
        Set(124, 2005, 2u << 24);
        Set(1, 63, 3);
        var convert = """{"nNodeID":38,"tbFromCashID":[31,31,31],"nTargetCashID":32,"nNum":1}""";
        await Call("Rouge3D_ConvertJourneyKey", convert);
        await Call("Rouge3D_ConvertJourneyKey", convert, true);
        Assert.Equal(1u, Get(1, 65));
        Assert.Equal(0u, Get(1, 63));

        Set(124, 1001, 3);
        Set(1, 63, 1);
        var line = """{"nLineID":1,"nPeriodID":2}""";
        var visit = """{"nNodeID":1,"nPeriodID":2}""";
        await Call("Rogue3D_VisitJourneyNode", visit, true);
        await Call("Rogue3D_UnlockJourneyLine", line);
        await Call("Rogue3D_UnlockJourneyLine", line, true);
        Assert.Equal(0u, Get(1, 63));
        var result = await Call("Rogue3D_VisitJourneyNode", visit);
        Assert.Equal(5000u, result["Award"].At(0).At(4).Num());
        await Call("Rogue3D_VisitJourneyNode", visit, true);
        Assert.Equal(5000u, Get(1, 7));
        Set(124, 2003, 2u << 16);
        Set(1, 81, 1);
        var exchange = """{"nNodeID":20,"nTargetCashID":32,"nNum":1}""";
        await Call("Rouge3D_ExchangeJourneyKey", exchange);
        await Call("Rouge3D_ExchangeJourneyKey", exchange, true);
        Assert.Equal(2u, Get(1, 65));
    }

    [Fact]
    public async Task Lottery_checks_ticket_balance_and_locked_pool()
    {
        Set(124, 1001, 1);
        Set(1, 57, 1);
        await Call("Rogue3D_GetSeasonLotteryAward", """{"nIndex":2,"nTimes":1}""", true);
        Assert.Equal(1u, Get(1, 57));
        var draw = """{"nIndex":1,"nTimes":1}""";
        Assert.Single((await Call("Rogue3D_GetSeasonLotteryAward", draw))["tbAwardList"].List());
        await Call("Rogue3D_GetSeasonLotteryAward", draw, true);
        Assert.Equal(0u, Get(1, 57));
        Assert.Equal(1, Enumerable.Range(1101, 10).Sum(sid => (int)Get(124, (uint)sid)));
    }

    [Fact]
    public async Task Season_can_abandon_before_enter_and_rotate_groups()
    {
        var talent = """{"nTalentId":101}""";
        var diff = """{"nDiffId":100}""";
        await Call("Rogue3D_SelectSeasonTalent", talent);
        Assert.Equal(811u, Get(124, 1006));
        var reset = await Call("Rogue3D_SeasonLevelReset", diff);
        Assert.Empty(reset["tbLevelAward"].List());
        await Call("Rogue3D_SeasonLevelReset", diff, true);
        await Call("Rogue3D_SelectSeasonTalent", talent);
        await Call("Rogue3D_EnterSeasonLevel", diff);
        Assert.Equal(812u, Get(124, 1006));
    }

    [Fact]
    public async Task Daily_counters_preserve_existing_save_then_reset_on_rollover()
    {
        Set(124, 9, 3);
        Set(124, 1011, 18);
        await Call("Rogue3D_CheckOpenAct");
        Assert.Equal(3u, Get(124, 9));
        Assert.Equal(18u, Get(124, 1011));
        player.SetStrAttr(Game.Player.OfflineState.ServerGroup, 105, """{"Day":1}""");
        await Call("Rogue3D_CheckOpenAct");
        Assert.Equal(0u, Get(124, 9));
        Assert.Equal(0u, Get(124, 1011));
    }

    [Fact]
    public async Task Classic_revive_dead_only()
    {
        await Call("RogueLogic_EnterRogue");
        await Call("RogueLogic_ClientMoveNext", """{"nID":10011}""");
        player.SetStrAttr(25, 3, """{"103002_T":{"RoleID":103002,"nGot":0,"nIsDead":1,"nCurHP":0}}""");
        var args = """{"nID":10011,"nType":3,"sRoleKey":"103002_T"}""";
        await Call("RogueLogic_ReviveRole", args);
        Assert.Equal(100u, Read(25, 3)["103002_T"].U("nCurHP"));
        await Call("RogueLogic_ReviveRole", args, true);
        Assert.Equal(160u, Get(1, 19));
    }

    [Fact]
    public async Task Claim_rejects_unrelated_quests()
    {
        Set(124, 1001, 1);
        foreach (var api in new[] { "Rogue3D_GetQuestAward", "Rogue3D_GetSeasonQuestAward",
            "BagRogue_GetQuestAward", "RogueLogic_QuickGetReward" })
            await Call(api, """{"tbIdList":[1,1]}""", true);
    }

    [Fact]
    public async Task Existing_checkpoint_before_private_seed_and_empty_lua_reset()
    {
        Set(124, 5, 1);
        Set(124, 6, 100);
        Set(124, 8, 1);
        player.SetStrAttr(56, 1, """{"q":3,"r":1}""");
        await Call("Rogue3D_LevelReset", """{"nDiffId":1}""");
        Assert.Equal(7u, Get(124, 2));
        await Call("Rogue3D_EnterLevel", """{"nDiffId":1}""");
        await Call("Rogue3D_SaveFightData", """{"tbData":{"q":3,"r":1}}""");
        await Call("Rogue3D_SaveFightData", """{"tbData":{"q":true}}""", true);
        await Call("Rogue3D_SaveFightData", """{"tbData":[]}""");
        Assert.Equal("{}", Read(56, 1).ToJsonString());
    }

    [Fact]
    public async Task Routes_accept_malformed_shapes_without_throwing()
    {
        Assert.Equal(74, Routes.Count);
        foreach (var (api, handler) in Routes)
        {
            Assert.Equal(api is "RogueLogic_ShowOpenStory" or "BagRogue_ExFightLog" ? "" : api, handler.ResponseApi(api));
            foreach (var json in new[] { "null", "false", "[]", """{"nID":-1,"tbData":[{}],"nSeed":4294967296}""" })
                Assert.NotNull((await handler.Execute(player, api, JsonNode.Parse(json))).Payload);
        }
    }
}
