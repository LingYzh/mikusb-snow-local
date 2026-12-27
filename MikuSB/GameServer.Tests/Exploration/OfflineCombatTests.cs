using System.Text.Json.Nodes;
using MikuSB.Database;
using MikuSB.Database.Player;
using SqlSugar;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Activity;
using MikuSB.Proto;
using MikuSB.GameServer.Server.CallGS.Handlers.AlienDefense;
using MikuSB.GameServer.Server.CallGS.Handlers.DarkZone;
using MikuSB.GameServer.Server.CallGS.Handlers.Defend;
using MikuSB.GameServer.Server.CallGS.Handlers.Element;
using MikuSB.GameServer.Server.CallGS.Handlers.FarmWar;
using MikuSB.GameServer.Server.CallGS.Handlers.Repression;
using MikuSB.GameServer.Server.CallGS.Handlers.VirCapture;
using Xunit;

namespace MikuSB.GameServer.Tests.Exploration;

public sealed partial class ExplorationTests
{
    static partial void OtherTables()
    {
        Table("challenge/defend/defend_act", """[{"ID":51,"StartTime":[202603010400],"LevelId":[71051]},{"ID":52,"StartTime":[202604150400],"EndTime":[202605120400],"LevelId":[71071,71072]}]""");
        Table("challenge/defend/level", """[{"LevelId":71071,"Diff":1,"Target":[1]},{"LevelId":71072,"Diff":2,"Target":[1]}]""");
        Table("challenge/defend/level_target", """[{"Id":1,"Type":1,"Param":1,"Award":[[4,3,2,1,5]]}]""");
        Table("challenge/defend/levelaward_list", """[{"ActID":52,"Index":1,"NeedExp":1000,"AwardList":[4,3,2,1,10]}]""");
        Table("dlc/Repression/opentime", """[{"AID":4,"OpenTime":[202406201000,202407110400]}]""");
        Table("dlc/Repression/chapter", """[{"AID":4,"ID":3,"Difficult":3,"Level":[5633,5645]}]""");
        Table("dlc/Repression/level", """[{"ID":5633,"Type":0,"Score":[500]},{"ID":5645,"Type":1,"TrailCard":[103107],"Score":[[4,[500000,150],[16000000,3350]],[3,[0.1,100],[0.3,850],[1,1650]]]}]""");
        Table("dlc/Repression/award", """[{"Ver":4,"Score":1000,"Award":[[4,3,2,1,2]]}]""");
        Table("dlc/AlienDefense/alienlist", """[{"Id":4,"StartTime":"[202602120400]","LevelList":[[],[],[6915]],"NormalMission":[20101]}]""");
        Table("dlc/AlienDefense/aliendefense_pal_main", """[{"SeasonID":4,"Id":1,"Pal_Type":1,"CombineID":51,"Skill":3800301,"ExtraPassive02":[3301],"ExtraPassive02Cost":{"53":100}},{"SeasonID":4,"Id":2,"Pal_Type":1,"CombineID":51},{"SeasonID":4,"Id":51,"Pal_Type":3}]""");
        Table("dlc/AlienDefense/aliendefense_girl", """[{"SeasonID":4,"Id":1,"SkillCondition1":[4,3]}]""");
        Table("dlc/AlienDefense/aliendefense_level", """[{"ID":6915,"LevelType":3,"Scorelimit":65535}]""");
        Table("dlc/AlienDefense/alienaward", """[{"SeasonID":4,"Index":31,"NeedScore":1000,"ScoreAward":[[4,3,2,1,4]]}]""");
        Table("dlc/element/activities", """[{"ID":1,"StartTime":"[202310131000]","Level":{"5":[4611]},"TicketDaily":4,"TicketMax":8,"DrawDaily":1,"DrawMax":13,"HarvestDaily":1,"HarvestReward":[[4,3,2,1,2]]}]""");
        Table("dlc/element/level", """[{"ID":4611,"PearlReward":[[4,3,2,1,3]]}]""");
        Table("dlc/element/draw", """[{"ID":13,"Probability":700}]""");
        Table("dlc/element/goods", """[{"ID":215,"Origin":1,"NeedCash":{"19":6,"20":6},"Goods":[4,3,2,1,4]}]""");
        Table("farmwar/farmwarout", """[{"ID":2,"StartTime":"[202601080400]","TaskID":[20101],"InitialVegSlot":3}]""");
        Table("farmwar/farmwarout_level", """[{"ID":8901,"Rewards":[[4,3,2,1,6]],"UnlockPlant":[10]},{"ID":8904,"Condition":{"1":8903}}]""");
        Table("farmwar/farmwarout_chapter", """[{"Schedule":2,"Level":[8901],"EndlessLevel":[8904]}]""");
        Table("farmwar/Level/FarmWarBuffFaction", """[{"FactionId":1},{"FactionId":2}]""");
        Table("farmwar/farmwarout_plant", """[{"Schedule":2,"ID":10}]""");
        Table("farmwar/farmwarout_item", """[{"Schedule":2,"ID":10}]""");
        Table("farmwar/farmwarout_develop", """[{"ID":21,"Schedule":2,"VegOrNot":2,"Node":[10133,10134]}]""");
        Table("farmwar/farmwarout_extreme", """[{"ID":6,"Schedule":2,"SkillID":[10146,10147]}]""");
        Table("farmwar/farmwarout_skill", """[{"ID":10133,"Schedule":2,"ActiveCos":5},{"ID":10134,"Schedule":2,"ActiveCos":5,"UnlockCondition":{"2":10133}},{"ID":10146,"Schedule":2,"ActiveCos":10},{"ID":10147,"Schedule":2,"ActiveCos":10}]""");
        Table("dlc/darkzone/activity/darkzone", """[{"ID":1,"Levels":[11,12]},{"ID":2,"Levels":[35]}]""");
        Table("dlc/darkzone/activity/level_common", """
            [
              {"LevelID":11,"LevelName":"owlevel_01","PointItem":[4,3,2,1],"PointMax":300,"ExchangeRate":[0.025,30],"SimpleRate":1000},
              {"LevelID":35,"LevelName":"dlc3_openworld","KeyItem":[5,24,2,1],"PointItem":[4,3,2,1],"PointMax":300,"ExchangeRate":[0.025,0],"SimpleRate":1000,"MaxDailyExp":600}
            ]
            """);
        Table("dlc/darkzone/activity/level_time", """[{"ID":3,"LevelID":11,"MapID":11},{"ID":2,"LevelID":35,"MapID":35}]""");
        Table("dlc/darkzone/activity/level_list", """[{"ID":2,"Level":1,"NeedExp":1000},{"ID":2,"Level":2,"NeedExp":1300,"AwardList":[[4,3,2,1,40]]}]""");
        Table("dlc/darkzone/activity/gain", """[{"ID":1,"LevelID":35,"Point":2,"Reward":[[4,3,2,1,5]]}]""");
        Table("dlc/darkzone/activity/mission", """[{"ID":1001,"Group":1,"ActId":2,"Type":3,"Param":[223],"CheckValue":1,"Rewards":[[4,1,9,1,1000]]},{"ID":3004,"ActId":2,"Group":2,"Type":11,"CheckValue":1,"Param":[410]},{"ID":1002,"ActId":2,"Group":2,"Type":7,"CheckValue":5},{"ID":1003,"ActId":2,"Group":2,"Type":5,"Param":[104],"CheckValue":1}]""");
        Table("dlc/darkzone/activity/mission_list", """[{"ActId":2,"Day":1,"List":[3004],"Count":1}]""");
        Table("dlc/darkzone/level", """[{"ID":410}]""");
        Table("dlc/darkzone/dlc3_openworld/points", """[{"Area":"BranchPoint","Id":2,"Name":"a","Pos":[0,1,2],"Rot":[0,0,0],"Type":1,"Index":301},{"Area":3,"Id":"b","Name":[1,2,3],"Pos":[0,0,0],"Rot":1,"Type":301}]""");
        Table("dlc/darkzone/interaction_define", """[{"Id":301,"Item":[[4,3,2,1,10],[4,1,9,1,180]]}]""");
        Table("dlc/darkzone/dlc3_openworld/points_extra", """[{"Id":1,"Drop":[[4,3,2,1,2]]}]""");
        Table("dlc/darkzone/dlc3_openworld/tasks", """[{"Id":101,"tbItem":[[4,3,2,1,3]]}]""");
        Table("dlc/darkzone/dlc3_openworld/patrol_npcs", """[{"Index":8,"GroupId":104},{"Index":9,"GroupId":104}]""");
        Table("dlc/darkzone/owlevel_01/points_extra", """[{"Id":2,"Drop":[[4,3,2,1,7]]}]""");
        Table("dlc/darkzone/owlevel_01/tasks", """[{"Id":101,"tbItem":[[4,3,2,1,9]]}]""");
        Table("dlc/vircapture/timelist", """[{"Id":1,"StartTime":"[202404181000]","BagLimit":200}]""");
        Table("dlc/vircapture/levellist", """[{"Level":1,"Exp":2000,"ExpUp":1.5,"Rewards":[[4,3,2,1,3]]},{"Level":2,"Exp":4000},{"Level":3,"Exp":6000},{"Level":10,"BlueRate":1000}]""");
        Table("dlc/vircapture/gachapool", """[{"Id":1,"StartTime":"[202405301000]","PoolFile":"pool01","Condition":{"20":10},"UnlockWeight":900,"LockWeight":100,"Cost":[5,25,2,6,1]}]""");
        Table("dlc/vircapture/pool/pool01", """[{"Id":1,"GDPL":[18,1,1,1],"Weight":100}]""");
        Table("dlc/vircapture/rikiawardlist", """[{"Id":1,"Point":1,"Rewards":[[4,3,2,1,10]]}]""");
        Table("item/templates/monster_card", """[{"Genre":18,"Detail":1,"Particular":1,"Level":1,"RikiId":1,"AttackRandomId":[1],"DefenseRandomId":[2],"HealthRandomId":[1],"SkillRandomId":[1],"ChipRandomId":[1]}]""");
        Table("dlc/vircapture/attributepool", """[{"Id":1,"AttributeList":{"1.1":20,"1":60,"0.9":20},"LevelList":[1,2,3]},{"Id":2,"AttributeList":{"1":100},"LevelList":[4]}]""");
        Table("dlc/vircapture/skillpool", """[{"Id":1,"RandomId1":{"1":100}}]""");
        Table("dlc/vircapture/chippool", """[{"Id":1,"RandomId1":{"4":100},"RandomId2":{"5":100}}]""");
        Table("dlc/vircapture/skilllist", """[{"Id":1,"Group":[1,2],"MutexID":1,"CostId":1,"MaxLevel":6}]""");
        Table("dlc/vircapture/palwild_01/region_info", """[{"Id":1,"PalType":0,"Rewards1":[18,1,1,1]},{"Id":521,"Rewards2":[[4,1,6,8,500],[4,3,2,1,2]]}]""");
        Table("dlc/vircapture/build/vircapturebuff", """[{"Id":301,"Buff_object":3,"Buff_effect":2,"Buff_value":{"5":500},"Buff_nub":2}]""");
        Table("dlc/vircapture/skillcost", """[{"Id":1,"Level1":[[5,25,2,2,50]]}]""");
    }

