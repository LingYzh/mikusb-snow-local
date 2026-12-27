using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.GameServer.Server.CallGS.Handlers.DLC;
using MikuSB.GameServer.Server.CallGS.Handlers.VirCapture;
using MikuSB.GameServer.Tests.Activity;
using MikuSB.Util;
using Newtonsoft.Json.Linq;
using Xunit;

namespace MikuSB.GameServer.Tests.Exploration;

[Collection("Offline progress")]
public sealed partial class ExplorationTests
{
    private readonly PlayerInstance player;
    private readonly OfflineProgressData data;

    public ExplorationTests(OfflineProgressData data)
    {
        this.data = data;
        player = data.NewPlayer();
    }

    internal static void WriteTables()
    {
        // Mirror just the columns used by the handlers in the collection's temporary resource root.
        Table("dlc/dlc1/chapter/chapter", """[{"ID":1,"Level":[4001],"StarAward":{"2":[[4,3,2,1,10]]}}]""");
        Table("dlc/dlc1/chapter/level", """[{"ID":4001,"ConsumeVigor":[0,20],"MultipleFight":1,"StarCondition":"{{4,1,test},{21,10},{9}}","FirstDropID":[7000]}]""");
        Table("dlc/dlc_mission", """[{"MissionID":10002,"Type":2,"CheckValue":1,"Param":[4001],"Rewards":[[4,3,2,1,2]]}]""");
        Table("dlc/vircapture/vircapture_mission", """[{"MissionID":5,"Type":212,"CheckValue":5},{"MissionID":351,"Type":314,"Param":[326],"CheckValue":2},{"MissionID":7,"Type":203,"CheckValue":1000,"Rewards":[[4,3,2,1,3]]}]""");
        Table("dlc/vircapture/trial", """[{"ID":820,"TrialCard":[100001,100002],"Score":[[2,[10,100],[30,1000],[50,2500]]]}]""");
        Table("dlc/vircapture/trial_timelist", """[{"Id":17,"TrialId":820,"Condition":{"20":15}}]""");
        Table("dlc/vircapture/tower", """[{"ID":5820,"StarCondition":{"31":1,"1":60}}]""");
        Table("dlc/vircapture/tower_chapter", """[{"ID":1,"Difficult":1,"Level":[5820],"StarAward":{"2":[[4,3,2,1,10]]}}]""");
        Table("dlc/vircapture/captureregion", """[{"Id":5810,"MapId":5810,"LightSwitchCondition":{"20":1}},{"Id":326,"MapId":326,"RandomQuestMax":[1,2,3000]}]""");
        Table("dlc/vircapture/build/building", """[{"ID":1,"MapID":326,"Condition":[6],"BuildLevel":[0,1440],"Attr1":{"63":0,"90":432},"Attr2":{"30":0},"Attr3":{"20":0},"OrginNeed":[[105,50,34]],"OrginInCome":[600],"OpeCost":[180],"AttributeEarnings":[60],"MonsNum":3}]""");
        Table("dlc/vircapture/build/operating_data", """[{"Mapid":326,"Cashid":55,"TaskID":[9000,9001],"Cost":[0],"Max":1000000000,"EarningsBonus":12000}]""");
        Table("dlc/vircapture/build/buildingcondition", """[{"ConditionID":6,"Type":2,"Data":[102]}]""");
        Table("dlc/vircapture/build/vircapture_task", """
            [
              {"ID":102,"Type":9,"Param":[326,102],"CheckValue":1,"PreID":[101]},
              {"ID":103,"Type":2,"Param":[1],"CheckValue":1,"PreID":[102],"Rewards":[[1,4,3,2,1,5]]},
              {"ID":2121,"Type":21,"Param":[1,1,1],"PreID":[2120],"CheckValue":1},
              {"ID":8210,"BigType":6,"Type":23,"GiveUp":1,"Param":[326,8210,55,1000],"CheckValue":1},
              {"ID":9000,"BigType":6,"Type":9,"CheckValue":1,"PreID":[112]},
              {"ID":10001,"Type":15,"Param":[10002,10003,10004],"CheckValue":3,"Condition":{"34":102}},
              {"ID":10002,"Type":18,"Param":[5810,1109],"CheckValue":1,"Condition":{"34":102}},
              {"ID":10003,"Type":18,"Param":[5810,1110],"CheckValue":1,"Condition":{"34":102}},
              {"ID":10004,"Type":18,"Param":[5810,1107],"CheckValue":1,"Condition":{"34":102}},
              {"ID":10005,"Type":18,"Param":[5810,1108],"CheckValue":1,"Condition":{"34":102},"PreID":[10001],"ActivityFinish":[1,102]},
              {"ID":10006,"Type":7,"Param":[10005],"CheckValue":1}
            ]
            """);
        Table("dlc/vircapture/build/vircapture_staff", """[{"Id":102,"MaxLevel":4,"Consume":[2880],"Salary":[18],"Property01":"1,19","Property02":"1,12","Property03":"1,8"}]""");
        Table("dlc/vircapture/build/recruitment_staff", """[{"StaffID":102,"Allor":1,"Finishtaskid":102,"Num":[0,0],"Money":2800}]""");
        Table("dlc/vircapture/build/questpool", """[{"PoolID":1,"MapID":326,"Level1":0,"Level2":30,"RandomQuest":8210}]""");
        OtherTables();
    }

