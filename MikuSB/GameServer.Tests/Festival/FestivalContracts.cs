using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Festival;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.GameServer.Server.CallGS.Handlers.DreamCard;
using MikuSB.GameServer.Server.CallGS.Handlers.Tower;
using MikuSB.GameServer.Tests.Activity;
using MikuSB.Proto;
using MikuSB.Util;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace MikuSB.GameServer.Tests.Festival;

[Collection("Offline progress")]
public sealed partial class FestivalContracts : IDisposable
{
    private readonly string original = ConfigManager.Config.Path.ResourcePath;
    private readonly OfflineProgressData fixture;
    private readonly FestivalPlayer p;
    private static readonly Dictionary<string, FestivalAction> Handlers = typeof(FestivalAction).Assembly.GetTypes()
        .Where(t => !t.IsAbstract && typeof(FestivalAction).IsAssignableFrom(t))
        .SelectMany(t => t.GetCustomAttributes<CallGSApiAttribute>().Select(a => (a.Api, Handler: (FestivalAction)Activator.CreateInstance(t)!)))
        .ToDictionary(pair => pair.Api, pair => pair.Handler);

    public FestivalContracts(OfflineProgressData data)
    {
        fixture = data;
        // Keep the shared offline-quest fixture's catalog isolated from the exported festival tables.
        _ = OfflineActivityQuests.HasReward(12001);
        ConfigManager.Config.Path.ResourcePath = ResourceRoot();
        p = new FestivalPlayer(data.NewPlayer(), new NtfSyncPlayer());
        FestivalLogin.Initialize(p.Player);
    }

    private static string ResourceRoot([CallerFilePath] string source = "")
    {
        for (var parent = Directory.GetParent(source); parent != null; parent = parent.Parent)
        {
            var resources = Path.Combine(parent.FullName, "Server", "Resources");
            if (File.Exists(Path.Combine(resources, "dlc", "DreamCard", "talent.json"))) return resources;
        }
        throw new DirectoryNotFoundException("Local Server/Resources required for festival contract tests.");
    }
    public void Dispose() => ConfigManager.Config.Path.ResourcePath = original;

    private async Task<JsonNode> Send(string api, object? args = null)
    {
        var (payload, _) = await Handlers[api].Execute(p.Player, api, JsonSerializer.SerializeToNode(args));
        Assert.Null(payload.Parent); // Chapter_DealLevelSettlement wraps this node in a new JSON object.
        return payload;
    }

    [Fact]
    public async Task RegistrationAndEmptyRequests()
    {
        Assert.Equal(90, Handlers.Count);
        foreach (var (api, handler) in Handlers)
        {
            var meta = handler.GetType().GetCustomAttributes<CallGSApiAttribute>().Single(a => a.Api == api);
            Assert.Equal(meta.Settlement, CallGSRouter.FindSettlement(api) != null);
            await Send(api);
            await Send(api, new { nID = -1, nId = uint.MaxValue, nSeed = 0 });
        }
        Assert.Equal("TargetShoot_S2CMsg", Handlers["TargetShoot_C2SMsg"].ResponseApi("TargetShoot_C2SMsg"));
        Assert.Equal("", Handlers["DreamCard_UpdateData3"].ResponseApi("DreamCard_UpdateData3"));
        Assert.Equal("chess.get_reward_callback", Handlers["chess.apply_get_reward"].ResponseApi("chess.apply_get_reward"));
    }

    [Fact]
    public async Task DreamFailureAndFirstClearReplay()
    {
        var seed = p.Begin(300, 2, 1, 1);
        var req = new { nID = 2, nType = 1, nDiff = 1, nSeed = seed, nStarValue = 7 };
        Assert.Equal(2u, (await Send("DreamCard_LevelFail", req)).U("nID"));
        Assert.Equal(0u, p.Get(152, 21));
        Assert.Equal(0u, p.Get(1, 105));
        req = req with { nSeed = p.Begin(300, 2, 1, 1) };
        for (var i = 0; i < 2; i++)
            DreamCard_LevelSettlement.HandleSettlement(p.Player, JsonSerializer.SerializeToNode(req));
        Assert.Equal(1u, p.Get(152, 21));
        Assert.Equal(7u, p.Get(152, 23));
        Assert.Equal(2u, p.Get(152, 24));
        Assert.Equal(1u, p.Get(1, 105));
        var claim = new { tbIdList = new[] { 1, 1 } };
        Assert.NotEmpty((await Send("DreamCard_QuickGetStarReward", claim))["tbAwards"]!.AsArray());
        Assert.Empty((await Send("DreamCard_QuickGetStarReward", claim))["tbAwards"]!.AsArray());
        await Send("DreamCard_UnlockTalent", new { nID = 501 });
        Assert.Equal(0u, p.Get(1, 105));
        Assert.Equal(1u, p.Get(154, 501));
        await Send("DreamCard_ResetTalent", new { nTab = 0 });
        await Send("DreamCard_ResetTalent", new { nTab = 0 });
        Assert.Equal(1u, p.Get(1, 105));
    }