    [Fact]
    public async Task Defend_checkpoint_resume_invalidates_old_seed_and_updates_two_reward_masks()
    {
        var action = new DefendActions();
        var open = await Call(action, "DefendLogic_CheckOpenAct", "{}");
        Assert.Equal(52u, Get(10, 0));
        Assert.True(open["nBeginTime"]!.ToString() != "0");
        await Call(action, "DefendLogic_SelectDiff", """{"nDiffId":2}""");
        const string enter = """{"nID":52,"nDiff":2,"nTeamID":13}""";
        var seed = (await Call(action, "DefendLogic_EnterLevel", enter))["nSeed"];
        Assert.Equal(seed!.ToString(), (await Call(action, "DefendLogic_EnterLevel", enter))["nSeed"]!.ToString());
        Assert.Equal(1u, Get(10, 11));
        var save = $$$"""{"nID":52,"nDiff":2,"nSeed":{{{seed}}},"tbData":{"Wave":3,"PlayerHp":-1}}""";
        await Call(action, "DefendLogic_SaveFightData", save);
        Assert.Equal("3", new Expedition(player).Str(10, 1)!["Wave"]!.ToString());
        Assert.NotNull((await Call(action, "DefendLogic_SelectDiff", """{"nDiffId":1}"""))["sErr"]);
        var resumed = (await Call(action, "DefendLogic_EnterLevel", enter))["nSeed"];
        Assert.NotEqual(seed.ToString(), resumed!.ToString());
        Assert.NotNull((await Call(action, "DefendLogic_SaveFightData", save))["sErr"]);
        var finish = $$"""{"nID":52,"nDiff":2,"nSeed":{{resumed}},"nWave":12,"nScore":1100,"bSuccess":true}""";
        await Call(action, "DefendLogic_LevelSettlement", finish);
        Assert.NotNull((await Call(action, "DefendLogic_LevelSettlement", finish))["sErr"]);
        Assert.Null(new Expedition(player).Str(10, 1));
        Assert.Equal(1u, Get(10, 142));
        Assert.Equal(1u, Get(10, 11));
        Assert.Equal(1100u, Get(10, 5));
        // These cash claims now commit their receipt in the same transaction.
        using var db = new SqlSugarScope(new ConnectionConfig
        {
            ConnectionString = "Data Source=:memory:;Pooling=False;",
            DbType = DbType.Sqlite,
            IsAutoCloseConnection = false,
            ConfigureExternalServices = new ConfigureExternalServices { SerializeService = new CustomSerializeService() }
        });
        db.CodeFirst.InitTables<PlayerGameData>();
        db.Insertable(player.Data).ExecuteCommand();
        var previous = DatabaseHelper.sqlSugarScope;
        try
        {
            DatabaseHelper.sqlSugarScope = db;
            for (var i = 0; i < 2; ++i)
            {
                await Call(action, "DefendLogic_GetLevelAward", """{"tbIdList":[1,1]}""");
                await Call(action, "DefendLogic_GetReward", """{"nID":52,"nDiff":2,"bAll":true}""");
            }
            var saved = db.Queryable<PlayerGameData>().Single(row => row.Uid == player.Uid);
            Assert.Equal(15u, saved.Attrs.Single(a => a.Gid == 1 && a.Sid == 5).Val);
        }
        finally { DatabaseHelper.sqlSugarScope = previous; }
        Assert.Equal(2u, Get(10, 20));
        Assert.Equal(2u, Get(10, 3));
        Assert.Equal(15u, Get(1, 5));
    }

