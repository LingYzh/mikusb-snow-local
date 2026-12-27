using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database.Inventory;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Lineup;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.GameServer.Server.CallGS.Handlers.AlienDefense;
using MikuSB.GameServer.Server.CallGS.Handlers.DarkZone;
using MikuSB.GameServer.Server.CallGS.Handlers.Defend;
using MikuSB.GameServer.Server.CallGS.Handlers.DLC;
using MikuSB.GameServer.Server.CallGS.Handlers.Element;
using MikuSB.GameServer.Server.CallGS.Handlers.FarmWar;
using MikuSB.GameServer.Server.CallGS.Handlers.Repression;
using MikuSB.GameServer.Server.CallGS.Handlers.VirCapture;
using MikuSB.Proto;
using MikuSB.Util;
using Xunit;

namespace MikuSB.GameServer.Tests.Exploration;

public sealed partial class ExplorationTests
{
    [Fact]
    public void Day_refresh_in_another_resource_root_keeps_mission_and_table_indexes_separate()
    {
        var root = ConfigManager.Config.Path.ResourcePath;
        var other = new Expedition(data.NewPlayer());
        try
        {
            ConfigManager.Config.Path.ResourcePath = Path.Combine(root, "other-exploration-root");
            Table("dlc/dlc_mission", """[{"MissionID":29001,"Type":2,"CheckValue":1,"Param":[4001]}]""");
            Table("dlc/element/activities", """[{"ID":1,"TicketDaily":2}]""");
            ExplorationMissions.Refresh(other);
            ExplorationMissions.Record(other, 2, 1, 4001);
            Assert.Equal(2u, other.Get(14, 29001));
            Assert.Equal(0u, other.Get(14, 10002));
            Assert.Equal(2u, ExplorationTables.Find("dlc/element/activities", 1).U("TicketDaily"));
        }
        finally
        {
            ConfigManager.Config.Path.ResourcePath = root;
        }

        var current = new Expedition(player);
        ExplorationMissions.Refresh(current);
        ExplorationMissions.Record(current, 2, 1, 4001);
        Assert.Equal(2u, current.Get(14, 10002));
        Assert.Equal(0u, current.Get(14, 29001));
        Assert.Equal(4u, ExplorationTables.Find("dlc/element/activities", 1).U("TicketDaily"));
    }

