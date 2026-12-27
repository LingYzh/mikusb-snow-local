using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.House;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.Activity;
using MikuSB.GameServer.Server.CallGS.Handlers.Daily;
using MikuSB.GameServer.Server.CallGS.Handlers.House;
using MikuSB.GameServer.Tests.Activity;
using MikuSB.Proto;
using MikuSB.Util;
using Xunit;

namespace MikuSB.GameServer.Tests.Events;

[Collection("Offline progress")]
public sealed class CalendarTests : IDisposable
{
    private readonly PlayerInstance player;
    private readonly NtfSyncPlayer sync = new();
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("MikuSB-events-");
    private readonly string previous = ConfigManager.Config.Path.ResourcePath;
    private static readonly DateTimeOffset Noon = new(2026, 2, 28, 12, 0, 0, TimeSpan.FromHours(8));

    public CalendarTests(OfflineProgressData data)
    {
        player = data.NewPlayer();
        _ = OfflineActivityQuests.QuestType(5001);
        ConfigManager.Config.Path.ResourcePath = folder.FullName;
    }

    public void Dispose()
    {
        ConfigManager.Config.Path.ResourcePath = previous;
        folder.Delete(true);
    }

    private void Table(string name, string json)
    {
        var file = Path.Combine(folder.FullName, name + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, json);
    }

    private uint Read(uint group, uint sid) => player.Data.Attrs.SingleOrDefault(a => a.Gid == group && a.Sid == sid)?.Val ?? 0;
    private void Set(uint group, uint sid, uint value) => RewardGrant.GetOrCreateAttr(player, group, sid).Val = value;
    private static JsonObject Obj(string text) => JsonNode.Parse(text)!.AsObject();

    [Theory]
    [InlineData(229, 0, true)]
    [InlineData(228, 89, true)]
    [InlineData(228, 90, false)]
    [InlineData(301, 0, false)]
    [InlineData(230, 0, false)]
    [InlineData(0, 0, false)]
    public void Birthday_uses_profile_leap_day_and_expiration(uint birthday, int offset, bool valid)
    {
        Table("riki/wishmail", """[{"Id":2026,"Expiration":90}]""");
        Set(BirthdayPolicy.StorageGroupId, BirthdayPolicy.StorageSid, birthday);
        var instant = Noon.AddDays(offset);
        var result = BirthdayMail.Gain(player, 2026, instant);
        Assert.Equal(valid, result.Sync != null);
        Assert.Equal(valid ? 1u : 0u, Read(155, 2026));
        Assert.Null(BirthdayMail.Gain(player, 2026, instant).Sync);
        Assert.Null(BirthdayMail.Gain(player, 2025, instant).Sync);
        Assert.Empty(player.InventoryManager.InventoryData.Items);
    }

    [Fact]
    public void Birthday_late_claim_carries_across_year_only_with_both_years_configured()
    {
        Table("riki/wishmail", """[{"Id":2025,"Expiration":30},{"Id":2026,"Expiration":90}]""");
        Set(BirthdayPolicy.StorageGroupId, BirthdayPolicy.StorageSid, 1231);
        Assert.NotNull(BirthdayMail.Gain(player, 2025, Noon).Sync);
        Assert.Null(BirthdayMail.Gain(player, 2026, Noon).Sync);
    }

    [Fact]
    public void Meals_do_not_double_credit_across_four_am_and_reset_at_midnight()
    {
        uint[] Meal(uint id, int hour) => VigourSupply_CheckRefresh.Refresh(player, sync, id, Noon.AddHours(hour));
        var start = player.Data.Vigor;
        Assert.Empty(Meal(1, -2));
        Assert.Equal(new uint[] { 4, 30 }, Meal(1, -1));
        Assert.Empty(Meal(1, 0));
        Assert.Empty(Meal(2, 4));
        Assert.Equal(new uint[] { 4, 30 }, Meal(2, 5));
        Assert.Empty(Meal(2, 12));
        Assert.Equal(0u, Read(105, 1));
        Assert.Equal(new uint[] { 4, 30 }, Meal(1, 24));
        Assert.Equal(start + 90, player.Data.Vigor);
    }