    [Fact]
    public async Task Repression_commits_boss_score_on_selection_preserves_award_mask_after_reset()
    {
        var action = new RepressionActions();
        await Call(action, "Repression_Chapter_FirstEnter", "{}");
        await Call(action, "Repression_Chapter_Difficult_Select", """{"nDiff":3}""");
        Assert.Equal(4u, Get(31, 6));
        Assert.Equal(3u, Get(31, 551));
        await Call(action, "Repression_Chapter_EnterLevel", """{"nID":5633,"nTeamID":1}""");
        await Call(action, "Repression_Chapter_LevelFail", """{"nID":5633}""");
        Assert.Equal(0u, Get(22, 5633));
        var seed = (await Call(action, "Repression_Chapter_EnterLevel", """{"nID":5633,"nTeamID":1}"""))["nSeed"];
        await Call(action, "Repression_Chapter_LevelSettlement", $$"""{"nID":5633,"nChapterID":3,"nSeed":{{seed}}}""");
        Assert.Equal(500u, Get(31, 3));
        await Call(action, "Repression_ChangeFormation", """{"tbFormation":[[103107,true],[],[]],"nID":5645}""");
        Assert.Equal(103107u, Get(31, 13));
        seed = (await Call(action, "Repression_Chapter_EnterLevel", """{"nID":5645,"nTeamID":1}"""))["nSeed"];
        await Call(action, "Repression_Chapter_LevelSettlement",
            $$"""{"nID":5645,"nChapterID":3,"tbHP":{"a":0.3},"nTotalDamage":500000,"nSeed":{{seed}}}""");
        Assert.Equal(1000u, Get(31, 12));
        Assert.Equal(0u, Get(31, 122));
        await Call(action, "Repression_Chapter_LevelScoreSelect", """{"nType":true}""");
        Assert.Equal(1000u, Get(31, 122));
        Assert.Equal(1500u, Get(31, 3));
        Assert.Equal(103107u, Get(31, 530));
        Assert.Single((await Call(action, "Repression_Chapter_STAR_AWARD", "[1,1]")).AsArray());
        await Call(action, "Repression_Chapter_ResetLevel", """{"nLevelID":5645,"nChapterID":3,"nDifficult":3}""");
        Assert.Equal(500u, Get(31, 3));
        Assert.Equal(0u, Get(31, 530));
        Assert.Equal(2u, Get(31, 2));
        Assert.Equal(2u, Get(1, 5));
    }