    [Fact]
    public async Task DreamIncrementalSaveAndEndlessExit()
    {
        Assert.Null(DreamCard_UpdateData.Save(p,
            JsonNode.Parse("""[{"id":1,"data":{"ID":8,"v":5,"old":1}},{"id":601,"data":{"LevelId":101,"nScore":12}}]"""))["sErr"]);
        Assert.NotNull(DreamCard_UpdateData.Save(p,
            JsonNode.Parse("""[{"id":1,"data":null},{"id":605,"data":{}}]"""))["sErr"]);
        await Send("DreamCard_UpdateData3", new[] { new { id = 1, data = new { v = 7, old = "nil" } } });
        var card = JsonNode.Parse(p.Str(62, 1)!)!;
        Assert.Equal(7u, card.U("v"));
        Assert.Equal(8u, card.U("ID"));
        Assert.Null(card["old"]);
        await Send("DreamCard_UpdateData3", new[] { new { id = 601, data = new { nScore = 456 } } });
        Assert.Equal(101u, JsonNode.Parse(p.Str(62, 601)!).U("LevelId"));
        var result = await Send("DreamCard_EndlessLevelSettlement", new { nID = 101, nType = 3 });
        Assert.Equal(456u, result.U("NewRecord"));
        Assert.Equal("DreamCard_LevelSettlement", Handlers["DreamCard_EndlessLevelSettlement"].ResponseApi("DreamCard_EndlessLevelSettlement"));
        var mission = new { tbIdList = new[] { 20206, 20206, 19016 } };
        Assert.Single((await Send("DreamCard_QuickGetReward", mission))["tbAwards"]!.AsArray());
        Assert.Empty((await Send("DreamCard_QuickGetReward", mission))["tbAwards"]!.AsArray());
        Assert.Equal(3u, p.Get(7, 20206));
        Assert.Equal(456u, p.Get(152, 1015));
        Assert.Equal("null", p.Str(62, 601));
        var seed = p.Begin(300, 30, 2, 1);
        await Send("DreamCard_LevelFail", new { nID = 30, nType = 2, nDiff = 1, nScore = 150000, nSeed = seed });
        Assert.Equal(150000u, p.Get(152, 305));
        Assert.Equal(4u, p.Get(152, 0));
        var id = FestivalData.Rows("dlc/DreamCard/chall_reward").First(r => r.U("ChallTimeID") == 4).U("MessID");
        await Send("DreamCard_QuickGetScoreReward", new { nId = 4, tbIdList = new[] { id } });
        Assert.Equal(1u, p.Get(153, id));
    }

    [Fact]
    public async Task FishBaitRecordAndCollection()
    {
        var cast = new { nNodeID = 11, nSelectBait = 38 };
        Assert.NotNull((await Send("FishingServer_BeginFishing", cast))["sError"]);
        p.Set(1, 77, 2);
        var fish = (await Send("FishingServer_BeginFishing", cast)).U("nfishid");
        Assert.InRange(fish, 1u, 2u);
        var end = await Send("FishingServer_EndFishing", new { nState = 1 });
        Assert.Equal(fish, end["tbFishInfo"].U("nID"));
        Assert.True(end["tbFishInfo"].U("nWeight") > 0);
        Assert.True(JsonNode.DeepEquals(end, await Send("FishingServer_EndFishing", new { nState = 1 })));
        Assert.Equal(1u, p.Get(1, 77));
        Assert.Equal(1u, p.Get(32, 20001 + 10 * fish));
        Assert.Equal(1u, p.Get(32, 10111));
        Assert.Equal(1u, p.Get(32, 20004 + 10 * fish));
        await Send("FishingServer_ReadFishRecord", new { nFishID = fish });
        Assert.Equal(0u, p.Get(32, 20004 + 10 * fish));
        Assert.NotNull((await Send("FishingServer_EndFishing", new { nState = 1 }))["sError"]);
        var claim = new { nId = 2, tbIdList = new[] { 1, 1, 2 } };
        Assert.NotEmpty((await Send("FishingServer_GetCollectAward", claim))["tbRewards"]!.AsArray());
        Assert.Empty((await Send("FishingServer_GetCollectAward", claim))["tbRewards"]!.AsArray());
        Assert.Equal(2u, p.Get(32, 20));
        p.Set(32, 1, 100);
        await Send("FishingServer_GetLevelAward", new { nLevel = 2 });
        Assert.Equal(4u, p.Get(32, 10));
    }