    [Fact]
    public void Lost_meal_callback_replays_both_flags_without_crediting_twice()
    {
        var before = player.Data.Vigor;
        Assert.Equal(new uint[] { 4, 30 }, VigourSupply_CheckRefresh.Refresh(player, sync, 1, Noon));
        foreach (var id in new uint[] { 0, 1, 32, uint.MaxValue })
        {
            var replay = new NtfSyncPlayer();
            Assert.Empty(VigourSupply_CheckRefresh.Refresh(player, replay, id, Noon));
            Assert.Equal(Read(105, 0), replay.Custom[player.ToShiftedAttrKey(105, 0)]);
            Assert.Equal(2u, replay.Custom[player.ToShiftedAttrKey(105, 1)]);
            Assert.Equal(before + 30, player.Data.Vigor);
        }
    }

    [Theory]
    [InlineData(0u, 1u)]
    [InlineData(24u, 1u)]
    [InlineData(23u, 0u)]
    public void Only_an_actual_new_pass_season_clears_the_previous_purchase_flag(uint oldId, uint expected)
    {
        Set(25, 1, oldId);
        Set(25, 2, 1);
        Set(25, 3, 1000);
        Assert.True(OfflineBattlePass.Refresh(player, sync, 21004));
        Assert.False(OfflineBattlePass.Refresh(player, sync, 21004));
        Assert.Equal(24u, Read(25, 1));
        Assert.Equal(expected, Read(25, 2));
        Assert.Equal(expected * 1000, Read(25, 3));
    }

    [Fact]
    public void Missing_week_stamp_cannot_be_replaced_by_a_later_login()
    {
        const uint monday = 21004;
        Set(23, 1, 1000);
        var progress = new OfflineAchievements(player, sync);
        Assert.True(progress.RestoreWeeklyPoints(monday));
        Assert.Equal((monday + 3) / 7, Read(10010, 3));
        OfflineState.Write(player, 600, new { Day = monday });
        Assert.False(progress.RestoreWeeklyPoints(monday));
        Assert.Empty(sync.Custom);
        Assert.Equal(1000u, Read(23, 1));
    }

    [Fact]
    public void Lobby_popup_migrates_counts_and_observes_four_am_and_seven_day_suppression()
    {
        Table("activity/activityface/activityface", """
            [{"Id":11,"Count":1,"StartTime":"[202601010400]","EndTime":"[202701010400]"},
             {"Id":12,"Count":3,"StartTime":"[202601010400]","EndTime":"[202701010400]"}]
            """);
        Set(60, 0, (uint)Noon.AddDays(-1).ToUnixTimeSeconds());
        Set(60, 12, 2);
        Set(60, 170, 123);
        var request = Obj("""{"nId":11,"nType":1}""");
        Assert.NotNull(ActivityFace_Update.Update(player, request, Noon).Sync);
        Assert.Equal(1u, Read(60, 0));
        Assert.Equal(20260228u, Read(60, 11) >> 6);
        Assert.Equal(2u, (Read(60, 12) >> 1) & 31);
        Assert.Equal(123u, Read(60, 170));
        Assert.Null(ActivityFace_Update.Update(player, request, Noon.AddHours(15)).Sync);
        Assert.NotNull(ActivityFace_Update.Update(player, request, Noon.AddHours(16)).Sync);
        var mute = Obj("""{"nId":11,"nType":3,"bFlag":true}""");
        Assert.NotNull(ActivityFace_Update.Update(player, mute, Noon.AddDays(1)).Sync);
        var muted = Read(60, 11);
        var retry = ActivityFace_Update.Update(player, mute, Noon.AddDays(6));
        Assert.Null(retry.Sync);
        Assert.Equal(11u, retry.Payload["nId"]!.GetValue<uint>());
        Assert.Equal(muted, Read(60, 11));
        Assert.Null(ActivityFace_Update.Update(player, request, Noon.AddDays(7)).Sync);
        Assert.NotNull(ActivityFace_Update.Update(player, request, Noon.AddDays(8)).Sync);
        Assert.Null(ActivityFace_Update.Update(player, request, Noon.AddYears(1)).Sync);
    }

