using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Character;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Player;
using MikuSB.Util;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace MikuSB.GameServer.Tests.Activity;

[CollectionDefinition("Offline progress", DisableParallelization = true)]
public sealed class OfflineProgressCollection : ICollectionFixture<OfflineProgressData>;

// The game builds its indexes once per process. Supply a small independent resource set before first use.
public sealed class OfflineProgressData : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("MikuSB-quests-");
    private readonly string originalPath = ConfigManager.Config.Path.ResourcePath;
    private int nextUid = 800_000;

    public OfflineProgressData()
    {
        ConfigManager.Config.Path.ResourcePath = root.FullName;
        Exploration.ExplorationTests.WriteTables();
        Write("cash/cash.json", """
            [{"ID":10,"GDPL":"4,1,6,2"},{"ID":11,"GDPL":"4,1,6,3"},
             {"ID":2,"GDPL":"4,3,2,1"},{"ID":3,"GDPL":"4,3,1,1"},
             {"ID":20,"GDPL":"4,1,60000,2"},{"ID":21,"GDPL":"4,1,60000,2"}]
            """);
        Write("item/skill/nodecondition.json", """
            [{"ID":9971,
              "Node1Condition":{"1":10,"2":0},"Node1Cost":[[5,9,1,2,3]],"Node1Refund":[[5,9,2,2,3]],
              "Node2Condition":{"1":20,"2":1},"Node2Cost":[[5,9,1,2,4]],"Node2Refund":[[5,9,2,2,4]]}]
            """);
        Write("achievement/activity_quest.json", """
            [
              {"ID":12001,"Type":11,"CheckValue":1},
              {"ID":12002,"Type":120,"CheckValue":1},
              {"ID":12003,"Type":125,"CheckValue":1},
              {"ID":12004,"Type":68,"CheckValue":1},
              {"ID":12005,"Type":4,"CheckValue":10000,"Param":[3]},
              {"ID":12007,"Type":195,"CheckValue":1},
              {"ID":12008,"Type":78,"CheckValue":1,"Param":[4,4,1,1]},
              {"ID":12009,"Type":8,"CheckValue":1},
              {"ID":12010,"Type":60,"CheckValue":1,"Param":[2]},
              {"ID":12101,"Type":4,"CheckValue":150,"Param":[4]},
              {"ID":12102,"Type":146,"CheckValue":1,"Param":[1]},
              {"ID":12103,"Type":52,"CheckValue":1},
              {"ID":206,"Type":122,"CheckValue":1},
              {"ID":1401,"Type":123,"CheckValue":3},
              {"ID":1402,"Type":117,"CheckValue":5},
              {"ID":1404,"Type":121,"CheckValue":1,"Param":[10]},
              {"ID":1407,"Type":117,"CheckValue":10},
              {"ID":1408,"Type":118,"CheckValue":1},
              {"ID":1409,"Type":119,"CheckValue":1},
              {"ID":1414,"Type":121,"CheckValue":3,"Param":[10]},
              {"ID":1415,"Type":124,"CheckValue":4},
              {"ID":1701,"Type":137,"CheckValue":1},
              {"ID":1702,"Type":138,"CheckValue":1},
              {"ID":20702,"Type":335,"CheckValue":1,"Param":[1]},
              {"ID":19016,"Type":2,"CheckValue":1,"Param":[3531],"Rewards":[[4,3,1,1,5000],[5,6,2,1,1]]},
              {"ID":20206,"Type":285,"CheckValue":1,"Param":[3],"Rewards":[[4,3,1,1,5000]]},
              {"ID":20703,"Type":336,"CheckValue":1,"Param":[1],"Rewards":[[4,3,2,1,3]]},
              {"ID":20101,"Type":264,"CheckValue":1,"Param":[5],"Rewards":[[4,3,2,1,5]]},
              {"ID":20108,"Type":269,"CheckValue":1,"Rewards":[[4,3,2,1,2]]},
              {"ID":20114,"Type":270,"CheckValue":2,"Rewards":[[4,3,2,1,4]]},
              {"ID":24001,"Type":388,"CheckValue":1,"Param":[1,5],"Rewards":[[4,3,2,1,1]]},
              {"ID":24016,"Type":394,"CheckValue":20,"Rewards":[[4,3,2,1,3]]},
              {"ID":9601,"Type":158,"CheckValue":1,"Param":[1,1],"Rewards":[[4,3,2,1,6]]},
              {"ID":9602,"Type":158,"CheckValue":1,"Param":[1,2],"Rewards":[[4,3,2,1,7]]},
              {"ID":5001,"Type":11,"CheckValue":1,"Rewards":[[4,1,4,1,200]]},
              {"ID":6001,"Type":11,"CheckValue":2,"Rewards":[[4,1,4,2,800]]},
              {"ID":7001,"Type":118,"CheckValue":1,"Rewards":[[4,1,4,3,1000]]},
              {"ID":1509,"Type":120,"CheckValue":2}
            ]
            """);
        Write("activity/seven_day/seven_day_achievements.json", """[{"ActId":5,"DayId":1,"AchieveId":[206]}]""");
        Write("activity/seven_day/seven_day_awards.json", "[]");
        Write("player/levels.json", """[{"Level":1,"MaxExp":100},{"Level":2,"MaxExp":200}]""");
        Write("daily/daily.json", """[{"ID":1,"Chapter":[1]}]""");
        Write("daily/daily_chapter.json", """[{"ID":1,"Level":[211]}]""");
        new ChapterMainExcel { ID = 25, Difficult = 1, Level = [10121] }.Loaded();
        JsonConvert.DeserializeObject<ChapterMainExcel>("""
            {"ID":1,"Difficult":1,"Level":[10101,10102],
             "StarAward":{"3":[[4,3,2,1,20]],"1":[[4,3,2,1,10]],"6":[[4,3,2,1,30]]}}
            """)!.Loaded();
        JsonConvert.DeserializeObject<ChapterLevelExcel>("""{"ID":10101,"StarCondition":[[1],[2],[3]]}""")!.Loaded();
        JsonConvert.DeserializeObject<ChapterLevelExcel>("""{"ID":10102,"StarCondition":"{{9},{4,1,test},{1,360}}"}""")!.Loaded();
        new ChapterLevelExcel { ID = 10121 }.Loaded();
        new CardProLevelExcel
        {
            GDPL = [1, 1, 1, 1], Award1 = [[4,3,2,1,10]], Award2 = [[4,3,2,1,20]], Award3 = [[4,3,2,1,30]]
        }.Loaded();
        foreach (var category in new[] { 6, 7 })
            JsonConvert.DeserializeObject<DailyCategoryExcel>($$"""{"ID":{{category}},"Guarantee":100}""")!.Loaded();
        foreach (var suit in new uint[] { 13, 14, 28 })
        {
            DailySuitExcel row = suit == 28 ? new DlcDailySuitExcel() : new DailySuitExcel();
            row.SuitId = suit;
            row.Loaded();
            new SupportCardExcel { Genre = 3, Detail = 1, Particular = suit, Level = 1 }.Loaded();
        }
        JsonConvert.DeserializeObject<DailyLevelExcel>("""{"ID":256,"Type":6,"Guarantee":20}""")!.Loaded();
        JsonConvert.DeserializeObject<DailyLevelExcel>("""{"ID":257,"Type":7,"Guarantee":20}""")!.Loaded();
        JsonConvert.DeserializeObject<DailyLevelExcel>("""
            {"ID":211,"Type":1,"ShowAward":[[4,3,1,1,20]],"ShowFirstAward":[[4,3,2,1,5]]}
            """)!.Loaded();
        JsonConvert.DeserializeObject<DailyLevelExcel>("""
            {"ID":212,"Type":1,"ConsumeVigor":[4,6],"ShowAward":[[4,3,1,1,10]]}
            """)!.Loaded();
        JsonConvert.DeserializeObject<RoleLevelExcel>("""{"ID":40525,"Type":0,"Consume":2,"Num":2}""")!.Loaded();
        new ActivityExcel
        {
            Id = 96, Class = "daily_mission",
            CustomData1 = JArray.Parse("[[12001,12002,12003,12004,12005,12007,12008,12009,12010],[12101,12102,12103]]"),
            CustomData = JArray.Parse("[[4,3,2,1,20],[4,3,1,1,2000]]")
        }.Loaded();
        new ActivityExcel
        {
            Id = 170, Class = "extra_mission",
            CustomData1 = JArray.Parse("[12002,12003,12004,12005,12007,12008,12009]")
        }.Loaded();
        new ActivityExcel { Id = 26, Class = "activity_quest_return", Normal = JArray.Parse("[1509]") }.Loaded();
        new ActivityExcel { Id = 23, Class = "activity_quest", Normal = JArray.Parse("[1401,1402,1404,1407,1408,1409,1414,1415,20702,20703]") }.Loaded();
        new ActivityExcel { Id = 39, Class = "activity_quest", Normal = JArray.Parse("[1701,1702]") }.Loaded();
        new GachaTryExcel { ActId = 12, TryGirl = [5, 5] }.Loaded();
        new GachaTryGirlExcel { Id = 5, LevelId = 5004, Reward = [[4, 3, 2, 1, 15]] }.Loaded();
        foreach (var row in JsonConvert.DeserializeObject<DailyAchievementExcel[]>("""
            [
              {"ID":101,"Group":1,"Type":14,"CheckValue":1,"AchievementPoint":10},
              {"ID":102,"Group":1,"Type":14,"CheckValue":5,"AchievementPoint":20},
              {"ID":106,"Group":1,"Type":4,"Param":[4],"CheckValue":60,"AchievementPoint":10},
              {"ID":111,"Group":1,"Type":120,"CheckValue":1,"AchievementPoint":10},
              {"ID":201,"Group":2,"Type":14,"CheckValue":1,"AchievementPoint":100},
              {"ID":203,"Group":2,"Type":130,"CheckValue":1,"Param":[15],"ResetDay":[2],"Rewards":[[4,3,1,1,5]]},
              {"ID":225,"Group":2,"Type":40,"CheckValue":1,"Rewards":[[4,3,1,1,10]]},
              {"ID":219,"Group":2,"Type":65,"CheckValue":1200,"Param":[1200],"Rewards":[[4,3,1,1,20]]},
              {"ID":20101,"Group":3,"Type":1,"CheckValue":2,"Rewards":[[4,3,1,1,5]]},
              {"ID":20102,"Group":3,"Type":1,"CheckValue":3,"PreID":20101,"Rewards":[[4,3,1,1,10]]},
              {"ID":20103,"Group":3,"Type":1,"CheckValue":3,"EndTime":"[202301010400]","Rewards":[[4,3,1,1,10]]},
              {"ID":10101,"Group":5,"ChapterGroup":1,"Type":"","Rewards":[[4,3,1,1,25]]},
              {"ID":10102,"Group":4,"ChapterGroup":1,"Type":350,"Param":[1,[11424]],"Rewards":[[4,3,1,1,5]]},
              {"ID":10103,"Group":4,"ChapterGroup":1,"Type":1,"CheckValue":3,"Rewards":[[4,3,1,1,10]]},
              {"ID":10201,"Group":5,"ChapterGroup":2,"Type":"","Rewards":[[4,3,1,1,15]]},
              {"ID":10202,"Group":4,"ChapterGroup":2,"Type":74,"Param":[-1,-1],"Rewards":[[4,3,1,1,5]]}
            ]
            """)!)
            row.Loaded();
        new DailyPointRewardExcel { Group = 1, AchievementPoint = 40, Rewards = [[4, 3, 2, 1, 5]] }.Loaded();
        var first = new DailyPointRewardExcel { Group = 1, AchievementPoint = 20, Rewards = [[4, 3, 3, 1, 40]] };
        first.Loaded();
        first.Finalized();
        foreach (var (id, type) in new[] { (1u, "silver_box"), (2u, "gold_box"), (3u, "playerexp_box") })
            new OtherItemExcel { Genre = 4, Detail = 3, Particular = id, Level = 1, LuaType = type, Param1Raw = 1 }.Loaded();
        LoadHouse();
        LoadLeisure();
        LoadPuzzle();
        LoadShop();
        Write("item/exchange.json", """[{"G":5,"D":21,"P":1,"L":4,"Cash":[2,160]}]""");
        Write("item/item_convert/synthesis.json",
            """[{"GDPL":[5,5,1,2],"item_expend":[5,5,1,1,3],"cash_expend":[3,0],"max_index":50}]""");
        Write("item/item_convert/decomposition.json",
            """[{"GDPL":[5,5,1,2],"item_reward":[5,5,1,1,2],"cash_expend":[3,0],"max_index":50}]""");
        Write("cash/vigor_exchange.json", """[{"Times":1,"Cost":30,"Vigor":60},{"Times":2,"Cost":40,"Vigor":60}]""");
        Write("cash/silver_exchange.json", """[{"Times":1,"Cost":10,"Silver":4680}]""");
        foreach (var (detail, level) in new (uint,uint)[] { (5, 1), (5, 2), (21, 4) })
            new SuppliesExcel { Genre = 5, Detail = detail, Particular = 1, Level = level }.Loaded();
    }

    private static void LoadPuzzle()
    {
        for (uint rot = 1; rot <= 4; rot++)
        {
            var offset = new[] { 0, 0 };
            if (rot is 3 or 4) offset[0] = -1;
            if (rot is 2 or 3) offset[1] = -1;
            new HouseClipExcel
            {
                ClipId = 1, RoaId = rot, ClipInfo = JObject.Parse("""{"1":1}"""), StartOffset = offset,
                DefaultNum = 4, CanGetByDrop = 1, CanGC = 1, CanGetFromSendWish = 1, DropWeight = 10
            }.Loaded();
            new HouseClipExcel
            {
                ClipId = 9, RoaId = rot, ClipInfo = JArray.Parse("[[1]]"), StartOffset = [0, 0],
                DefaultNum = 1, CanGetFromSendWish = 1, SendWishDropWeight = 1
            }.Loaded();
        }
        foreach (var clip in GameData.HouseClipTypes.Values)
            clip.AfterAllDone();
        foreach (var id in new uint[] { 17, 1, 2 })
            new HousePuzzleMapExcel
            {
                MapId = id, MapSize = [3, 3], MinLevel = 1, MaxLevel = 30, Weight = 1,
                MapInfo = id == 17 ? [] : [[0]], PercentReward = [[4, 3, 1, 1, 80]],
                CompleteReward = [[4, 3, 1, 1, 40]]
            }.Loaded();
        for (uint position = 1; position <= 30; position++)
            new HouseDropPointExcel { PosId = position }.Loaded();
        new HouseSendClipExcel { Index = 1, NeedSendCount = 3, ClipId = 9 }.Loaded();
    }

    private static void LoadLeisure()
    {
        new MassageGirlExcel { GirlId = 1, Reward1 = [4, 3, 2, 1, 10] }.Loaded();
        new MassageDifficultyExcel { Difficulty = 1, UnLockStar = 5, AddExp = [50, 75, 100, 125, 150] }.Loaded();
        new MassageDifficultyExcel { Difficulty = 2, UnLockStar = 5, AddExp = [100, 150, 200, 250, 300] }.Loaded();
        new MassageScoreExcel { Stars = 5, Score = [100, 110] }.Loaded();
        new MassageScoreExcel { Stars = 4, Score = [80, 100] }.Loaded();
        new MassageLevelExcel { Level = 1, Exp = 400, MaxStrength = 230, Item = [[16, 2, 1, 1, 230]] }.Loaded();
        new MassageLevelExcel { Level = 2, Exp = 600, MaxStrength = 290, Item = [[4, 3, 2, 1, 50], [16, 2, 1, 1, 290]] }.Loaded();
        new WaterGunGirlExcel { GirlID = 5 }.Loaded();
        new WaterGunGirlExcel { GirlID = 10 }.Loaded();
        new WaterGunGirlExcel { GirlID = 13 }.Loaded();
        LoadRewardCases();
        new WaterGunModeExcel { ModeType = 1, ExpForMiniRound = [24, 32, 44] }.Loaded();
        new WaterGunModeExcel { ModeType = 2, ExpForMiniRound = [120, 160, 220] }.Loaded();
        new WaterGunLevelExcel { Level = 1, Exp = 200, Reward = [4, 3, 1, 1, 20] }.Loaded();
        new WaterGunLevelExcel { Level = 2, Exp = 300, Reward = [4, 3, 2, 1, 30] }.Loaded();
    }

    private static void LoadShop()
    {
        new HousePhotoExcel { Genre = 22, Detail = 1, Particular = 99, Level = 24 }.Loaded();
        new SuppliesExcel { Genre = 5, Detail = 28, Particular = 1, Level = 1 }.Loaded();
        foreach (var row in JsonConvert.DeserializeObject<OtherItemExcel[]>("""
            [
              {"Genre":4,"Detail":1,"Particular":8,"Level":1,"LuaType":"cashbox","UseMode":1,"Param1":15,"Param2":""},
              {"Genre":4,"Detail":4,"Particular":1,"Level":1,"LuaType":"itembox","UseMode":1,"Param1":1},
              {"Genre":4,"Detail":2,"Particular":1,"Level":6,"LuaType":"vigor_box","UseMode":2,"Param1":30},
              {"Genre":4,"Detail":2,"Particular":1,"Level":7,"LuaType":"vigor_box","UseMode":2,"Param1":60},
              {"Genre":4,"Detail":2,"Particular":2,"Level":1,"LuaType":"token_box","UseMode":2,"Param1":13,"Param2":100}
            ]
            """)!)
            row.Loaded();
        new ItemBoxExcel { Index = 1, ObtainType = "Fix", GDPLN = [4, 2, 1, 6, 1] }.Loaded();
        new ItemBoxExcel { Index = 2, ObtainType = "Select", Group = 1, GDPLN = [5, 28, 1, 1, 2] }.Loaded();
        new ItemBoxExcel { Index = 3, ObtainType = "Random", Group = 1, Weight = 1, GDPLN = [4, 3, 1, 1, 1] }.Loaded();
        new ItemBoxExcel { Index = 3, ObtainType = "Random", Group = 1, Weight = 1, GDPLN = [4, 3, 2, 1, 1] }.Loaded();
        new ItemBoxExcel { Index = 3, ObtainType = "Random", Group = 2, Weight = 3, GDPLN = [5, 28, 1, 1, 2] }.Loaded();
        new ItemBoxExcel { Index = 4, ObtainType = "Prob", Weight = 0, GDPLN = [5, 28, 1, 1, 1] }.Loaded();
        new ItemBoxExcel { Index = 4, ObtainType = "Prob", Weight = 10000, GDPLN = [4, 3, 1, 1, 1] }.Loaded();
    }

    private static void LoadRewardCases()
    {
        new VigourSupplyExcel { Id = 1, TimeStart = "[1100]", TimeEnd = "[2359]", VigourNum = 30 }.Loaded();
        new VigourSupplyExcel { Id = 2, TimeStart = "[1700]", TimeEnd = "[2359]", VigourNum = 30 }.Loaded();
        new HousePuzzleQuestExcel { ID = 1, UniqueID = 1 }.Loaded();
        JsonConvert.DeserializeObject<HousePuzzleQuestExcel>("""
            {"ID":111,"StageID":1,"UniqueID":3,"PreID":[1],"CheckValue":2,"Rewards":[[4,3,1,1,8]]}
            """)!.Loaded();
        new StarWishExcel { ID = 1, StartTime = "[202501010400]", EndTime = "[202502010400]", StoryQuest = [101,102] }.Loaded();
        new StarWishQuestExcel { ID = 101, CheckValue = 3, Award = [[4,3,1,1,3]] }.Loaded();
        new StarWishQuestExcel { ID = 102, Prequest = 101, Award = [[4,3,1,1,4]], TreeStage = 2 }.Loaded();
        new StarWishPageExcel { ID = 1, Quests = [101,102], Award = [[4,3,1,1,5]] }.Loaded();
        new HouseOverviewExcel { AreaID = 3, TaskID = 20703 }.Loaded();
        new WaterGunAchievementExcel { ID = 20101, VerifyType = 1, AchType = 264 }.Loaded();
        new WaterGunAchievementExcel { ID = 20108, VerifyType = 2, AchType = 269 }.Loaded();
        new WaterGunAchievementExcel { ID = 20114, VerifyType = 1, AchType = 270 }.Loaded();
        new WaterGunItemExcel { ID = 1, Type = 1 }.Loaded();
        new WaterGunItemExcel { ID = 2, Type = 1 }.Loaded();
        new ArcadeLevelExcel { Level = 1, Exp = 200, Reward = [4, 3, 2, 1, 1] }.Loaded();
        new ArcadeLevelExcel { Level = 2, Exp = 0, Reward = [4, 3, 2, 1, 2] }.Loaded();
        new ArcadeExperienceExcel { ModeType = 1, TurnExp = 200, ExpAddRole = 0.1m, ExpAddSkin = 0.2m }.Loaded();
        JsonConvert.DeserializeObject<ArcadeModeExcel>("""{"SecID":1,"Type":1,"GirlID":1,"Turns":10,"ChallengeUnlock":5}""")!.Loaded();
        new ArcadeAchievementExcel { ID = 24001, AchType = 388 }.Loaded();
        new ArcadeAchievementExcel { ID = 24016, AchType = 394 }.Loaded();
        new BossPvpBossExcel { ID = 247, LevelID = 518, BossLevel = [[1, 25, 1, 1200], [2, 40, 1, 3000]] }.Loaded();
        JsonConvert.DeserializeObject<BossPvpBossChallengeExcel>("""{"ID":1,"Boss1":247,"tbTaskID":[9601,9602]}""")!.Loaded();
        JsonConvert.DeserializeObject<BattlePassTimeExcel>("""
            {"ID":24,"StartTime":"[202501010400]","EndTime":"[202502010400]","ExpStep":1000,"MaxExPerWeek":1000,
             "Daily":[5001],"Weekly":[6001],"Normal":[7001],"NormalBox":[4,3,2,1,3]}
            """)!.Loaded();
        new BattlePassLevelExcel { ID = 24, Level = 1, NormalAward = [4,3,2,1,10], AdvanceAward = [4,3,2,1,20] }.Loaded();
    }

    private static void LoadHouse()
    {
        for (uint level = 1; level < 10; level++)
            new HouseFavorExcel { Level = level, NeedPoint = 1000 }.Loaded();
        for (uint level = 1; level < 4; level++)
            new HouseLevelExcel { Level = level, NeedPoint = level == 1 ? 1000u : 1500u }.Loaded();
        new HouseLevelRewardExcel { Level = 2, TalkAddEx = 5, Item = [[4, 3, 2, 1, 50]] }.Loaded();
        new HouseLevelRewardExcel { Level = 3, DropNum = 6, Item = [[4, 3, 2, 1, 20]] }.Loaded();
        new HouseLevelRewardExcel { Level = 30, Item = [[4, 3, 2, 1, 50]] }.Loaded();
        new HouseStoryExcel { GirlId = 1, Index = 1, Level = 10, TbAward = [[4, 3, 2, 1, 30]] }.Loaded();
        for (uint girl = 1; girl <= 9; girl++)
            new HouseBedroomExcel { GirlId = girl }.Loaded();
        foreach (var row in JsonConvert.DeserializeObject<HouseDailyTalkExcel[]>("""
            [
              {"GirlId":1,"StoryId":15,"StoryKey":"first","PreStory":"","Furnitures":""},
              {"GirlId":1,"StoryId":16,"StoryKey":"next","PreStory":[1,15]},
              {"GirlId":1,"StoryId":17,"StoryKey":"locked","PreLevel":11805,"HigherOrder":2},
              {"GirlId":2,"StoryId":4,"StoryKey":"second"},
              {"GirlId":3,"StoryId":20,"StoryKey":"needs gift","Furnitures":[101]}
            ]
            """)!)
            row.Loaded();
        foreach (var (id, area, index) in new (uint, uint, uint)[] { (101, 1, 1), (102, 1, 2), (201, 2, 3), (7021, 70, 11) })
        {
            new DormGiftExcel { Genre = 8, Detail = area, Particular = index, Level = 3, Param1 = id }.Loaded();
            new HouseGiftExcel
            {
                GiftId = id, FurnitureTmpId = id, SupportTargets = [area],
                AddLoveNum = id == 101 ? 9000u : 0, AddHouseLoveNum = id == 102 ? 4000u : 0
            }.Loaded();
            new HouseFurnitureExcel { AreaId = area, Index = index, FurnitureTmpId = id }.Loaded();
        }
        foreach (var offer in JsonConvert.DeserializeObject<GiftExchangeExcel[]>("""
            [
              {"Index":1,"GiftId":999,"Gift":[8,1,1,3],"NeedMoney":200,"NeedItems":[[5,1,1,1,2]]},
              {"Index":2,"GiftId":102,"Gift":[8,1,2,3],"NeedMoney":800,"NeedGold":1600,"SaleOffScale":80,
               "SaleOffBeginTime":"[202510180400]","SaleOffEndTime":"[202604270400]"},
              {"Index":3,"GiftId":201,"Gift":[8,2,3,3],"NeedMoney":100,"ShopBan":1},
              {"Index":1001,"GiftId":9901,"Gift":[5,26,1,4],"NeedMoney":200,"LimitCount":2,"LimitId":1}
            ]
            """)!)
        {
            offer.Loaded();
            offer.AfterAllDone();
        }
        new SuppliesExcel { Genre = 5, Detail = 26, Particular = 1, Level = 4 }.Loaded();
    }

    public PlayerInstance NewPlayer()
    {
        var uid = ++nextUid;
        var player = new PlayerInstance(new PlayerGameData { Uid = uid, Level = 1, Name = "Test" }) { Uid = uid };
        player.InventoryManager = new InventoryManager(player);
        player.CharacterManager = new CharacterManager(player);
        return player;
    }

    private void Write(string path, string json)
    {
        var file = Path.Combine(root.FullName, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, json);
    }

    public void Dispose()
    {
        ConfigManager.Config.Path.ResourcePath = originalPath;
        for (var uid = 800_001; uid <= nextUid; uid++)
            DatabaseHelper.UidInstanceMap.TryRemove(uid, out _);
        foreach (var id in new uint[] { 23, 26, 39, 96, 170 })
            GameData.ActivityData.Remove(id);
        GameData.DailyAchievements.Clear();
        GameData.AchievementTasks.Clear();
        GameData.VigourMeals.Clear();
        GameData.HousePuzzleQuests.Clear();
        GameData.PuzzleQuestIds.Clear();
        GameData.StarWishPeriods.Clear();
        GameData.StarWishQuests.Clear();
        GameData.StarWishPages.Clear();
        GameData.GachaTryData.Remove(12);
        GameData.GachaTryGirlData.Remove(5);
        GameData.DailyPointRewards.Clear();
        GameData.OtherItemData.Clear();
        GameData.BedroomGirls.Clear();
        GameData.HouseDailyTalks.Clear();
        GameData.HouseFurniture.Clear();
        GameData.HouseGifts.Clear();
        GameData.HouseFavorCosts.Clear();
        GameData.HouseLevelCosts.Clear();
        GameData.HouseLevelRewards.Clear();
        GameData.HouseStories.Clear();
        GameData.MassageGirls.Clear();
        GameData.MassageDifficulties.Clear();
        GameData.MassageScores.Clear();
        GameData.MassageLevels.Clear();
        GameData.WaterGunGirls.Clear();
        GameData.WaterGunModes.Clear();
        GameData.WaterGunLevels.Clear();
        GameData.WaterGunMoney = default;
        GameData.WaterGunItems.Clear();
        GameData.WaterGunAchievements.Clear();
        GameData.HouseOverview.Clear();
        GameData.ArcadeAchievements.Clear();
        GameData.ArcadeLevels.Clear();
        GameData.ArcadeGirls.Clear();
        GameData.ArcadeExperience.Clear();
        GameData.BossPvpBossData.Clear();
        GameData.BossPvpBossChallengeData.Clear();
        GameData.BattlePassTimeData.Clear();
        GameData.BattlePassLevels.Clear();
        GameData.HouseClips.Clear();
        GameData.HouseClipTypes.Clear();
        GameData.HousePuzzleMaps.Clear();
        GameData.HouseDropPositions.Clear();
        GameData.HouseSendClipRewards.Clear();
        GameData.DormGiftData.Clear();
        GameData.GiftExchangeData.Clear();
        GameData.GiftExchangeByIndex.Clear();
        GameData.SuppliesData.Clear();
        GameData.AllSuppliesData.Clear();
        GameData.HousePhotoTemplates.Clear();
        GameData.ItemBoxes.Clear();
        GameData.PrologueLevels.Clear();
        GameData.MainChapters.Clear();
        GameData.CardProLevels.Clear();
        GameData.DailyCategories.Clear();
        GameData.DailySuits.Clear();
        GameData.SupportCardData.Clear();
        GameData.ChapterLevelData.Clear();
        GameData.DailyLevelData.Clear();
        GameData.RoleLevelData.Clear();
        root.Delete(recursive: true);
    }
}