    private async Task<JsonNode> SettleTwice(string api, string text)
    {
        var action = CallGSRouter.FindSettlement(api)!;
        var request = JsonNode.Parse(text)!.AsObject();
        var first = await action.Execute(player, api, request);
        Assert.NotNull(first.Sync);
        if (first.Payload is JsonObject obj) Assert.Null(obj["sErr"]);
        var retry = new JsonObject(request.Reverse().Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())));
        retry["tbLog"] = new JsonArray(1, 2, 3);
        var second = await action.Execute(player, api, retry);
        Assert.Null(second.Sync);
        Assert.True(JsonNode.DeepEquals(first.Payload, second.Payload));
        return second.Payload;
    }

    [Fact]
    public async Task Registered_receipts_replay_only_an_identical_success_before_the_next_attempt()
    {
        var a = new DlcStages();
        const string api = "DLC_Chapter_LevelSettlement";
        const string enter = """{"nID":4001,"nChapterID":1,"nTeamID":1}""";
        var action = CallGSRouter.FindSettlement(api)!;
        var seed = (await Call(a, "DLC_Chapter_EnterLevel", enter))["nSeed"];
        var req = $$"""{"nID":4001,"nChapterID":1,"nStar":7,"nSeed":{{seed}}}""";
        var other = data.NewPlayer();
        Assert.Empty((await action.Execute(other, api, JsonNode.Parse(req))).Payload.AsArray());
        Assert.Null(new Expedition(other).Str(OfflineState.ServerGroup, 240));
        var saved = await SettleTwice(api, req);
        Assert.Single(saved.AsArray());
        var e = new Expedition(player);
        var receipt = e.Str(OfflineState.ServerGroup, 240)!;
        Assert.NotNull(receipt["Request"]);
        Assert.Null(receipt["Request"]!["tbLog"]);
        Assert.Empty((await action.Execute(other, api, JsonNode.Parse(req))).Payload.AsArray());
        var wrong = JsonNode.Parse(req)!.AsObject();
        wrong["nStar"] = 5;
        Assert.Empty((await action.Execute(player, api, wrong)).Payload.AsArray());
        wrong["nStar"] = 7;
        wrong["bWin"] = false;
        Assert.Empty((await action.Execute(player, api, wrong)).Payload.AsArray());
        Assert.Equal(220u, player.Data.Vigor);
        Assert.Equal(1u, Get(22, 4001));
        Assert.Equal(2u, Get(14, 10002));
        var next = (await Call(a, "DLC_Chapter_EnterLevel", enter))["nSeed"];
        Assert.Null(e.Str(OfflineState.ServerGroup, 240));
        Assert.Empty((await action.Execute(player, api, JsonNode.Parse(req))).Payload.AsArray());
        var failed = $$"""{"nID":4001,"nChapterID":1,"nSeed":{{next}},"bWin":false}""";
        Assert.Empty((await action.Execute(player, api, JsonNode.Parse(failed))).Payload.AsArray());
        Assert.Null(e.Str(OfflineState.ServerGroup, 240));
        Assert.Null(e.Match(200, 4001));
        Assert.Equal(220u, player.Data.Vigor);
        Assert.Equal(1u, Get(22, 4001));
    }

    [Fact]
    public async Task Map_tower_element_defend_and_repression_receipts_do_not_repeat_progress_or_spending()
    {
        var e = new Expedition(player);
        var map = e.Begin(201, new ExploreRun { Level = 5810 })["nSeed"];
        var tower = e.Begin(202, new ExploreRun { Level = 5820 })["nSeed"];
        await SettleTwice("VirCaptureLevel_LevelSettlement", $$"""{"nLevelID":5810,"nSeed":{{map}}}""");
        await SettleTwice("VirCaptureTower_LevelSettlement", $$"""{"nID":5820,"nStar":3,"nSeed":{{tower}}}""");
        Assert.Equal(1u, Get(22, 5810));
        Assert.Equal(1u, Get(22, 5820));
        var element = new ElementActions();
        await Call(element, "ElementLogic_CheckOpenAct", "{}");
        var seed = (await Call(element, "ElementLogic_EnterLevel", """{"nID":4611,"nTeamID":1}"""))["nSeed"];
        await SettleTwice("ElementLogic_LevelSettlement", $$"""{"nID":4611,"nSeed":{{seed}}}""");
        Assert.Equal(3u, Get(1, 47));
        Assert.Equal(1u, Get(22, 4611));
        var defend = new DefendActions();
        await Call(defend, "DefendLogic_CheckOpenAct", "{}");
        seed = (await Call(defend, "DefendLogic_EnterLevel", """{"nID":52,"nDiff":1,"nTeamID":13}"""))["nSeed"];
        await SettleTwice("DefendLogic_LevelSettlement",
            $$"""{"nID":52,"nDiff":1,"nSeed":{{seed}},"nWave":12,"nScore":1100,"bSuccess":true}""");
        Assert.Equal(1u, Get(10, 141));
        Assert.Equal(1100u, Get(10, 5));
        var repression = new RepressionActions();
        await Call(repression, "Repression_Chapter_FirstEnter", "{}");
        await Call(repression, "Repression_Chapter_Difficult_Select", """{"nDiff":3}""");
        seed = (await Call(repression, "Repression_Chapter_EnterLevel", """{"nID":5633,"nTeamID":1}"""))["nSeed"];
        await SettleTwice("Repression_Chapter_LevelSettlement", $$"""{"nID":5633,"nChapterID":3,"nSeed":{{seed}}}""");
        Assert.Equal(1u, Get(22, 5633));
        Assert.Equal(500u, Get(31, 3));
        Assert.Equal(0u, SettlementReceipt.Slot("DarkZone_SaveFightData"));
        Assert.Equal(0u, SettlementReceipt.Slot("DefendLogic_SaveFightData"));
    }

    [Fact]
    public async Task Wish_points_require_an_active_story_and_restore_legacy_map_bits_without_double_claims()
    {
        // The shared small fixture has a one-step wish 102 following 101. The independent
        // resource suite runs the same route against the real 701/703 tasks and map 5810.
        var a = new CaptureTasks();
        var state = new Expedition(player);
        async Task<JsonNode> Claim(uint id) => await Call(a, "VirCaptureTask_GetReward", $$"""{"nId":{{id}}}""");
        Assert.True(CaptureTasks.CanSavePoint(state, 5810, 521));
        Assert.False(CaptureTasks.CanSavePoint(state, 5810, 1109));
        CaptureTasks.Point(state, 5810, 1109);
        Assert.Equal(0u, Get(163, 10002));
        Set(180, 1, 1);
        Set(128, 13001, 5810);
        Set(128, 14021, 0b1111u << 7);
        Assert.False(CaptureTasks.RestoreWish(state, 102));
        Assert.Equal(0u, Get(163, 10002));
        Assert.NotNull((await Claim(10002))["sErr"]);
        Set(180, 403, 3);
        Assert.False(CaptureTasks.RestoreWish(state, 102));
        Assert.Equal(0u, Get(163, 10005));
        Assert.False(CaptureTasks.CanSavePoint(state, 5810, 1108));
        foreach (uint id in new uint[] { 10002, 10003, 10004 })
        {
            Assert.Equal(2u, Get(163, id));
            Assert.Null((await Claim(id))["sErr"]);
            Assert.NotNull((await Claim(id))["sErr"]);
        }
        Assert.Equal(6u, Get(163, 10001));
        Assert.Null((await Claim(10001))["sErr"]);
        Assert.Equal(2u, Get(163, 10005));
        Assert.Equal(0u, Get(180, 406));
        Assert.Null((await Claim(10005))["sErr"]);
        Assert.Equal(1u, Get(180, 406));
        Assert.Equal(2u, Get(180, 3));
        Assert.Equal(0u, Get(180, 407));
        Assert.Equal(2u, Get(163, 10006));
        Assert.NotNull((await Claim(10005))["sErr"]);
        Assert.False(CaptureTasks.CanSavePoint(state, 5810, 1108));
        Assert.False(CaptureTasks.RestoreWish(state, 102));
        Assert.Equal(0u, Get(1, 7));
        Set(180, 406, 0);
        Assert.True(CaptureTasks.RestoreWish(state, 102));
        Assert.Equal(0u, Get(180, 406));
    }

    [Fact]
    public async Task Repression_first_win_spends_one_key_and_an_old_balance_or_replay_cannot_refill_it()
    {
        var a = new RepressionActions();
        Set(31, 1, 4);
        Set(1, 25, 1);
        const string enter = "Repression_Chapter_EnterLevel";
        const string settle = "Repression_Chapter_LevelSettlement";
        const string request = """{"nID":5633,"nTeamID":1}""";
        await Call(a, "Repression_Chapter_FirstEnter", "{}");
        Assert.Equal(1u, Get(1, 25));
        var seed = (await Call(a, enter, request))["nSeed"];
        var failure = await Call(a, settle, $$"""{"nID":5633,"nChapterID":3,"nSeed":{{seed}},"bWin":false}""");
        Assert.Null(failure["sErr"]);
        Assert.Equal(1u, Get(1, 25));
        Assert.Equal(0u, Get(22, 5633));
        var state = new Expedition(player);
        Assert.Null(state.Str(OfflineState.ServerGroup, 266));
        seed = (await Call(a, enter, request))["nSeed"];
        await SettleTwice(settle, $$"""{"nID":5633,"nChapterID":3,"nSeed":{{seed}}}""");
        Assert.Equal(0u, Get(1, 25));
        Assert.Equal("repression.ticket_not_enough",
            (await Call(a, enter, """{"nID":5645,"nTeamID":1}"""))["sErr"]!.ToString());
        seed = (await Call(a, enter, request))["nSeed"];
        await SettleTwice(settle, $$"""{"nID":5633,"nChapterID":3,"nSeed":{{seed}}}""");
        Assert.Equal(0u, Get(1, 25));
        Assert.Equal(2u, Get(22, 5633));
        Assert.Equal(500u, Get(31, 3));
        var today = OfflineActivityState.SignDayNow();
        OfflineState.Write(player, 228, new { Season = 4, Day = today - 2, Issued = 1 });
        ExplorationLogin.RefreshDay(player, new NtfSyncPlayer());
        Assert.Equal(6u, Get(1, 25));
        ExplorationLogin.RefreshDay(player, new NtfSyncPlayer());
        Assert.Equal(6u, Get(1, 25));
        OfflineState.Write(player, 228, new { Season = 4, Day = today - 2, Issued = 35 });
        ExplorationLogin.RefreshDay(player, new NtfSyncPlayer());
        Assert.Equal(7u, Get(1, 25));
        Assert.Equal(36u, state.Str(OfflineState.ServerGroup, 228).U("Issued"));
    }

    [Fact]
    public async Task Trial_keeps_best_entry_lineup_and_rejects_bad_cards_or_metrics_without_spending_the_seed()
    {
        var a = new CaptureBattles();
        var e = new Expedition(player);
        Set(128, 3, 15);
        Set(128, 6, 17);
        ExplorationMissions.Refresh(e);
        player.LineupManager = new LineupManager(player);
        await player.LineupManager.UpdateLineup(1, 123, 456, 0, false);
        const string enter = """{"nID":820,"nTeamID":1}""";
        const string settle = "VirCaptureTrial_LevelSettlement";
        var seed = (await Call(a, "VirCaptureTrial_EnterLevel", enter))["nSeed"];
        await player.LineupManager.UpdateLineup(1, 999, 0, 0, false);
        var routed = CallGSRouter.FindSettlement(settle)!;
        foreach (var invalid in new[] { """{"tbKill":[-1]}""", """{"tbKill":{"enemy":0.5}}""",
            """{"tbKill":[],"tbTrialCard":[999,0,0]}""", """{"tbKill":[],"tbTrialCard":[100001,100001,0]}""",
            """{"tbKill":[],"tbTrialCard":[0,0]}""", "{}" })
        {
            var req = JsonNode.Parse(invalid)!.AsObject();
            req["nID"] = 820;
            req["nSeed"] = seed!.DeepClone();
            Assert.NotNull((await routed.Execute(player, settle, req)).Payload["sErr"]);
            Assert.NotNull(e.Match(203, 820));
            Assert.Null(e.Str(OfflineState.ServerGroup, 243));
        }
        var payload = await SettleTwice(settle,
            $$"""{"nID":820,"tbKill":[10,20],"tbTrialCard":[0,100001,0],"nSeed":{{seed}}}""");
        Assert.Equal("1000", payload["nScore"]!.ToString());
        const string best = """[1000,123,"100001",0,0,0,0,0,0]""";
        Assert.Equal(best, e.Str(57, 2)!.ToJsonString());
        seed = (await Call(a, "VirCaptureTrial_EnterLevel", enter))["nSeed"];
        await SettleTwice(settle, $$"""{"nID":820,"tbKill":[10],"nSeed":{{seed}}}""");
        Assert.Equal(2u, Get(22, 820));
        Assert.Equal(best, e.Str(57, 2)!.ToJsonString());
        Set(128, 6, 18);
        ExplorationMissions.Refresh(e);
        Assert.Equal(0u, Get(128, 7));
        Assert.Empty(e.Str(57, 2)!.AsArray());
        Assert.Null(e.Str(OfflineState.ServerGroup, 243));
    }

    [Fact]
    public void Interpolation_preserves_exact_thirds_and_both_band_endpoints()
    {
        var time = JsonNode.Parse("""[[1,[0.1,100],[0.5,1000]]]""");
        var health = JsonNode.Parse("""[[3,[0.1,100],[0.5,1000]]]""");
        uint? ScoreTime(decimal elapsed, decimal limit) =>
            ExplorationStages.Score(time, new JsonObject { ["nTime"] = elapsed, ["nTotalTime"] = limit });
        Assert.Equal(625u, ScoreTime(2, 3));
        Assert.Equal(625u, ExplorationStages.Score(health, new JsonObject { ["tbHP"] = new JsonArray(1, 0, 0) }));
        Assert.Equal(100u, ScoreTime(9, 10));
        Assert.Equal(1000u, ScoreTime(5, 10));
        Assert.Null(ScoreTime(0, decimal.MaxValue));
    }

    [Fact]
    public void Breakpoints_use_exact_time_health_and_pass_metrics_and_reject_missing_values()
    {
        var rules = JsonNode.Parse("""[[1,[0.1,100],[1,1000]],[3,[0.3,300],[1,1000]],[5,[-20,250],[0,5000]]]""");
        var req = JsonNode.Parse("""{"nTime":90,"nTotalTime":100,"tbHP":[0.2,0.4],"nPassNum":20}""")!.AsObject();
        Assert.Equal(650u, ExplorationStages.Score(rules, req));
        req["nPassNum"] = 0;
        Assert.Equal(5400u, ExplorationStages.Score(rules, req));
        req.Remove("nPassNum");
        Assert.Null(ExplorationStages.Score(rules, req));
        req["nPassNum"] = -1;
        Assert.Null(ExplorationStages.Score(rules, req));
        req["nPassNum"] = 1.5;
        Assert.Null(ExplorationStages.Score(rules, req));
        req["nPassNum"] = 1;
        req["nTime"] = "NaN";
        Assert.Null(ExplorationStages.Score(rules, req));
    }

    [Fact]
    public async Task Alien_zero_kill_invocations_count_once_and_farm_requires_a_valid_unlocked_endless_stage()
    {
        var alien = new AlienDefenseActions();
        await Call(alien, "AlienDefense_CheckOpenAct", "{}");
        var seed = (await Call(alien, "AlienDefense_EnterLevel", """{"nID":6915}"""))["nSeed"];
        await SettleTwice("AlienDefense_LevelSettlement",
            $$"""{"nID":6915,"tbKillInfo":{"0":0,"1":31,"2":0,"51":0},"nSeed":{{seed}},"nScore":450,"nWave":4}""");
        Assert.Equal(31u, Get(143, 51));
        Assert.Equal(0u, Get(143, 52));
        Assert.Equal(257u, Get(143, 111));
        Assert.Equal(450u, Get(143, 2));
        var e = new Expedition(player);
        Assert.Equal("1", e.Str(OfflineState.ServerGroup, 227)!["Summoned"]!.ToString());
        var farm = new FarmWarActions();
        const string enter = """{"nID":8904,"nTeamID":1}""";
        Assert.NotNull((await Call(farm, "FarmWarLogic_EnterLevel", enter))["sErr"]);
        Set(22, 8903, 1);
        seed = (await Call(farm, "FarmWarLogic_EnterLevel", enter))["nSeed"];
        const string api = "FarmWarLogic_LevelSettlement";
        Assert.NotNull((await Call(farm, api, $$"""{"nID":8904,"S":999,"W":4,"nSeed":{{seed}}}"""))["sErr"]);
        Assert.NotNull((await Call(farm, api, $$"""{"nID":8904,"S":-1,"W":4,"nSeed":{{seed}}}"""))["sErr"]);
        Assert.NotNull((await Call(farm, api, $$"""{"nID":8904,"S":0,"W":-1,"nSeed":{{seed}}}"""))["sErr"]);
        Assert.NotNull((await Call(farm, api, $$"""{"nID":8904,"S":0,"nSeed":{{seed}}}"""))["sErr"]);
        Assert.Equal(0u, Get(22, 8904));
        Assert.NotNull(e.Match(223, 8904));
        await SettleTwice(api, $$"""{"nID":8904,"S":1,"W":4,"H":90,"nSeed":{{seed}}}""");
        Assert.Equal(1u, Get(22, 8904));
        Assert.Equal(90u | 4u << 12, Get(21, 8904));
    }

    [Fact]
    public void Monster_migration_keeps_paid_slots_and_existing_rolls_and_serializes_all_pairs_once()
    {
        var template = new MonsterCardExcel { Genre = 18, Detail = 1, Particular = 1, Level = 1, RikiId = 1 };
        template.Loaded();
        try
        {
            var item = new BaseGameItemInfo { TemplateId = template.TemplateId,
                MonsterAffixes = [1, 3, 0, 0, 0, 0, 1, 6, 2, 4, 3, 2, 4, 1, 5, 1, 6, 1] };
            var old = item.MonsterAffixes.Skip(6).ToArray();
            Assert.True(ExplorationLogin.InitializeMonster(item));
            Assert.Equal(new uint[] { 1, 3, 2, 1, 1 }, item.MonsterAffixes.Take(5));
            Assert.InRange(item.MonsterAffixes[5], 1u, 3u);
            Assert.Equal(old, item.MonsterAffixes.Skip(6));
            Assert.False(ExplorationLogin.InitializeMonster(item));
            Assert.Equal(item.MonsterAffixes, item.ToProto().Enhance.Affixs.ToList());
            item.MonsterAffixes = [1, 2];
            Assert.False(ExplorationLogin.InitializeMonster(item));
            Assert.Equal(new uint[] { 1, 2 }, item.MonsterAffixes);
        }
        finally { GameData.MonsterCardData.Remove(template.TemplateId); }
    }

    [Fact]
    public async Task Dark_zone_preserves_legacy_map_and_deduplicates_per_map_and_requires_all_patrol_members()
    {
        var a = new DarkZoneActions();
        var e = new Expedition(player);
        const string map = """{"nLevelID":35}""";
        const string save = "DarkZone_SaveFightData";
        e.Str(16, 2, JsonNode.Parse("""[131107,[],[2],[101],{"pos":[1,2,3]},{},[],0,0,80,9]""")!);
        OfflineState.Write(player, 210, new { Points = new[] { 2 }, Tasks = new[] { 101 } });
        await Call(a, "DarkZone_EnterLevel", """{"nLevelID":11}""");
        Assert.NotNull((await Call(a, "DarkZone_EnterLevel", """{"nLevelID":12}"""))["sErr"]);
        Assert.Equal(196619u, Get(16, 2));
        const string other = """{"nLevelID":11,"tbData":[196619,[],[2],[101],{},{},[],0,0,0,0]}""";
        await Call(a, save, other);
        await Call(a, save, other);
        Assert.Equal(16u, Get(1, 5));
        await Call(a, "DarkZone_EnterLevel", map);
        Assert.Equal("[1,2,3]", e.Str(16, 2)![4]!["pos"]!.ToJsonString());
        Assert.NotNull((await Call(a, save, other))["sErr"]);
        Assert.NotNull((await Call(a, "DarkZone_LeaveLevel", """{"nLevelID":11}"""))["sErr"]);
        Set(16, 14, 1003);
        await Call(a, save, """{"nLevelID":35,"tbData":[131107,[128],[2],[101],{},{},[],0,0,40,3]}""");
        Assert.Equal("80", e.Str(16, 2)![9]!.ToString());
        Assert.Equal("9", e.Str(16, 2)![10]!.ToString());
        Assert.Equal(0u, Get(98, 1003));
        await Call(a, save, """{"nLevelID":35,"tbData":[131107,[384],[2],[101],{},{},[],0,0,82,10]}""");
        Assert.Equal(2u, Get(98, 1003));
        Assert.Equal(2u, Get(16, 24));
        Assert.Equal(16u, Get(1, 5));
        Assert.NotNull((await Call(a, save, """{"nLevelID":35,"tbData":[131107,[],[],[],{},{},[],0,0,-1,0]}"""))["sErr"]);
        Assert.Equal("82", e.Str(16, 2)![9]!.ToString());
    }

    [Fact]
    public async Task Fishing_event_only_updates_a_currently_offered_mission_on_the_active_map()
    {
        var a = new DarkZoneActions();
        const string map = """{"nLevelID":35}""";
        await Call(a, "DarkZone_EnterLevel", map);
        void Catch(uint id) => ExplorationLogin.OnFishing(player, new NtfSyncPlayer(), id);
        Catch(35);
        Set(16, 14, 1002);
        Catch(11);
        Catch(326);
        Assert.NotNull((await Call(a, "DarkZone_CompleteMission", """{"nId":1002}"""))["sErr"]);
        Assert.Equal(0u, Get(98, 1002));
        Catch(35);
        await Call(a, "DarkZone_LeaveLevel", map);
        Catch(35);
        Assert.Equal(2u, Get(98, 1002));
        await Call(a, "DarkZone_EnterLevel", map);
        for (int i = 0; i < 6; i++) Catch(35);
        Assert.Equal(10u, Get(98, 1002));
        await Call(a, "DarkZone_GetMissionAward", """{"nId":1002}""");
        Catch(35);
        Assert.Equal(11u, Get(98, 1002));
        Assert.NotNull((await Call(a, "DarkZone_GetMissionAward", """{"nId":1002}"""))["sErr"]);
    }
}