    [Theory]
    [InlineData("{}", false, 0, 1)]
    [InlineData("""{"CashID":[]}""", false, 0, 1)]
    [InlineData("""{"CashID":[0],"CustomData":[5]}""", false, 0, 5)]
    [InlineData("""{"CashID":[3]}""", true, 3, 1)]
    [InlineData("""{"CashID":[3],"CustomData":[]}""", true, 3, 1)]
    [InlineData("""{"CashID":[3],"CustomData":""}""", true, 3, 1)]
    [InlineData("""{"CashID":[3],"CustomData":[4,6]}""", true, 3, 4)]
    [InlineData("""{"CashID":[3],"CustomData":[0]}""", false, 3, 0)]
    [InlineData("""{"CashID":[3],"CustomData":[-2]}""", false, 3, 0)]
    public void Re_sign_defaults_only_the_quantity(string json, bool valid, uint currency, uint price)
    {
        Assert.Equal(valid, CalendarClaims.TryReSignPrice(Obj(json), out var cash, out var cost));
        Assert.Equal((currency, price), (cash, cost));
    }

    [Fact]
    public void Notice_accepts_omitted_group_but_never_aliases_a_malformed_group_to_zero()
    {
        var handler = new ActivityNotices();
        JsonNode Mark(string args) => handler.Apply(player, "Activity_MarkTip", Obj(args)).Payload;
        foreach (var invalid in new[] { "-1", "65536", "null", "[]", "false", "\"1\"" })
            Assert.NotNull(Mark($$"""{"nSubId":3,"nGId":{{invalid}}}""")["sErr"]);
        Assert.Empty(OfflineState.Read<HashSet<uint>>(player, 512));
        Assert.Equal(3u, Mark("""{"nSubId":3}""")["nSubId"]!.GetValue<uint>());
        Assert.Equal(0u, Mark("""{"nSubId":3,"nGId":0}""")["nGId"]!.GetValue<uint>());
        Assert.Equal(3u, Assert.Single(OfflineState.Read<HashSet<uint>>(player, 512)));
        Assert.Equal(0u, Read(0, 3));
    }

    [Fact]
    public async Task Daily_slots_recover_from_duplicates_and_holes_only_after_five_genuine_completions()
    {
        void Record(uint type) => OfflineActivityQuests.RecordEvent(player, sync, type, 0, 1);
        OfflineDailyMissions.Refresh(player, sync);
        Record(120);
        Set(50, 965, 12002);
        Set(50, 967, 99999);
        Set(10011, 12004, 2);
        Assert.Empty(await OfflineDailyMissions.Claim(player, sync, [12002, 12002]));
        Assert.Equal(0u, Read(50, 968));
        Assert.Equal(0u, Read(1, 5));
        Record(195);
        Record(8);
        Assert.Empty(await OfflineDailyMissions.Claim(player, sync, [12009]));
        Record(68);
        Assert.Equal(2, (await OfflineDailyMissions.Claim(player, sync, [12004])).Count);
        var slots = Enumerable.Range(963, 5).Select(sid => Read(50, (uint)sid)).ToHashSet();
        Assert.True(slots.SetEquals([12001, 12002, 12004, 12007, 12009]));
        Assert.Equal(1u, Read(50, 968));
        Assert.Empty(await OfflineDailyMissions.Claim(player, new(), [12001, 12007]));
        Assert.Equal(20u, Read(1, 5));
        Assert.Equal(2000u, Read(1, 7));
    }