    [Fact]
    public async Task Alien_roster_skill_currency_and_survival_progress_sync_once()
    {
        var a = new AlienDefenseActions();
        await Call(a, "AlienDefense_CheckOpenAct", "{}");
        Assert.Equal(3u, Get(143, 252));
        await Call(a, "AlienDefense_SetPalFlag", """[{"nIdx":1,"nType":1}]""");
        Assert.Equal(1u, Get(143, 252));
        Set(1, 107, 100);
        await Call(a, "AlienDefense_SaveFightPal", """{"tbPalIdx":[1,0]}""");
        await Call(a, "AlienDefense_SaveFightGirl", """{"nGirlId":1}""");
        await Call(a, "AlienDefense_UpgradeSkill", """{"nPalIdx":1,"nSkillIdx":1}""");
        Assert.Equal(0u, Get(1, 107));
        Assert.Equal(1u, Get(143, 302));
        await Call(a, "AlienDefense_EnterLevel", """{"nID":6915}""");
        await Call(a, "AlienDefense_LevelFail", "{}");
        var seed = (await Call(a, "AlienDefense_EnterLevel", """{"nID":6915}"""))["nSeed"];
        var req = $$"""{"nID":6915,"nScore":71000,"nWave":30,"nGirlSkillNum":3,"tbKillInfo":{"3800301":25},"nSeed":{{seed}}}""";
        await Call(a, "AlienDefense_LevelSettlement", req);
        Assert.NotNull((await Call(a, "AlienDefense_LevelSettlement", req))["sErr"]);
        Assert.Equal(65535u, Get(143, 2));
        Assert.Equal(25u, Get(143, 51));
        Assert.Equal(15u, Get(143, 552));
        Set(7, 20101, 2);
        for (var i = 0; i < 2; i++)
        {
            await Call(a, "AlienDefense_GetScoreAward", """{"nIdx":-1}""");
            await Call(a, "AlienDefense_GetQuestAward", """{"tbIdList":[20101,20101]}""");
        }
        Assert.Equal(2u, Get(143, 4));
        Assert.Equal(9u, Get(1, 5));
    }

