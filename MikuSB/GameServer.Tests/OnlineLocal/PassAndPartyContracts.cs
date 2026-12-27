using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.OnlineLocal;
using System.Text.Json.Nodes;
using Xunit;

namespace MikuSB.GameServer.Tests.OnlineLocal;

public sealed partial class OnlineContracts
{
    private async Task Awards(string api, object data, int expected)
    {
        var result = await Send(api, data);
        Assert.Null(result["sError"]);
        Assert.Equal(expected, result["tbAwardList"]!.AsArray().Count);
    }

    [Fact]
    public async Task SeparatePassesCreditOnlyTheirOwnXpAndClaimOnceAcrossReconnect()
    {
        AddTemplate(4, 3, 1, 1);
        AddTemplate(4, 1, 40, 1);
        Assert.Equal(3u, (await Send("OnlineBattlePass_ClientRefresh")).Number("nId"));
        Assert.Equal(6, (await Send("OnlineCombineBattlePass_ClientRefresh")).AsArray().Count);
        Assert.Equal(2u, (await Send("OnlineAssaultOpsBattlePass_ClientRefresh")).Number("nMaxId"));
        await Rejected("OnlineAssaultOpsBattlePass_ChangeBP", new { nId = 3 });
        await Send("OnlineAssaultOpsBattlePass_ChangeBP", new { nId = 2 });
        Assert.Equal(2u, Get(184, 1));
        Set(7, 15002, 10);
        Set(7, 21202, 6);
        Set(7, 21102, 6);
        var tasks = new[] { 15002, 21202, 21102, 21102 };
        await Awards("OnlineBattlePass_QuestAward", new { nId = 3, tbIdList = tasks }, 1);
        Assert.Equal(1000u, Get(125, 2));
        Assert.Equal(0u, Get(138, 102));
        await Awards("OnlineCombineBattlePass_QuestAward", new { nId = 25, tbIdList = tasks }, 1);
        Assert.Equal(1000u, Get(138, 102));
        Assert.Equal(0u, Get(184, 13));
        await Awards("OnlineAssaultOps_QuestAward", new { nOnlineId = 107, tbIdList = tasks }, 1);
        Assert.Equal(1000u, Get(184, 13));
        Assert.Equal(0u, Get(184, 11));
        Assert.Equal(7u, Get(7, 21102));
        var levels = new[] { 1, 1, 2, 31, 999 };
        await Awards("OnlineBattlePass_LevelAward", new { nId = 3, tbIdList = levels }, 1);
        await Awards("OnlineCombineBattlePass_LevelAward", new { nId = 25, tbIdList = levels }, 1);
        await Awards("OnlineAssaultOpsBattlePass_LevelAward", new { nId = 2, tbIdList = levels }, 1);
        Assert.Equal(2u, Get(125, 10));
        Assert.Equal(2u, Get(138, 110));
        Assert.Equal(3u, Get(184, 14));
        OnlineLogin.Initialize(player);
        await Awards("OnlineBattlePass_LevelAward", new { nId = 3, tbIdList = levels }, 0);
        await Awards("OnlineCombineBattlePass_LevelAward", new { nId = 25, tbIdList = levels }, 0);
        await Awards("OnlineAssaultOpsBattlePass_LevelAward", new { nId = 2, tbIdList = levels }, 0);
        await Awards("OnlineAssaultOps_QuestAward", new { nOnlineId = 107, tbIdList = tasks }, 0);
        await Rejected("OnlineCombineBattlePass_QuestAward", new { nId = 19, tbIdList = tasks });
        OnlineLogin.RefreshDay(player, null, OfflineActivityState.SignDayNow() + 7);
        Assert.Equal(0u, Get(7, 21102));
        Assert.Equal(0u, Get(7, 21202));
        Assert.Equal(0u, Get(7, 15002));
        Assert.Equal(3u, Get(184, 14));
    }