    [Fact]
    public async Task Paid_island_task_restores_only_after_prerequisite_and_does_not_auto_claim_the_story()
    {
        Table("dlc/vircapture/build/vircapture_task", """
            [{"ID":10005,"Type":18,"Param":[5810,1108],"Condition":{"34":703},"ActivityFinish":[1,703]}]
            """);
        var period = GameData.StarWishPeriods[1];
        var original = period.StoryQuest;
        try
        {
            period.StoryQuest = [701,703];
            GameData.StarWishQuests[701] = new() { ID = 701 };
            GameData.StarWishQuests[703] = new() { ID = 703, Prequest = 701, TreeStage = 7, Award = [[4,3,2,1,20]] };
            Set(163, 10005, 3);
            var story = new HouseStoryProgress(player, sync, HouseStoryProgress.Wish);
            Assert.True(story.OpenWish()["bOpen"]!.GetValue<bool>());
            Assert.False(story.CanAdvanceWish(703));
            Assert.Equal(0u, Read(180, 2209));
            Assert.NotNull(await story.Advance(701, false));
            Assert.Equal(1u, Read(180, 2209));
            Assert.Equal(7u, Read(180, 3));
            Assert.Equal(0u, Read(180, 2210));
            Assert.Equal(0u, Read(1, 5));
            var reconnected = new HouseStoryProgress(player, new(), HouseStoryProgress.Wish);
            reconnected.OpenWish();
            Assert.Null(await reconnected.Advance(703, false));
            var tasks = JsonNode.Parse("[703,703]")!.AsArray();
            Assert.NotNull(await reconnected.ClaimTasks(tasks, false));
            Assert.Null(await reconnected.ClaimTasks(tasks, false));
            Assert.Equal(20u, Read(1, 5));
            Assert.Equal(3u, Read(163, 10005));
        }
        finally
        {
            period.StoryQuest = original;
            GameData.StarWishQuests.Remove(701);
            GameData.StarWishQuests.Remove(703);
        }
    }

    [Fact]
    public async Task Festival_unlocks_per_login_not_elapsed_days_and_requires_real_open_letters()
    {
        Table("house/MessageActivity/ActivityTime", """[{"ActivityID":3,"StartTime":"[202501010400]","UnlockNum":[1,1]}]""");
        Table("house/MessageActivity/MessageContent", """
            [{"ActivityID":3,"NpcID":1,"EasterEgg":0},{"ActivityID":3,"NpcID":2,"EasterEgg":0},
             {"ActivityID":3,"NpcID":104,"EasterEgg":1}]
            """);
        Table("house/MessageActivity/ActivityRewards", """[{"ActivityID":3,"MessageNum":2,"Rewards":[[4,3,2,1,100]]}]""");
        var events = new OfflineCalendarEvents(player, sync);
        Assert.True(events.Refresh(21004, Noon.ToUnixTimeSeconds()));
        Assert.False(events.Refresh(21004, Noon.ToUnixTimeSeconds()));
        Assert.Equal(1u, Read(72, 2));
        Assert.False(events.ReadMessage(2));
        Assert.False(events.ReadMessage(104));
        Assert.True(events.ReadMessage(1));
        Assert.Null(await events.ClaimMessages(3, 2));
        var reconnect = new OfflineCalendarEvents(player, new());
        Assert.True(reconnect.Refresh(21020, Noon.AddDays(16).ToUnixTimeSeconds()));
        Assert.True(reconnect.ReadMessage(2));
        Assert.True(reconnect.ReadMessage(104));
        Assert.Null(await reconnect.ClaimMessages(1, 2));
        Assert.Single((await reconnect.ClaimMessages(3, 2))!["tbRewards"]!.AsArray());
        Assert.Null(await events.ClaimMessages(3, 2));
        Assert.Equal(100u, Read(1, 5));
    }