    [Fact]
    public async Task Element_daily_tickets_harvest_lottery_and_shop_enforce_balances()
    {
        var a = new ElementActions();
        await Call(a, "ElementLogic_CheckOpenAct", "{}");
        await Call(a, "ElementLogic_CheckOpenAct", "{}");
        Assert.Equal(4u, Get(1, 47));
        const string req = """{"nID":4611,"nTeamID":1}""";
        await Call(a, "ElementLogic_EnterLevel", req);
        await Call(a, "ElementLogic_LevelFail", req);
        Assert.Equal(4u, Get(1, 47));
        var seed = (await Call(a, "ElementLogic_EnterLevel", req))["nSeed"];
        await Call(a, "ElementLogic_LevelSettlement", $$"""{"nID":4611,"nSeed":{{seed}}}""");
        Assert.Equal(3u, Get(1, 47));
        Assert.Equal(1u, Get(22, 4611));
        Assert.Equal(13u, (await Call(a, "ElementLogic_LotteryDraw", "{}"))["nDrawID"]!.GetValue<uint>());
        Assert.NotNull((await Call(a, "ElementLogic_LotteryDraw", "{}"))["sErr"]);
        await Call(a, "ElementLogic_Harvest", "{}");
        Assert.NotNull((await Call(a, "ElementLogic_Harvest", "{}"))["sErr"]);
        Set(1, 39, 6);
        const string goods = """{"nGoodsID":215}""";
        Assert.NotNull((await Call(a, "ElementLogic_BuyGoods", goods))["sErr"]);
        Assert.Equal(6u, Get(1, 39));
        Set(1, 41, 6);
        await Call(a, "ElementLogic_BuyGoods", goods);
        Assert.Equal(0u, Get(1, 39));
        Assert.Equal(0u, Get(1, 41));
        Assert.Equal(9u, Get(1, 5));
    }