    static partial void OtherTables();

    private static void Table(string path, string rows)
    {
        var file = Path.Combine(ConfigManager.Config.Path.ResourcePath, path + ".json");
        if (File.Exists(file)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, rows);
    }
    private uint Get(uint g, uint s) => new Expedition(player).Get(g, s);
    private void Set(uint g, uint s, uint v) => RewardGrant.GetOrCreateAttr(player, g, s).Val = v;
    private async Task<JsonNode> Call(OfflineActionHandler action, string api, string args) =>
        (await action.Execute(player, api, JsonNode.Parse(args))).Payload;

    [Fact]
    public async Task Dlc_uses_real_drops_tracks_stars_and_rejects_duplicate_or_wrong_seed()
    {
        new DropExcel { ID = 7000, DropRaw = JArray.Parse("[[7000,1]]") }.Loaded();
        new DropGroupExcel { ID = 7000, GropRaw = JArray.Parse("[[[4,3,2,1],10000,5]]") }.Loaded();
        try
        {
            var action = new DlcStages();
            var seed = (await Call(action, "DLC_Chapter_EnterLevel", """{"nID":4001,"nChapterID":1,"nTeamID":1}"""))["nSeed"];
            var req = $$"""{"nID":4001,"nChapterID":1,"nStar":255,"nSeed":{{seed}}}""";
            Assert.Empty((await Call(action, "DLC_Chapter_LevelSettlement", """{"nID":4001,"nChapterID":1,"nSeed":0}""")).AsArray());
            Assert.Single((await Call(action, "DLC_Chapter_LevelSettlement", req)).AsArray());
            Assert.Empty((await Call(action, "DLC_Chapter_LevelSettlement", req)).AsArray());
            Assert.Equal(5u, Get(1, 5));
            Assert.Equal(263u, Get(21, 4001));
            Assert.Equal(1u, Get(22, 4001));
            Assert.Equal(220u, player.Data.Vigor);
            Assert.Single((await Call(action, "DLC_Chapter_STAR_AWARD", "[[1,1],[1,1]]")).AsArray());
            Assert.Equal(2u, Get(30, 1));
            Assert.Equal(15u, Get(1, 5));
            var quick = await Call(new ExplorationAchievement(), "AchievementDLC_QuickGetReward", """{"tbIdList":[10002,10002]}""");
            Assert.Single(quick["tbRewards"]!.AsArray());
            Assert.Equal(17u, Get(1, 5));
            Assert.Equal(3u, Get(14, 10002));
            Assert.Equal(2, (await Call(action, "DLC_Chapter_Mopup", """{"nID":4001,"nChapterID":1,"nTeamID":1,"nMultiple":2}""")).AsArray().Count);
            Assert.Equal(180u, player.Data.Vigor);
            Assert.Equal(17u, Get(1, 5));
        }
        finally
        {
            GameData.DropData.Remove(7000);
            GameData.DropGroupData.Remove(7000);
        }
    }