    [Fact]
    public async Task TowerCheckpointsAndAwardGroups()
    {
        p.Set(3, 2, (2u << 24) | 301);
        p.Set(3, 10, 1234);
        p.Set(3, 10301, 7);
        await Send("ClimbTowerLogic_TowerGiveUp", new { nType = 1 });
        Assert.Equal(0u, p.Get(3, 10));
        Assert.Equal(7u, p.Get(3, 10301));
        for (uint id = 6001; id <= 6003; id++) p.Set(22, id, 1);
        await Send("TowerEventLogic_GetReward", new { nChapterID = 1 });
        Assert.Equal(16u, p.Get(13, 1));
        var seed = (await Send("ClimbTower_EnterLevel", new { nId = 4, nTeamId = 30, nBuffId = 4 })).U("nSeed");
        var req = new { nId = 4, nSeed = seed, nStar = 7, bSuccess = true };
        await Send("ClimbTower_LevelSettlement", req);
        await Send("ClimbTower_LevelSettlement", req);
        Assert.Equal(1u, p.Get(22, 8864));
        Assert.Equal(263u, p.Get(21, 8864));
        await Send("ClimbTower_Award", new { tbList = new[] { 1, 1 } });
        Assert.Equal(1u, p.Get(174, 10));
    }

    [Fact]
    public async Task BossRecordResetAndSeasonZone()
    {
        var open = await Send("BossLogic_GetOpenID");
        Assert.Equal(18u, open.U("nID"));
        var seed = (await Send("BossLogic_EnterLevel", new { nID = 33, nTeamID = 15, nDifficulty = 4 })).U("nSeed");
        Assert.NotEqual(0u, seed);
        await Send("BossLogic_LevelSettlement", new { nID = 33, nSeed = seed, nDiff = 4 });
        await Send("BossLogic_Record", new { nID = 33, nSeed = seed, bRecord = true, nTime = 21 });
        Assert.Equal("1150", p.Str(50, 434));
        await Send("BossLogic_GetReward", new { Mileage = 1 });
        Assert.Equal("1", p.Str(50, 1));
        await Send("BossLogic_OneClicReward");
        await Send("BossLogic_Reset", new { nID = 33 });
        Assert.Equal("0", p.Str(50, 434));
        Assert.Equal("1", p.Str(50, 1));
        await Send("SeasonBoss_CheckOpen", new { ForceEnter = true });
        var s = (await Send("SeasonBoss_EnterLevel", new { nID = 3531, nTeamID = 16, nZoneID = 2, nDifficulty = 1 })).U("nSeed");
        Assert.NotEqual(0u, s);
        var finished = new { nID = 3531, nSeed = s, nZoneID = 2, nDiff = 1, nDamage = 134, nTime = 20.5, bRecord = true };
        await Send("SeasonBoss_LevelSettlement", finished);
        await Send("SeasonBoss_Record", finished);
        Assert.Equal("134", p.Str(26, 35414));
        Assert.Equal("20.5", p.Str(26, 35415));
        Assert.Equal(1u, p.Get(18, 3));
        Assert.Equal(65536u, p.Get(18, 7));
        var claim = new { tbTaskID = new[] { 19016, 19016, 20206 } };
        Assert.Equal(2, (await Send("SeasonBoss_GetReward", claim))["tbAward"]!.AsArray().Count);
        Assert.Empty((await Send("SeasonBoss_GetReward", claim))["tbAward"]!.AsArray());
        Assert.Equal(3u, p.Get(7, 19016));
    }