    [Fact]
    public async Task Farm_growth_refunds_switches_and_records_first_clear_with_health_and_wave()
    {
        var a = new FarmWarActions();
        await Call(a, "FarmWarLogic_CheckActOpen", "{}");
        Set(1, 109, 30);
        const string first = """{"nId":21,"nSkillId":10133}""", second = """{"nId":21,"nSkillId":10134}""";
        const string extreme = """{"nId":6,"nSkillId":10146}""", switched = """{"nId":6,"nSkillId":10147}""";
        Assert.NotNull((await Call(a, "FarmWarLogic_ActiveGrowNode", second))["sErr"]);
        await Call(a, "FarmWarLogic_ActiveGrowNode", first);
        await Call(a, "FarmWarLogic_ActiveGrowNode", second);
        Assert.NotNull((await Call(a, "FarmWarLogic_ResetGrowNode", first))["sErr"]);
        await Call(a, "FarmWarLogic_ResetGrowNode", second);
        await Call(a, "FarmWarLogic_ResetGrow", """{"nId":2,"nType":2}""");
        Assert.Equal(30u, Get(1, 109));
        await Call(a, "FarmWarLogic_ActiveLimitGrowNode", extreme);
        await Call(a, "FarmWarLogic_SwitchLimitGrowNode", extreme);
        Assert.Equal(1u, Get(165, 10147));
        Assert.Equal(20u, Get(1, 109));
        await Call(a, "FarmWarLogic_ResetLimitGrowNode", switched);
        await Call(a, "FarmWarLogic_ActiveLimitGrowNode", extreme);
        await Call(a, "FarmWarLogic_ResetLimitGrow", """{"nId":2}""");
        Assert.Equal(30u, Get(1, 109));
        await Call(a, "FarmWarLogic_UpdateFormation", """{"nLevelId":8901,"tbTeam":[[10],[10]]}""");
        Assert.Equal("[[10],[10]]", new Expedition(player).Str(104, 8901)!.ToJsonString());
        const string enter = """{"nID":8901,"nTeamID":1}""";
        await Call(a, "FarmWarLogic_EnterLevel", enter);
        await Call(a, "FarmWarLogic_LevelFail", enter);
        Assert.Equal(0u, Get(22, 8901));
        Set(7, 20101, 2);
        for (var i = 0; i < 2; i++)
        {
            var seed = (await Call(a, "FarmWarLogic_EnterLevel", enter))["nSeed"];
            var req = $$"""{"nID":8901,"W":3,"H":90,"nSeed":{{seed}}}""";
            await Call(a, "FarmWarLogic_LevelSettlement", req);
            Assert.NotNull((await Call(a, "FarmWarLogic_LevelSettlement", req))["sErr"]);
            await Call(a, "FarmWarLogic_GetQuestAward", """{"tbIdList":[20101]}""");
        }
        Assert.Equal(2u, Get(22, 8901));
        Assert.Equal(90u | 3u << 12, Get(21, 8901));
        Assert.Equal(11u, Get(1, 5));
    }

    [Theory]
    [InlineData(35u, 39u, 0u)]
    [InlineData(35u, 40u, 1u)]
    [InlineData(35u, 999u, 24u)]
    [InlineData(35u, 1000u, 25u)]
    [InlineData(35u, 1040u, 26u)]
    [InlineData(35u, 11999u, 299u)]
    [InlineData(35u, 12000u, 300u)]
    [InlineData(35u, 12040u, 300u)]
    [InlineData(11u, 1000u, 30u)]
    [InlineData(11u, 2040u, 61u)]
    public async Task DarkZone_terrace_counts_full_batches_once_and_honors_a_separate_batch_price(
        uint level, uint samples, uint expected)
    {
        var action = new DarkZoneActions();
        var map = $$"""{"nLevelID":{{level}}}""";
        await Call(action, "DarkZone_EnterLevel", map);
        var save = $$"""{"nLevelID":{{level}},"tbData":[{{Get(16, 2)}},[],[],[],{},{},[],0,0,{{samples}},0]}""";
        Assert.Null((await Call(action, "DarkZone_SaveFightData", save))["sErr"]);
        var result = await Call(action, "DarkZone_ExchangeData", map);
        if (expected == 0)
            Assert.NotNull(result["sErr"]);
        else
            Assert.Equal(expected, result["tbReward"].At(0).At(4).U());

        // An old pre-exchange snapshot cannot restore the spent samples.
        await Call(action, "DarkZone_SaveFightData", save);
        Assert.NotNull((await Call(action, "DarkZone_ExchangeData", map))["sErr"]);
        var saved = new Expedition(player).Str(16, 2);
        Assert.Equal(expected, saved.At(7).U());
        Assert.Equal(expected, saved.At(8).U());
        Assert.Equal(expected == 0 ? samples : 0u, saved.At(9).U());
        Assert.Equal(expected, Get(1, 5));
    }