    [Fact]
    public async Task Capture_map_trial_and_tower_consume_independent_attempts_and_preserve_claim_bits()
    {
        var action = new CaptureBattles();
        var e = new Expedition(player);
        Set(128, 3, 15);
        Set(128, 6, 17);
        var trial = (await Call(action, "VirCaptureTrial_EnterLevel", """{"nID":820,"nTeamID":1}"""))["nSeed"];
        var map = e.Begin(201, new ExploreRun { Level = 5810 })["nSeed"];
        var tower = e.Begin(202, new ExploreRun { Level = 5820 })["nSeed"];
        await Call(action, "VirCaptureLevel_LevelSettlement", $$"""{"nLevelID":5810,"nSeed":{{map}}}""");
        Assert.Equal(1u, Get(22, 5810));
        var payload = $$"""{"nID":820,"tbKill":{"a":10,"b":20},"nSeed":{{trial}}}""";
        Assert.Equal(1000u, (await Call(action, "VirCaptureTrial_LevelSettlement", payload))["nScore"]!.GetValue<uint>());
        Assert.NotNull((await Call(action, "VirCaptureTrial_LevelSettlement", payload))["sErr"]);
        Assert.Equal(1000u, Get(128, 7));
        await Call(new ExplorationAchievement(), "AchievementVirCapture_GetReward", """{"nId":7}""");
        await Call(new ExplorationAchievement(), "AchievementVirCapture_GetReward", """{"nId":7}""");
        Assert.Equal(3u, Get(1, 5));
        await Call(action, "VirCaptureTower_LevelSettlement", $$"""{"nID":5820,"nSeed":{{tower}},"nStar":7}""");
        Assert.Equal(259u, Get(21, 5820));
        var request = """{"nChapterId":1,"nDifficult":1,"nIndex":-1}""";
        Assert.Single((await Call(action, "VirCaptureTower_GetStarAward", request))["tbAwardList"]!.AsArray());
        Assert.Empty((await Call(action, "VirCaptureTower_GetStarAward", request))["tbAwardList"]!.AsArray());
        Assert.Equal(13u, Get(1, 5));
    }

    [Fact]
    public async Task Island_prerequisite_build_operation_hiring_and_double_claim_update_real_attributes()
    {
        var business = new CaptureBusiness();
        var tasks = new CaptureTasks();
        Set(128, 10001, 326);
        Set(128, 10008, 1);
        Assert.NotNull((await Call(business, "VirCaptureBuild_UpgradeBuild", """{"nId":1}"""))["sErr"]);
        Set(163, 101, 3);
        await Call(tasks, "VirCaptureTask_DoSomething", """{"nType":9,"nTaskId":102,"nCheckTaskId":102,"nMapId":326}""");
        await Call(tasks, "VirCaptureTask_GetReward", """{"nId":102}""");
        await Call(business, "VirCaptureBuild_UpgradeBuild", """{"nId":1}""");
        Assert.Equal(1u, Get(161, 10031));
        await Call(tasks, "VirCaptureTask_GetReward", """{"nId":103}""");
        Assert.NotNull((await Call(tasks, "VirCaptureTask_GetReward", """{"nId":103}"""))["sError"]);
        Assert.Equal(5u, Get(1, 5));
        await Call(business, "VirCaptureBuild_OperateBuilding", """{"nMapId":326}""");
        Assert.Equal(420u, Get(1, 111));
        Assert.NotNull((await Call(business, "VirCaptureStaff_Recruit", """{"nStaffId":102}"""))["sErr"]);
        Set(1, 111, 6000);
        await Call(business, "VirCaptureStaff_Recruit", """{"nStaffId":102}""");
        await Call(business, "VirCaptureBuild_AssignWorker", """{"nId":1,"nStaffId":102,"nStaffState":1}""");
        Assert.Equal(102u, Get(161, 10041));
        Assert.Equal(1u, Get(162, 2143));
        await Call(business, "VirCaptureStaff_Upgrade", """{"nMapId":326,"nStaffId":102}""");
        Assert.Equal(2u, Get(162, 2141));
        Assert.Equal(320u, Get(1, 111));
    }