    [Fact]
    public async Task ArcadeBestRecordsAndExit()
    {
        await Send("TargetShoot_C2SMsg", new { FuncName = "RecordFirstEnter" });
        await Send("TargetShoot_C2SMsg", new { FuncName = "RecordHighestScore", Score = 53 });
        var target = await Send("TargetShoot_C2SMsg", new { FuncName = "RecordHighestScore", Score = 3 });
        Assert.Equal(53u, target.U("Score"));
        Assert.Equal(1u, p.Get(106, 0));
        var timed = new { nID = 8406, nSession = 1, nTeamID = 1 };
        var seed = (await Send("FunTimed_EnterLevel", timed)).U("nSeed");
        await Send("FunTimed_LevelExit", timed);
        var finish = new { nID = 8406, nSeed = seed, nStar = 2, nScore = 2100 };
        Assert.NotNull((await Send("FunTimed_LevelSettlement", finish))["sErr"]);
        finish = finish with { nSeed = (await Send("FunTimed_EnterLevel", timed)).U("nSeed") };
        var awards = await Send("FunTimed_LevelSettlement", finish);
        Assert.Equal(2, awards["tbAwards"]!.AsArray().Count);
        Assert.Equal(3u, p.Get(21, 8406));
        Assert.Equal(2100u, p.Get(22, 8406));
        finish = finish with { nSeed = (await Send("FunTimed_EnterLevel", timed)).U("nSeed"), nScore = 200 };
        Assert.Empty((await Send("FunTimed_LevelSettlement", finish))["tbAwards"]!.AsArray());
        Assert.Equal(2100u, p.Get(22, 8406));
        var girl = new { nID = 8656 };
        var first = (await Send("GirlRush_EnterLevel", girl)).U("nSeed");
        await Send("GirlRush_LevelFail", girl);
        Assert.NotNull((await Send("GirlRush_LevelSettlement", new { girl.nID, nScoreLevel = 1, nSeed = first }))["sErr"]);
        var second = (await Send("GirlRush_EnterLevel", girl)).U("nSeed");
        await Send("GirlRush_LevelSettlement", new { girl.nID, nScoreLevel = 2, nSeed = second });
        await Send("GirlRush_SaveData", new { nLeveId = girl.nID, nWeaponIdx = 1, nSkillIdx = 2, nRoleId = 1, nFireModel = 0 });
        Assert.Equal((2u << 26) | (2u << 18) | (1u << 14) | 1, p.Get(158, 8656));
        var earned = await Send("GirlRush_GetAward", new { nIndex = -1 });
        Assert.Equal(2, earned["tbAward"]!.AsArray().Count);
        Assert.Equal(0u, p.Get(160, 3));
        Assert.Empty((await Send("GirlRush_GetAward", new { nIndex = 1 }))["tbAward"]!.AsArray());
    }

    [Fact]
    public async Task ChessFightChestAndMapProgressRemainSeparate()
    {
        await Send("ChessLogic_CheckOpenAct");
        await Send("ChessLogic_EnterMap", new { nId = 1, nMapId = 1 });
        var common = new { activityId = 1, activityType = 1, moduleName = "dlc1", fightId = 1, nTeamID = 19 };
        p.Text(12, 1, "[[5,44]]");
        await Send("chess.apply_on_map_save", new { common.activityId, common.activityType, common.moduleName, tbMapId = new[] { 1 } });
        Assert.Equal("[[5,44]]", p.Str(12, 1));
        await Send("ChessLogic_ChangeFormation", new { tbFormation = new object[] { new object[] { 10, true }, new[] { 0 }, new[] { 0 } } });
        Assert.Equal("[[10,true],[0],[0]]", p.Str(12, 51));
        var seed = (await Send("Chess_EnterLevel", common)).U("nSeed");
        await Send("Chess_LevelFail", common);
        var settle = new { common.activityId, common.activityType, common.moduleName, common.fightId, nSeed = seed };
        Assert.NotNull((await Send("Chess_LevelSettlement", settle))["sErr"]);
        settle = settle with { nSeed = (await Send("Chess_EnterLevel", common)).U("nSeed") };
        await Send("Chess_LevelSettlement", settle);
        await Send("Chess_LevelSettlement", settle);
        Assert.Equal(1u, p.Get(12, 11));
        var chest = new { common.activityId, common.activityType, rewardIndex = 101 };
        Assert.NotEmpty((await Send("chess.apply_get_reward", chest)).AsArray());
        Assert.Empty((await Send("chess.apply_get_reward", chest)).AsArray());
        await Send("chess.apply_map_complete", new { common.activityId, common.activityType, mapId = 1 });
        Assert.Equal(2u, p.Get(12, 99));
        Assert.Equal(32u, p.Get(12, 103));
        await Send("RichmanLogic_CheckOpenAct");
        Assert.Equal(0u, p.Get(12, 99));
        await Send("ChessLogic_CheckOpenAct");
        Assert.Equal(2u, p.Get(12, 99));
    }

    [Fact]
    public async Task RichmanRankCurrencyAndLoveEnding()
    {
        await Send("RichmanLogic_CheckOpenAct");
        var first = await Send("RichmanLogic_EnterMap", new { nId = 4, nMapId = 1 });
        var req = new { mapId = 1, nSeed = first.U("nSeed"), activityId = 4, nRank = 1 };
        Assert.Equal(20u, (await Send("RichmanLogic_MapSettlement", req)).U("RewardNum"));
        await Send("RichmanLogic_MapSettlement", req);
        Assert.Equal(20u, p.Get(1, 113));
        Assert.Equal(1u, p.Get(121, 15));
        p.Text(52, 1, "classic-save");
        await Send("RichManLoveLogic_CheckOpenAct");
        Assert.Equal("", p.Str(52, 1));
        var love = await Send("RichManLoveLogic_EnterMap", new { nId = 3, nMapId = 1 });
        p.Set(1, 61, 1);
        await Send("RichManLoveLogic_UseDice");
        Assert.Equal(0u, p.Get(1, 61));
        Assert.NotNull((await Send("RichManLoveLogic_LikeEnd", new { nId = 1 }))["sErr"]);
        await Send("RichManLoveLogic_SettlementUnlockEnd", new { nId = 1, nMapId = 1 });
        await Send("RichManLoveLogic_LikeEnd", new { nId = 1 });
        Assert.Equal(1u, p.Get(131, 26));
        await Send("RichManLoveLogic_MapSettlement", new { mapId = 1, nSeed = love.U("nSeed"), activityId = 2 });
        Assert.Equal(1u, p.Get(121, 15));
        await Send("RichmanLogic_CheckOpenAct");
        Assert.Equal("classic-save", p.Str(52, 1));
    }