    [Fact]
    public async Task Returning_player_needs_history_level_and_interval_then_can_claim_only_logged_days()
    {
        Table("activity/activities", """[{"Id":604,"Class":"player_return","StartTime":"[202501010400]","Condition":[[[1,30]]]}]""");
        Table("activity/player_return/return", """[{"ActId":604,"FirstOfflineDay":14,"OfflineDay":28,"IntervalDay":42,"ActiveDay":14}]""");
        Table("activity/player_return/return_reward", """[{"ActId":604,"FirstReward":[[4,3,2,1,100]],"AchieveId":[[5001]]}]""");
        Table("activity/player_return/return_sign", """
            [{"ActId":604,"DayId":1,"SignReward":[[4,3,2,1,10]]},{"ActId":604,"DayId":2,"SignReward":[[4,3,2,1,20]]}]
            """);
        var first = Obj("""{"nId":604,"nType":1}""");
        var sign = Obj("""{"nId":604,"nType":2}""");
        var now = Noon.ToUnixTimeSeconds();
        var events = new OfflineCalendarEvents(player, sync);
        Assert.False(events.Refresh(21001, now - 86400 * 41));
        Assert.False(events.Refresh(21015, now - 86400 * 27));
        player.Data.Level = 30;
        Assert.False(events.Refresh(21028, now - 86400 * 14));
        Assert.Null(await events.ClaimReturn(first, now));
        Assert.True(events.Refresh(21042, now));
        Assert.Equal(604u, Read(0, 15));
        Assert.NotNull(await events.ClaimReturn(first, now));
        Assert.Null(await events.ClaimReturn(first, now));
        Assert.NotNull(await events.ClaimReturn(sign, now));
        Assert.Null(await events.ClaimReturn(sign, now));
        Assert.False(events.Refresh(21042, now + 1));
        Assert.True(events.Refresh(21044, now + 2 * 86400));
        Assert.NotNull(await events.ClaimReturn(sign, now + 2 * 86400));
        Assert.Equal(130u, Read(1, 5));
        Assert.Null(await events.ClaimReturn(sign, now + 14 * 86400));
        Assert.Equal(514u, Read(50, 6044));
    }

    [Fact]
    public async Task Wish_credit_is_charged_for_new_parts_only_and_score_awards_survive_reconnect()
    {
        Table("dlc/starwish/main", """[{"ID":1,"Condition":[[[1,30]]],"CashID":[61,100],"UnLockPresence":0,"Presence":30}]""");
        try
        {
            for (uint id = 1; id <= 6; id++) GameData.StarWishPieces[id] = 10;
            GameData.StarWishScores[1] = new() { ID = 1, Score = 50, Award = [4,3,2,1,20] };
            var wish = new HouseStoryProgress(player, sync, HouseStoryProgress.Wish);
            Set(10012, 7, 1);
            Assert.False(wish.OpenWish()["bOpen"]!.GetValue<bool>());
            player.Data.Level = 30;
            Assert.True(wish.OpenWish()["bOpen"]!.GetValue<bool>());
            Assert.Null(wish.DrawWish(1));
            Assert.Null(await wish.SkipWish(101));
            Assert.Null(await wish.ClaimScores());
            Set(1, 123, 600);
            Assert.Null(wish.DrawWish(6));
            Assert.Equal(5, wish.DrawWish(5)!["tbJigsaw"]!.AsArray().DistinctBy(x => x!.GetValue<uint>()).Count());
            Assert.Single((await wish.ClaimScores())!["tbAwardList"]!.AsArray());
            var next = new HouseStoryProgress(player, new(), HouseStoryProgress.Wish);
            Assert.Single(next.DrawWish(5)!["tbJigsaw"]!.AsArray());
            Assert.Null(next.DrawWish(1));
            Assert.Null(await next.ClaimScores());
            Assert.Equal(0u, Read(1, 123));
            Assert.Equal(20u, Read(1, 5));
        }
        finally
        {
            GameData.StarWishPieces.Clear();
            GameData.StarWishScores.Clear();
        }
    }