    [Fact]
    public async Task Lost_battles_and_replayed_missions_do_not_yield_extra_rewards_or_callbacks()
    {
        var dlc = new DlcStages();
        var battles = new CaptureBattles();
        var awards = new ExplorationAchievement();
        var e = new Expedition(player);
        foreach (var (slot, id, action, fail) in new (uint, uint, OfflineActionHandler, string)[]
        {
            (200, 4001, dlc, "DLC_Chapter_LevelFail"),
            (202, 5820, battles, "VirCaptureTower_LevelFail"),
            (203, 820, battles, "VirCaptureTrial_LevelFail")
        })
        {
            e.Begin(slot, new ExploreRun { Level = id });
            await Call(action, fail, new JsonObject { ["nID"] = id }.ToJsonString());
            Assert.Null(e.Match(slot, id));
            Assert.Equal(0u, Get(22, id));
            Assert.Empty(action.ResponseApi(fail));
        }
        Set(14, 10002, 2);
        Set(133, 7, 2000);
        for (int i = 0; i < 2; ++i)
        {
            await Call(awards, "AchievementDLC_GetReward", """{"nId":10002}""");
            await Call(awards, "AchievementVirCapture_QuickGetReward", """{"tbIdList":[7,7]}""");
        }
        Assert.Equal(5u, Get(1, 5));
    }

    [Fact]
    public async Task Island_random_quests_keep_cost_slot_separate_and_upgrade_uses_next_price()
    {
        var a = new CaptureTasks();
        const string map = """{"nMapId":326}""";
        Set(128, 10001, 326);
        Set(128, 10008, 1);
        Set(163, 112, 3);
        await Call(a, "VirCaptureTask_DoCheckCostTask", map);
        Assert.Equal(9000u, Get(163, 10));
        Assert.NotNull((await Call(a, "VirCaptureTask_DoRandom", map))["sError"]);
        Set(128, 10008, 2);
        await Call(a, "VirCaptureTask_DoRandom", map);
        Assert.Equal(8210u, Get(163, 11));
        await Call(a, "VirCaptureTask_DoGiveUp", """{"nMapId":326,"nMissionId":8210}""");
        Assert.Equal(0u, Get(163, 11));
        Assert.Equal(9000u, Get(163, 10));
        Set(161, 10031, 1);
        Set(161, 10036, 1);
        Set(1, 111, 432);
        await Call(new CaptureBusiness(), "VirCaptureBuild_UpgradeAttribute", """{"nId":1,"nAttrIndx":1}""");
        Assert.Equal(0u, Get(1, 111));
        Assert.Equal(2u, Get(161, 10036));
    }

    [Fact]
    public void Fishing_counts_only_eligible_maps_for_capture_and_island_tasks()
    {
        Set(128, 1, 1);
        Set(163, 2120, 3);
        var sync = new MikuSB.Proto.NtfSyncPlayer();
        ExplorationLogin.OnFishing(player, sync, 90000);
        ExplorationLogin.OnFishing(player, sync, 5810);
        Assert.Equal(2u, Get(133, 5));
        Assert.Equal(0u, Get(133, 351));
        Assert.Equal(0u, Get(163, 2121));
        ExplorationLogin.OnFishing(player, sync, 326);
        Assert.Equal(4u, Get(133, 5));
        Assert.Equal(2u, Get(133, 351));
        Assert.Equal(2u, Get(163, 2121));
    }
}