    [Fact]
    public async Task PartySettingsValidateMapsTeamsAndOwnedTitle()
    {
        await Send("PartyLogic_SetFightCard", new { nId = 120201 });
        Assert.Equal(120201u, Get(23, 16));
        await Rejected("PartyLogic_SetFightCard", new { nId = 666666 });
        await Send("PartyLogic_SetSkillID", new { nId1 = 9, nId2 = 8 });
        await Rejected("PartyLogic_SetSkillID", new { nId1 = 8, nId2 = 9 });
        Assert.Equal(9u | 8u << 16, Get(23, 18));
        await Send("PartyLogic_SetMatchId", new { nId = 1 });
        Assert.Equal(1u, Get(23, 17));
        await Send("PartyLogic_SetMatchMode", new { nSingle = 1 });
        Assert.Equal(1u, Get(23, 19));
        var maps = new { nId = 105, tbMapId = new[] { 9605, 9606, 9605 }, nSingle = 0 };
        await Send("PartyLogic_SetRandomMapId", maps);
        Assert.Equal(0u, Get(23, 19));
        var saved = player.Data.StrAttrs.Single(a => a.Gid == 103 && a.Sid == 1).Val;
        Assert.Equal(2, JsonNode.Parse(saved)!["tbMapId"]!.AsArray().Count);
        await Rejected("PartyLogic_SetRandomMapId", maps with { tbMapId = new[] { 9602 }, nSingle = 1 });
        Assert.Equal(0u, Get(23, 19));
        Assert.Equal(saved, player.Data.StrAttrs.Single(a => a.Gid == 103 && a.Sid == 1).Val);
        await Send("PartyLogic_CheckFirstSign", new { nId = 105, nTeach = 1 });
        Assert.Equal(1u, Get(146, 0));
        await Send("PartyLogic_SetFirstSign", new { nId = 105 });
        Assert.Equal(0u, Get(146, 0));
        await Rejected("PartyLogic_SetTitle", new { nId = 1 });
        Set(147, 1, 1);
        await Send("PartyLogic_SetTitle", new { nId = 1 });
        await Send("PartyLogic_SetTitleShow", new { nType = 2 });
        OnlineLogin.Initialize(player);
        Assert.Equal(1u, Get(147, 0));
        Assert.Equal(2u, Get(148, 0));
        await Send("PartyLogic_SetTitle", new { nId = 0 });
        Assert.Equal(0u, Get(147, 0));
    }

    [Fact]
    public async Task OnlinePageSyncValidatesOptionsAndCreditsOnlyCompletedQuestsAndWeeks()
    {
        await Send("OnlineActivity_Request");
        Assert.NotNull(sync);
        Assert.True(Get(23, OnlineTables.Sid(113, 1)) > 0);
        await Send("Online_FirstPop", new { nId = 113 });
        Assert.Equal(1u << 23, Get(23, 23));
        await Send("OnlineActivity_SetOnlineTrial", new { nId = 113, nTrialId = 103195 });
        Assert.Equal(103195u, Get(23, OnlineTables.Sid(113, 2)));
        await Rejected("OnlineActivity_SetOnlineTrial", new { nId = 113, nTrialId = 103191 });
        await Send("OnlineActivity_SetProfession", new { nId = 85, nProf = 2 });
        Assert.Equal(2u, Get(23, OnlineTables.Sid(85, 4)));
        await Rejected("OnlineActivity_SetProfession", new { nId = 85, nProf = 5 });
        var before = player.Data.Vigor;
        await Send("Online_CostVigour", new { bOpen = true });
        Assert.Equal(1u, Get(23, 5));
        Assert.Equal(before, player.Data.Vigor);
        AddTemplate(4, 3, 1, 1);
        AddTemplate(4, 3, 2, 1);
        AddTemplate(5, 29, 15, 1);
        var claim = new { nId = 85, tbIdList = new[] { 14601, 14601, 9501 } };
        await Awards("OnlineActivity_QuestAward", claim, 0);
        Set(7, 14601, 8);
        await Awards("OnlineActivity_QuestAward", claim, 3);
        Assert.Equal(9u, Get(7, 14601));
        await Awards("OnlineActivity_QuestAward", claim, 0);
        Set(23, 1, 70);
        await Awards("Online_WeeklyAward", new[] { 1, 1, 2 }, 1);
        Assert.Equal(2u, Get(23, 2));
        await Awards("Online_WeeklyAward", new[] { 1 }, 0);
        OnlineLogin.RefreshDay(player, null, OfflineActivityState.SignDayNow() + 7);
        Assert.Equal(0u, Get(23, 1));
        Assert.Equal(0u, Get(23, 2));
    }
}