    private async Task StartDuel()
    {
        Assert.Equal(1u, (await Send("DonoDuel_ClientCheck")).U("nActId"));
        Assert.NotNull((await Send("DonoDuelTask_Accept", new { nId = 102 }))["sError"]);
        await Send("DonoDuelTask_Accept", new { nId = 101 });
        await Send("DonoDuelTask_DoSomething", new { nCheckTaskId = 101 });
        var award = await Send("DonoDuelTask_GetReward", new { nId = 101 });
        Assert.Equal(3, award["tbRewards"]!["tbCardId"]!.AsArray().Count);
        Assert.Equal(new uint[] { 4, 1, 6, 18, 2000 }, award["tbRewards"]!["tbItems"]![0].Ids());
        Assert.Equal(2000u, p.Get(1, 127));
        Assert.Equal(7u, p.Get(186, 101));
        Assert.Equal(3u, p.Get(185, 3));
        Assert.NotNull((await Send("DonoDuelTask_GetReward", new { nId = 101 }))["sError"]);
        Assert.Equal(3u, p.Get(185, 3));
        Assert.Equal(2000u, p.Get(1, 127));
    }

    [Fact]
    public async Task DuelCardsLocksCostsAndArena()
    {
        await StartDuel();
        var first = new { nUniqueId = 1 };
        Assert.NotNull((await Send("DonoDuel_UpgradeQuality", first))["sError"]);
        Assert.Equal(65536u, p.Get(185, 1002));
        p.Set(1, 127, 10000);
        Assert.NotNull((await Send("DonoDuel_UpgradeQuality", first))["sError"]);
        Assert.Equal(10000u, p.Get(1, 127));
        p.Set(186, 103, 7);
        await Send("DonoDuel_UpgradeQuality", first);
        Assert.Equal(9300u, p.Get(1, 127));
        await Send("DonoDuel_UpgradeAttr", new { nUniqueId = 1, nPos = 1 });
        Assert.InRange(p.Get(185, 1003), 6000u, 6800u);
        Assert.Equal(9000u, p.Get(1, 127));
        await Send("DonoDuel_ChangeFormation", new { nType = 2, tbFormation = new[] { 1, 2, 3 } });
        Assert.Equal(65538u, p.Get(185, 14));
        await Send("DonoDuel_SetLock", new { nUniqueId = 3, bLock = true });
        Assert.Equal(65537u, p.Get(185, 1022));
        Assert.NotNull((await Send("DonoDuel_Recycle", new { tbRecycle = new[] { 3 } }))["sError"]);
        await Send("DonoDuelTask_Accept", new { nId = 102 });
        var enter = new { nID = 5505, nTeamID = 1 };
        var seed = (await Send("DonoDuelArena_EnterLevel", enter)).U("nSeed");
        await Send("DonoDuelArena_LevelFail", enter);
        Assert.Equal(0u, p.Get(22, 5505));
        seed = (await Send("DonoDuelArena_EnterLevel", enter)).U("nSeed");
        await Send("DonoDuelArena_LevelSettlement", new { enter.nID, nSeed = seed });
        await Send("DonoDuelArena_LevelSettlement", new { enter.nID, nSeed = seed });
        Assert.Equal(1u, p.Get(22, 5505));
        Assert.Equal(5u, p.Get(186, 102));
        await Send("DonoDuel_StudySkillTree", new { nSkillId = 1 });
        await Send("DonoDuel_StudySkillTree", new { nSkillId = 1 });
        Assert.Equal(4000u, p.Get(1, 127));
        Assert.Equal(1u, p.Get(185, 91));
    }