    [Fact]
    public async Task DarkZone_resume_and_replay_do_not_duplicate_points_samples_missions_or_keys()
    {
        var a = new DarkZoneActions();
        const string map = """{"nLevelID":35}""";
        await Call(a, "DarkZone_CheckOpenAct", "{}");
        await Call(a, "DarkZone_EnterLevel", map);
        await Call(a, "DarkZone_RefreshMission", "{}");
        Assert.Equal(3004u, Get(16, 14));
        await Call(a, "DarkZone_EnterMiniLevel", """{"nLevelID":410}""");
        await Call(a, "DarkZone_CompleteMission", """{"nId":3004,"nMiniLevelId":410}""");
        Assert.Equal(2u, Get(98, 3004));
        await Call(a, "DarkZone_TrackingMission", """{"nId":1001}""");
        Assert.Equal(1001u, Get(16, 12));
        await Call(a, "DarkZone_CompleteMission", """{"nId":1001,"nNpcId":223}""");
        await Call(a, "DarkZone_GetMissionAward", """{"nId":1001}""");
        Assert.NotNull((await Call(a, "DarkZone_GetMissionAward", """{"nId":1001}"""))["sErr"]);
        Assert.Equal(2u, Get(16, 7));
        Assert.Equal(0u, Get(16, 12));
        await Call(a, "DarkZone_GetLevelAward", """{"tbIdList":[2,2]}""");
        var key = await player.InventoryManager.AddSuppliesItem(new SuppliesExcel { Genre=5, Detail=24, Particular=2, Level=1 }, 1, false);
        await Call(a, "DarkZone_ExchangeKey", """{"nLevelID":35,"nNum":1}""");
        Assert.Equal(0u, key!.ItemCount);
        const string save = """{"nLevelID":35,"tbData":[131107,[],[1],[101],{},{},[],0,0,80,3]}""";
        await Call(a, "DarkZone_SaveFightData", save);
        await Call(a, "DarkZone_LeaveLevel", map);
        await Call(a, "DarkZone_EnterLevel", map);
        await Call(a, "DarkZone_SaveFightData", save);
        Assert.Equal(45u, Get(1, 5));
        await Call(a, "DarkZone_ExchangeData", map);
        await Call(a, "DarkZone_SaveFightData", save);
        Assert.NotNull((await Call(a, "DarkZone_ExchangeData", map))["sErr"]);
        for (var i = 0; i < 2; i++)
            await Call(a, "DarkZone_GetGainReward", """{"nLevelID":35,"dataId":2,"nGainId":1}""");
        Assert.Equal(52u, Get(1, 5));
        await Call(a, "DarkZone_EndExplore", map);
        Assert.Equal(0u, Get(16, 2));
        Assert.Equal("2", new Expedition(player).Str(16, 2)![8]!.ToString());
    }

    [Fact]
    public async Task Capture_draw_spends_item_initializes_eighteen_slots_and_keeps_upgraded_affixes_on_login()
    {
        var template = new MonsterCardExcel { Genre=18, Detail=1, Particular=1, Level=1, RikiId=1, Color=3 };
        template.Loaded();
        try
        {
            var a = new CaptureCollection();
            Set(128, 3, 10);
            ExplorationLogin.Initialize(player);
            Assert.NotNull((await Call(a, "VirCapture_GachaMonster", """{"bTen":false}"""))["sErr"]);
            await player.InventoryManager.AddSuppliesItem(new SuppliesExcel { Genre=5, Detail=25, Particular=2, Level=6 }, 1, false);
            await Call(a, "VirCapture_GachaMonster", """{"bTen":false}""");
            var card = Assert.Single(player.InventoryManager.InventoryData.Items.Values);
            Assert.Equal(18, card.MonsterAffixes!.Count);
            Assert.Equal(1u, card.MonsterAffixes[6]);
            Assert.Equal(4u, card.MonsterAffixes[12]);
            await Call(a, "VirCapture_SetLock", $$"""{"MonsterId":{{card.UniqueId}},"bLock":true}""");
            Assert.True(card.Flag.HasFlag(ItemFlagEnum.FLAG_LOCK));
            await player.InventoryManager.AddSuppliesItem(new SuppliesExcel { Genre=5, Detail=25, Particular=2, Level=2 }, 50, false);
            await Call(a, "VirCapture_UpgradeLevel", $$"""{"nId":{{card.UniqueId}},"nSkillId":1}""");
            ExplorationLogin.Initialize(player);
            Assert.Equal(2u, card.MonsterAffixes[7]);
            await Call(a, "VirCapture_ChangeBagRedFlag", """{"bFlag":false}""");
            Assert.Equal(0u, Get(128, 4));
            await Call(a, "VirCapture_SwitchDayNight", """{"nMapId":5810}""");
            Assert.True(Get(128, 10008) > 0);
            for (var i = 0; i < 2; i++)
                await Call(a, "VirCapture_GetRikiAward", """{"nId":1,"tbIdList":[1,1]}""");
            Assert.Equal(10u, Get(1, 5));
        }
        finally { GameData.MonsterCardData.Remove(template.TemplateId); }
    }