    [Fact]
    public void Water_gun_retry_after_long_disconnect_does_not_repeat_xp_or_block_the_next_match()
    {
        Assert.True(new OfflineHouse(player, sync).FinishWaterGun(1, 5, 0, 1, [1,1,1], 100));
        OfflineHouse.MarkWaterGunReconnect(player, 190);
        var retry = new OfflineHouse(player, new());
        Assert.True(retry.FinishWaterGun(1, 5, 0, 1, [1,1,1], 191));
        Assert.False(retry.Changed);
        Assert.Equal(100u, Read(101, 15012));
        var next = new OfflineHouse(player, new());
        Assert.True(next.FinishWaterGun(1, 5, 0, 1, [1,1,1], 200));
        Assert.True(next.Changed);
        Assert.Equal(2u, Read(101, 15011));
    }

    [Fact]
    public async Task When_the_switch_is_enabled_auto_story_requires_current_quest_and_real_stamina()
    {
        Table("dlc/starwish/main", """[{"ID":1,"UnLockPresence":1,"Presence":30}]""");
        var progress = new HouseStoryProgress(player, sync, HouseStoryProgress.Wish);
        progress.OpenWish();
        Set(1, 9, 9999);
        player.Data.Vigor = 29;
        Assert.Null(await progress.SkipWish(101));
        player.Data.Vigor = 60;
        Assert.Null(await progress.SkipWish(102));
        Assert.True((await progress.SkipWish(101))!["bAuto"]!.GetValue<bool>());
        Assert.Equal(30u, player.Data.Vigor);
        Assert.Equal(30u, sync.Core[(uint)PlayerCoreAttribute.Vigor]);
        Assert.Equal(9999u, Read(1, 9));
        Assert.Null(await progress.SkipWish(101));
        Assert.NotNull(await progress.SkipWish(102));
        Assert.Equal(0u, player.Data.Vigor);
    }

    [Fact]
    public void Full_unlock_opens_wish_at_level_one_and_existing_period_survives_mode_changes()
    {
        Table("dlc/starwish/main", """[{"ID":1,"Condition":[[[1,30]]]}]""");
        var wish = new HouseStoryProgress(player, sync, HouseStoryProgress.Wish);
        Assert.Equal(1u, player.Data.Level);
        Assert.True(wish.OpenWish()["bOpen"]!.GetValue<bool>());
        Set(10012, 7, 1);
        var reconnect = new HouseStoryProgress(player, new(), HouseStoryProgress.Wish);
        Assert.Equal(1u, reconnect.OpenWish()["nID"]!.GetValue<uint>());
    }

    [Fact]
    public async Task Furniture_delivery_consumes_owned_gift_and_fold_attribute_cannot_change_progress()
    {
        var house = new OfflineHouse(player, sync);
        Assert.True(house.Register(1, 2));
        Assert.False(house.AddOwnedFurniture(1, 1, 1));
        await RewardGrant.GrantAsync(player, sync, new uint[] { 8, 1, 1, 3, 1 });
        Assert.False(house.AddOwnedFurniture(1, 1, 2));
        Assert.True(house.AddOwnedFurniture(1, 1, 1));
        Assert.False(house.AddOwnedFurniture(1, 1, 1));
        Assert.Empty(player.InventoryManager.InventoryData.Items);
        Assert.True(house.HasFurniture(101));
        Assert.False(house.FoldFurniture(2, 101, true));
        var fold = JsonNode.Parse(HouseDecor.Process(player,
            Obj("""{"FuncName":"ChangeFurnitureFoldByTmpId","AreaId":1,"TmpId":101,"IsFold":true}"""), sync))!;
        Assert.Equal("FurnitureFoldChangeSuccess", fold["FuncName"]!.GetValue<string>());
        Assert.Equal(2u, Read(101, 73));
        Assert.True(new OfflineHouse(player, sync).SetDecorAttribute(1, 23, 0, false));
        Assert.True(new OfflineHouse(player, sync).SetDecorAttribute(1, 23, 2, true));
        Assert.False(new OfflineHouse(player, sync).SetDecorAttribute(1, 23, 2, true));
        Assert.False(house.SetDecorAttribute(1, 0, 99999, false));
        Assert.False(house.SetDecorAttribute(1, 1, 2, false));
        Assert.False(house.SetDecorAttribute(1, 23, -10, true));
    }