    [Fact]
    public async Task RogueRoomReplayAndCardIntegration()
    {
        await StartDuel();
        var seed = (await Send("DonoDuelRogue_EnterLevel", new { nID = 5500, nTeamID = 1 })).U("nSeed");
        await Send("DonoDuelRogue_SelectBondTag", new { nBondTag = 1 });
        var room = new { nLevelID = 5500, nRoomId = 5500, nSeed = seed, nCatchId = 1 };
        await Send("DonoDuelRogue_RoomSettlement", room);
        room = room with { nRoomId = 5501, nCatchId = 2 };
        for (var i = 0; i < 2; i++)
        {
            var reward = await Send("DonoDuelRogue_RoomSettlement", room);
            Assert.Equal(3, reward["tbAward"]!["tbHeroCard"]!.AsArray().Count);
        }
        Assert.Equal(6u, p.Get(185, 3));
        Assert.Equal(2100u, p.Get(1, 127)); // Task 101 + one tutorial room.
        await Send("DonoDuel_UpgradeStar", new { nUniqueId = 4, tbMaterial = new[] { 5, 6 }, nSourStar = 2 });
        Assert.Equal(65538u, p.Get(185, 1031));
        Assert.Equal(4u, p.Get(185, 3));
        await Send("DonoDuel_UpgradeSkill", new { nUniqueId = 4, nSkillId = 101, nPos = 1 });
        Assert.Equal(101u << 16, p.Get(185, 1036));
        await Send("DonoDuel_LockSkill", new { nUniqueId = 4, nLockSkillPos = 1, bLock = true });
        Assert.Equal(65538u, p.Get(185, 1032));
        room = room with { nRoomId = 6411, nCatchId = 3 }; // Guide door points straight to settlement.
        await Send("DonoDuelRogue_LevelSettlement", room);
        await Send("DonoDuelRogue_LevelSettlement", room);
        Assert.Equal(1u, p.Get(185, 5));
        Assert.Equal(2100u, p.Get(1, 127));
    }

    [Fact]
    public async Task FishingUsesSavedMapTime()
    {
        p.Set(1, 77, 2);
        var req = new { nNodeID = 140, nSelectBait = 38 };
        Assert.Equal(31u, (await Send("FishingServer_BeginFishing", req)).U("nfishid"));
        await Send("FishingServer_EndFishing", new { nState = 0 });
        Assert.Equal(2u, p.Get(1, 77));
        p.Set(128, 13001, 325);
        p.Set(128, 13007, 2);
        Assert.Equal(32u, (await Send("FishingServer_BeginFishing", req)).U("nfishid"));
    }

    [Fact]
    public async Task TacticEvaluationLegacyAndSeededReplay()
    {
        async Task<JsonNode> Finish(object req)
        {
            var result = await TowerEventChapter_LevelSettlement.HandleSettlement(p.Player, JsonSerializer.SerializeToNode(req));
            Assert.Null(result.Response.Parent);
            return result.Response;
        }
        var old = new { nID = 6001, nChapterID = 1 };
        Assert.NotNull((await Finish(old))["sErr"]);
        Assert.NotNull((await Finish(new { nID = 6001, nChapterID = 2, tbLog = new { }, nTime = 3 }))["sErr"]);
        Assert.Equal(0u, p.Get(22, 6001));
        var legacy = new { old.nID, old.nChapterID, tbLog = new { }, nTime = 3 };
        Assert.Equal(2, (await Finish(legacy)).AsArray().Count);
        await Finish(legacy);
        Assert.Equal(1u, p.Get(22, 6001));
        var seed = p.Begin(302, 6002);
        var current = new { nID = 6002, nChapterID = 1, nSeed = seed };
        Assert.NotNull((await Finish(current with { nSeed = seed + 1 }))["sErr"]);
        Assert.Null((await Send("TowerEventChapter_LevelFail", new { current.nID }))["sErr"]);
        Assert.NotNull((await Finish(current))["sErr"]);
        Assert.Equal(0u, p.Get(22, 6002));
        current = current with { nSeed = p.Begin(302, 6002) };
        Assert.NotEmpty((await Finish(current)).AsArray());
        await Finish(current);
        Assert.Equal(1u, p.Get(22, 6002));
        p.Begin(302, 6001);
        Assert.Empty((await Finish(old)).AsArray());
        Assert.Equal(2u, p.Get(22, 6001));
        Assert.Equal(263u, p.Get(21, 6001));
    }

    [Fact]
    public async Task RogueMinigameRequiresRoomAndCapsRolls()
    {
        await StartDuel();
        var seed = (await Send("DonoDuelRogue_EnterLevel", new { nID = 5500, nTeamID = 1 })).U("nSeed");
        var spin = new { nRoomId = 6214, nSeed = seed };
        Assert.NotNull((await Send("DonoDuelRogue_MiniGameSettlement", spin))["sErr"]);
        uint catchId = 1;
        foreach (var room in new[] { 5500, 5501, 6111, 6121, 6131 })
        {
            var req = new { nLevelID = 5500, nRoomId = room, nSeed = seed, nCatchId = catchId++ };
            Assert.Null((await Send("DonoDuelRogue_RoomSettlement", req))["sErr"]);
        }
        p.Set(1, 127, 20000);
        uint expected = 20000;
        for (var i = 0; i < 2; i++)
        {
            var result = await Send("DonoDuelRogue_MiniGameSettlement", spin);
            var prize = FestivalData.Row("dlc/DonoDuel/donoduel_catch_room_minigame", result.U("nAwardId"));
            Assert.NotNull(prize);
            expected -= 4000;
            if (prize.U("RewardType") == 1) expected += prize["Reward1"].At(4);
            else Assert.NotEqual(0u, result.U("nUniqueId"));
            Assert.Equal(expected, p.Get(1, 127));
        }
        Assert.Equal(2u, p.Get(185, 504));
        var cash = p.Get(1, 127);
        Assert.NotNull((await Send("DonoDuelRogue_MiniGameSettlement", spin))["sErr"]);
        Assert.Equal(cash, p.Get(1, 127));
    }