    [Fact]
    public async Task Encounter_rewards_are_bound_to_seed_and_point_and_level_awards_are_grouped()
    {
        var monster = new MonsterCardExcel { Genre=18, Detail=1, Particular=1, Level=1, RikiId=1, Color=3, Exp=1000 };
        var map = new VirCaptureCaptureRegionExcel { Id=5810, MapId=5810, LevelRegionName="palwild_01" };
        monster.Loaded();
        map.Loaded();
        try
        {
            ExplorationLogin.Initialize(player);
            var seed = new Expedition(player).Begin(201, new ExploreRun { Level = 5810 })["nSeed"];
            var capture = $$"""{"nLevelID":5810,"nRegionId":1,"nSeed":{{seed}}}""";
            var fight = $$"""{"nLevelID":5810,"nRegionId":521,"nSeed":{{seed}}}""";
            var a = new VirCaptureLevel_SaveCapture();
            Assert.NotNull((await Call(a, "VirCaptureLevel_SaveCapture", capture))["nAddItemId"]);
            Assert.NotNull((await Call(a, "VirCaptureLevel_SaveCapture", capture))["sErr"]);
            Assert.Equal(1500u, Get(128, 2));
            var b = new VirCaptureLevel_SaveFightData();
            Assert.Single((await Call(b, "VirCaptureLevel_SaveFightData", fight))["tbRewards"]!.AsArray());
            Assert.Empty((await Call(b, "VirCaptureLevel_SaveFightData", fight))["tbRewards"]!.AsArray());
            Assert.Equal(2u, Get(128, 3));
            Assert.Equal(250u, Get(128, 2));
            Assert.Equal(2250u, Get(128, 8));
            Assert.Single(player.InventoryManager.InventoryData.Items);
            var levels = new VirCapture_GetLevelAward();
            const string req = """{"nId":1,"tbIdList":[1,1]}""";
            var reward = await Call(levels, "VirCapture_GetLevelAward", req);
            Assert.Single(Assert.Single(reward["tbAwardList"]!.AsArray())!.AsArray());
            Assert.Empty((await Call(levels, "VirCapture_GetLevelAward", req))["tbAwardList"]!.AsArray());
            Assert.Equal(5u, Get(1, 5));
            Assert.Equal(1u, Get(128, 13));
            var day = OfflineActivityState.SignDayNow();
            OfflineState.Write(player, 204, new { Day = day - 1, Trial = Get(128, 6) });
            Assert.True(ExplorationLogin.RefreshDay(player, new NtfSyncPlayer()));
            Assert.Equal(0u, Get(128, 8));
            Assert.Equal(0u, Get(128, 13));
            Assert.Equal(250u, Get(128, 2));
            Assert.False(ExplorationLogin.RefreshDay(player, new NtfSyncPlayer()));
        }
        finally
        {
            GameData.MonsterCardData.Remove(monster.TemplateId);
            GameData.VirCaptureCaptureRegionData.Remove(map.Id);
        }
    }

    [Fact]
    public async Task Island_effect_counts_operations_and_expires_after_two_uses()
    {
        Set(128, 10001, 326);
        Set(128, 10008, 1);
        Set(161, 10031, 1);
        Set(161, 1011, 301);
        var a = new CaptureBusiness();
        const string req = """{"nMapId":326}""";
        await Call(a, "VirCaptureBuild_OperateBuilding", req);
        Assert.Equal(301u | 1u << 16, Get(161, 1011));
        Assert.Equal(441u, Get(1, 111));
        await Call(a, "VirCaptureBuild_OperateBuilding", req);
        Assert.Equal(0u, Get(161, 1011));
        await Call(a, "VirCaptureBuild_OperateBuilding", req);
        Assert.Equal(1302u, Get(1, 111));
    }

    [Fact]
    public async Task DarkZone_normal_and_shifted_point_rows_credit_once_even_after_map_reset()
    {
        var a = new DarkZoneActions();
        const string map = """{"nLevelID":35}""";
        const string save = """{"nLevelID":35,"tbData":[131107,[],[6],[],{},{},[],0,0,0,0]}""";
        for (var round = 0; round < 2; round++)
        {
            await Call(a, "DarkZone_EnterLevel", map);
            await Call(a, "DarkZone_SaveFightData", save);
            await Call(a, "DarkZone_EndExplore", map);
        }
        Assert.Equal(360u, Get(16, 6));
        Assert.Equal(20u, Get(1, 5));
    }
}