    [Fact]
    public void Wall_validates_ownership_before_mutation_and_clears_trailing_slots()
    {
        Table("house/customize_item", """
            [{"FurnitureTmpId":37,"WallID":1},{"FurnitureTmpId":40,"WallID":1},{"FurnitureTmpId":101,"WallID":1}]
            """);
        Table("house/gift", """[{"FurnitureTmpId":37,"DefaultHad":1},{"FurnitureTmpId":40,"DefaultHad":1}]""");
        var house = new OfflineHouse(player, sync);
        Assert.True(house.SaveWall(1, JsonNode.Parse("[[40,20],[37,3]]")));
        Assert.Equal((3u << 16) | 37, Read(101, 19000));
        Assert.Equal((20u << 16) | 40, Read(101, 19001));
        foreach (var bad in new[] { "[[37,4],[101,5]]", "[[37,1],[37,2]]", "[[37,1],[40,1]]",
            "[[37,0]]", "[[37,65536]]", "[[999,1]]", "[[37,null]]" })
            Assert.False(house.SaveWall(1, JsonNode.Parse(bad)));
        Assert.False(house.SaveWall(2, JsonNode.Parse("[]")));
        Assert.Equal((3u << 16) | 37, Read(101, 19000));
        var reconnect = new OfflineHouse(player, new());
        Assert.True(reconnect.SaveWall(1, JsonNode.Parse("[[40,2]]")));
        Assert.Equal(0u, Read(101, 19001));
        Assert.True(reconnect.SaveWall(1, new JsonObject()));
        Assert.Equal(0u, Read(101, 19000));
    }

    [Fact]
    public void Born_area_validates_residents_and_does_not_leak_into_other_words()
    {
        var house = new OfflineHouse(player, sync);
        Assert.False(house.SetBornArea(2, 2));
        Assert.True(house.Register(1, 2));
        Assert.True(house.SetBornArea(126, 2));
        Assert.False(house.SetBornArea(128, 0));
        Assert.False(house.SetBornArea(2, 1));
        Assert.Equal(126u, Read(101, 3188));
        Assert.Equal(2u, Read(101, 3186));
        var response = JsonNode.Parse(HouseDecor.Process(player,
            Obj("""{"FuncName":"SetBornArea","BornArea":0,"BornArea_Girl":0}"""), sync))!;
        Assert.Equal("OnSetBornAreaSuccess", response["FuncName"]!.GetValue<string>());
        Assert.Equal(0u, Read(101, 3188));
    }

    [Fact]
    public void Paid_maps_honor_prices_and_weekly_allowance_without_changing_free_redraws()
    {
        Table("house/BuyPuzzleRefreshPrice", """[{"Index":1,"Price":200},{"Index":2,"Price":500}]""");
        Set(1, 5, 199);
        var house = new OfflineHouse(player, sync);
        house.RefreshPuzzle(21004);
        Assert.False(house.BuyPuzzleMap());
        Set(1, 5, 1000);
        Assert.True(house.BuyPuzzleMap());
        Assert.Equal(2u, Read(101, 3063));
        Assert.Equal(2u, Read(101, 3168));
        Assert.True(house.BuyPuzzleMap());
        Assert.False(house.BuyPuzzleMap());
        Assert.Equal(300u, Read(1, 5));
        var reconnect = new OfflineHouse(player, new());
        reconnect.RefreshPuzzle(21010);
        Assert.False(reconnect.BuyPuzzleMap());
        reconnect.RefreshPuzzle(21011);
        Set(101, 3062, 0);
        Set(101, 3063, 0);
        Assert.True(reconnect.BuyPuzzleMap());
        Assert.NotEqual(0u, Read(101, 3062));
        Assert.Equal(0u, Read(101, 3063));
        Assert.Equal(100u, Read(1, 5));
    }