    [Fact]
    public async Task DuelPrerequisitesRecycleAndBulkClaims()
    {
        await StartDuel();
        Assert.NotNull((await Send("DonoDuel_UpgradeLeaderSkill", new { nSkillId = 2 }))["sError"]);
        p.Set(22, 5506, 1);
        Assert.Equal(2u, (await Send("DonoDuel_UpgradeLeaderSkill", new { nSkillId = 2 })).U("nSkillId"));
        Assert.Equal(2u, p.Get(185, 4));
        p.Set(1, 127, 1500);
        p.Set(186, 103, 7);
        foreach (var id in new[] { 1, 2 }) await Send("DonoDuel_UpgradeQuality", new { nUniqueId = id });
        Assert.Equal(100u, p.Get(1, 127));
        Assert.Equal(8u, p.Get(186, 609));
        Assert.Equal(0u, p.Get(186, 605));
        var bulk = new { tbIdList = new[] { 609, 605, 609 } };
        Assert.Single((await Send("DonoDuelTask_QuickGetReward", bulk))["tbRewards"]!.AsArray());
        Assert.Equal(8100u, p.Get(1, 127)); // Remaining 100 plus task 609's 8000.
        Assert.Empty((await Send("DonoDuelTask_QuickGetReward", bulk))["tbRewards"]!.AsArray());
        Assert.Equal(8100u, p.Get(1, 127));
        var recycle = new { tbRecycle = new[] { 3 } };
        var award = (await Send("DonoDuel_Recycle", recycle))["tbRecycleAward"].U("nNum");
        Assert.True(award > 0);
        Assert.Equal(2u, p.Get(185, 3));
        Assert.NotNull((await Send("DonoDuel_Recycle", recycle))["sError"]);
        Assert.Equal(8100u + award, p.Get(1, 127));
    }

    [Fact]
    public async Task BossFailureNeverAddsAPass()
    {
        var seed = (await Send("BossLogic_EnterLevel", new { nID = 33, nTeamID = 15, nDifficulty = 4 })).U("nSeed");
        await Send("BossLogic_LevelFail", new { nID = 33 });
        await Send("BossLogic_LevelFail", new { nID = 33 });
        Assert.Equal("1", p.Str(50, 437));
        Assert.Null(p.Str(50, 436));
        Assert.False((await Send("BossLogic_Record", new { nID = 33, nSeed = seed, bRecord = true }))["bRecord"]!.GetValue<bool>());
        Assert.NotNull((await Send("BossLogic_LevelSettlement", new { nID = 33, nSeed = seed, nDiff = 4 }))["sErr"]);
        var enter = new { nID = 3531, nTeamID = 16, nZoneID = 2, nDifficulty = 1 };
        seed = (await Send("SeasonBoss_EnterLevel", enter)).U("nSeed");
        var lost = new { enter.nID, nSeed = seed, enter.nZoneID, nDiff = 1, nDamage = 0, nReason = 2 };
        await Send("SeasonBoss_LevelFail", lost);
        Assert.Equal("1", p.Str(26, 35417));
        Assert.Null(p.Str(26, 35416));
        Assert.Equal(0u, p.Get(18, 3));
        Assert.Empty((await Send("SeasonBoss_GetReward", new { tbTaskID = new[] { 19016, 12001 } }))["tbAward"]!.AsArray());
    }

    [Fact]
    public async Task DreamExitAndCleanAreIndependent()
    {
        var seed = p.Begin(300, 2, 1, 1);
        var exit = new { nID = 2, nDiff = 1, nType = 1, nSeed = seed };
        await Send("DreamCard_LevelOut", exit);
        Assert.NotNull((await Send("DreamCard_LevelFail", exit))["sErr"]);
        p.Text(62, 601, """{"LevelId":101,"nScore":456}""");
        p.Text(62, 1, "{}");
        p.Text(62, 701, "{}");
        await Send("DreamCard_CleanData");
        Assert.Equal("null", p.Str(62, 1));
        Assert.Equal("null", p.Str(62, 601));
        Assert.Equal("{}", p.Str(62, 701));
        Assert.Empty((await Send("DreamCard_QuickGetReward", new { tbIdList = new[] { 12001 } }))["tbAwards"]!.AsArray());
    }