    [Fact]
    public void Interaction_logs_have_bounded_slots_and_do_not_settle_games()
    {
        var action = new OfflineInteraction();
        Assert.Empty(action.ResponseApi("PSCamera_SetEnterLog"));
        action.Apply(player, "PSCamera_SetEnterLog", null);
        action.Apply(player, "GuideLogic_GMSetBeginner", null);
        Assert.Equal(2u, Read(187, 1));
        Assert.Null(action.Apply(player, "GuideLogic_GMSetBeginner", null).Sync);
        Set(101, 17003, 6);
        Set(101, 17006, 123);
        Set(101, 17008, 1);
        action.Apply(player, "HouseThrow_ClearData", null);
        Assert.Equal(6u, Read(101, 17003));
        Assert.Equal(0u, Read(101, 17006));
        Assert.Equal(0u, Read(101, 17008));
        foreach (var json in new[]
        {
            """{"FuncName":"RouletteChooseLog","Choose":1,"SuccessRound":2}""",
            """{"FuncName":"RouletteExitLog","SuccessRound":2}""",
            """{"FuncName":"ArcadeGameLogSettlement","nModeType":3,"nMaxScore":300}""",
            """{"FuncName":"LogHouseStoryFinish","StoryType":4,"StoryId":"1-15","StoryFinishType":1}"""
        })
        {
            Assert.True(HouseInteractionLog.Record(player, Obj(json)));
            Assert.True(HouseInteractionLog.Record(player, Obj(json)));
        }
        Assert.Equal(5, player.Data.StrAttrs.Count(a => a.Gid == OfflineState.ServerGroup && a.Sid is >= 500 and <= 504));
        Assert.False(HouseInteractionLog.Record(player, Obj("""{"FuncName":"RouletteChooseLog","Choose":5}""")));
        Assert.Equal(0u, Read(101, 18004));
        Assert.Equal(0u, Read(101, 15012));
        Assert.Equal(0u, Read(101, 55));
    }

    [Fact]
    public async Task Purchase_observes_existing_status_window_max_and_balance()
    {
        Table("cash/cash", """[{"ID":2,"GDPL":"4,3,2,1"}]""");
        Table("battlepass/timelist", """
            [{"ID":24,"StartTime":"[202501010400]","BuyStartTime":"[202501010400]","BuyEndTime":"[202502010300]","Money":[2,200]}]
            """);
        var day = Noon.AddMonths(-13).AddDays(-15);
        OfflineBattlePass.Refresh(player, sync, 21004);
        JsonObject Buy(uint count, DateTimeOffset time) => OfflineSeasonProgress.BuyLevels(player, sync, count, time);
        Assert.NotNull(Buy(1, day)["sErr"]);
        Set(25, 2, 1);
        Set(1, 5, 199);
        Assert.NotNull(Buy(1, day)["sErr"]);
        Set(1, 5, 200);
        Assert.NotNull(Buy(1, Noon)["sErr"]);
        Assert.NotNull(Buy(uint.MaxValue, day)["sErr"]);
        Assert.Null(Buy(1, day)["sErr"]);
        Assert.Equal(0u, Read(1, 5));
        Assert.Equal(1000u, Read(25, 3));
        Assert.NotNull(Buy(1, day)["sErr"]);
        Assert.Equal(2, (await OfflineBattlePass.ClaimLevels(player, sync)).Count);
        Assert.Equal(30u, Read(1, 5));
        Assert.Empty(await OfflineBattlePass.ClaimLevels(player, sync));
        Assert.Equal(30u, Read(1, 5));
    }
}