    [Fact]
    public async Task RichmanVotesRequireFansAndLogsUseTheSession()
    {
        var vote = new { nId = 1, nNum = 200, nTotalNum = 9999 };
        Assert.NotNull((await Send("RichmanLogic_VoteGirl", vote))["sErr"]);
        var inventory = p.Player.InventoryManager.InventoryData.Items;
        inventory[1] = new() { UniqueId = 1, TemplateId = MikuSB.Data.GameResourceTemplateId.FromGdpl(5, 25, 4, 1), ItemCount = 200 };
        Assert.Equal(200u, (await Send("RichmanLogic_VoteGirl", vote)).U("nNum"));
        Assert.False(inventory.ContainsKey(1));
        Assert.Equal(200u, p.Get(118, 3));
        Assert.Single((await Send("RichmanLogic_ReceiveVoteveReward", vote))["tbAward"]!.AsArray());
        Assert.NotNull((await Send("RichmanLogic_ReceiveVoteveReward", vote))["sErr"]);
        Assert.Equal(1u, p.Get(118, 4));
        await Send("RichManLoveLogic_CheckOpenAct");
        var seed = (await Send("RichManLoveLogic_EnterMap", new { nId = 3, nMapId = 1 })).U("nSeed");
        var entry = new { nMapId = 1, nSeed = seed, tbLog = new object[] { 3, 0, "1,2,3" } };
        Assert.Null((await Send("RichManLoveLogic_EnterMapLog", entry))["sErr"]);
        Assert.NotNull((await Send("RichManLoveLogic_EnterMapLog", entry with { nSeed = seed + 1 }))["sErr"]);
        Assert.NotNull((await Send("RichManLoveLogic_QuickGetReward", new { tbIdList = new[] { 12001 } }))["sErr"]);
        await Send("ChessLogic_CheckOpenAct");
        Assert.Null((await Send("chess.client_operation_log", new object[] { 1, 1, 1, 1, 2000, "1,2", "NULL" }))["sErr"]);
        Assert.Equal(2000u, JsonNode.Parse(p.Str(OfflineState.ServerGroup, 315)!).U("Score"));
    }

    [Fact]
    public async Task EndlessArenaTracksTheKillerByUniqueId()
    {
        await StartDuel();
        p.Set(185, 1001, (2u << 16) | 1);
        p.Set(186, 403, 1);
        await Send("DonoDuel_ChangeFormation", new { nType = 3, tbFormation = new[] { 1, 2 } });
        var fight = new { nID = 5518, nTeamID = 1 };
        await Send("DonoDuelArena_EnterLevel", fight);
        var fail = new { fight.nID, tbKill = new[] { new[] { 0, 3 }, new[] { 1, 4 }, new[] { 2, 8 }, new[] { 3, 10 } } };
        await Send("DonoDuelArena_LevelFail", fail);
        await Send("DonoDuelArena_LevelFail", fail);
        Assert.Equal(15u, p.Get(185, 6));
        Assert.Equal(17u, p.Get(186, 403));
        Assert.Equal(0u, p.Get(22, 5518));
    }

    [Fact]
    public async Task RogueShortcutCountsAllTenConfiguredRounds()
    {
        await StartDuel();
        p.Set(186, 202, 7);
        p.Set(186, 203, 1);
        var seed = (await Send("DonoDuelRogue_EnterLevel", new { nID = 5500, nTeamID = 1 })).U("nSeed");
        var room = new { nLevelID = 5500, nRoomId = 5500, nSeed = seed, nCatchId = 1 };
        await Send("DonoDuelRogue_RoomSettlement", room);
        room = room with { nRoomId = 6412, nCatchId = 2 };
        Assert.Null((await Send("DonoDuelRogue_RoomSettlement", room))["sErr"]);
        Assert.Equal(15u, p.Get(185, 502));
        Assert.Equal(1u, p.Get(186, 203));
        for (int step = 15; step <= 23; step++)
        {
            room = room with { nRoomId = 6421, nCatchId = step };
            Assert.Null((await Send("DonoDuelRogue_RoomSettlement", room))["sErr"]);
            Assert.Equal(step == 23 ? 5u : 1u, p.Get(186, 203));
        }
        Assert.NotNull((await Send("DonoDuelRogue_RoomSettlement", room with { nCatchId = 24 }))["sErr"]);
        var end = room with { nRoomId = 6411, nCatchId = 24 };
        Assert.NotNull((await Send("DonoDuelRogue_LevelSettlement", end))["tbAward"]);
        Assert.Equal(1u, p.Get(185, 5));
    }
}
