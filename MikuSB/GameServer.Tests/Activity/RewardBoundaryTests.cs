using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.House;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.Daily;
using MikuSB.Proto;
using Xunit;

namespace MikuSB.GameServer.Tests.Activity;

[Collection("Offline progress")]
public sealed class RewardBoundaryTests(OfflineProgressData data)
{
    private readonly PlayerInstance player = data.NewPlayer();
    private readonly NtfSyncPlayer sync = new();
    private uint Value(uint group, uint sid) =>
        player.Data.Attrs.SingleOrDefault(a => a.Gid == group && a.Sid == sid)?.Val ?? 0;

    [Fact]
    public async Task Prerequisites_claim_in_order_and_never_cross_activity_or_time_windows()
    {
        player.Data.Level = 10;
        OfflineActivityQuests.RecordPlayerLevel(player, sync);
        var tasks = new OfflineAchievements(player, sync);
        Assert.Empty(await tasks.Claim([20102], 3));
        Assert.Empty(await tasks.Claim([20101], 2));
        Assert.Empty(await tasks.Claim([20103], 3));
        Assert.Equal(2, (await tasks.Claim([20102, 20101, 20102], 3)).Count);
        Assert.Equal(15u, Value(1, 7));
        Assert.Equal(0u, Value(7, 20101));
        Assert.Empty(await tasks.Claim([20101, 20102], 3));
    }

    [Fact]
    public async Task Chapter_requires_earned_clear_and_all_objectives_before_unlocking_next_page()
    {
        player.Data.Level = 3;
        player.BuildPlayerAttr();
        RewardGrant.GetOrCreateAttr(player, 22, 11424).Val = 1700000000;
        OfflineActivityQuests.RecordChapterProgress(player, sync);
        OfflineActivityQuests.RecordPlayerLevel(player, sync);
        OfflineActivityQuests.RecordTacticEvaluation(player, sync, 1, 6061);
        var tasks = new OfflineAchievements(player, sync);
        Assert.Empty(await tasks.Claim([10101,10102,10202], 4));
        RewardGrant.GetOrCreateAttr(player, 201, 11424).Val = 1;
        OfflineActivityQuests.RecordChapterProgress(player, sync);
        tasks = new OfflineAchievements(player, sync);
        Assert.Single(await tasks.Claim([10101,10102], 4));
        Assert.Equal(2, (await tasks.Claim([10101,10103,10202], 4)).Count);
        Assert.Equal(2, (await tasks.Claim([10201,10202], 4)).Count);
        Assert.Empty(await tasks.Claim([10101,10201], 4));
    }

    [Fact]
    public async Task Weekly_best_score_does_not_stack_replays_or_reset_rotating_purge_tasks()
    {
        const uint monday = 21004;
        OfflineDailyMissions.RefreshDay(player, sync, monday);
        var tasks = new OfflineAchievements(player, sync);
        tasks.RecordBoss(20, 1, 800, false);
        tasks.RecordBoss(20, 1, 700, false);
        Assert.Empty(await tasks.Claim([219], 2));
        tasks.RecordBoss(21, 1, 400, false);
        Assert.Equal(2, (await tasks.Claim([219,225], 2)).Count);
        OfflineAchievements.Record(player, sync, 130, 15, 1);
        Assert.Single(await new OfflineAchievements(player, sync).Claim([203], 2));
        OfflineDailyMissions.RefreshDay(player, sync, monday + 6);
        Assert.Equal(3u, Value(2, 225));
        OfflineDailyMissions.RefreshDay(player, sync, monday + 7);
        Assert.Equal(0u, Value(2, 225));
        Assert.Equal(0u, Value(2, 219));
        Assert.Equal(3u, Value(2, 203));
        OfflineAchievements.Reset(player, sync, tower: true);
        Assert.Equal(0u, Value(2, 203));
    }

    [Fact]
    public void Meals_have_separate_flags_exclusive_end_midnight_reset_and_no_loss_at_cap()
    {
        var midnight = new DateTimeOffset(2026,12,25,0,0,0,TimeSpan.FromHours(8));
        uint[] Get(uint id, int minutes) =>
            VigourSupply_CheckRefresh.Refresh(player, sync, id, midnight.AddMinutes(minutes).ToUniversalTime());
        var before = player.Data.Vigor;
        Assert.Empty(Get(1,659));
        Assert.Equal(new uint[] { 4,30 }, Get(1,660));
        Assert.Empty(Get(1,661));
        Assert.Empty(Get(2,1019));
        Assert.Empty(Get(31,1020));
        Assert.Equal(new uint[] { 4,30 }, Get(2,1020));
        Assert.Equal(6u, Value(105,1));
        Assert.Equal(before + 60, player.Data.Vigor);
        Assert.Empty(Get(1,1440));
        Assert.Equal(0u, Value(105,1));
        Assert.Equal((uint)midnight.AddDays(2).ToUnixTimeSeconds(), Value(105,0));
        player.Data.Vigor = 9999;
        Assert.Empty(Get(1,1440+660));
        Assert.Equal(0u, Value(105,1));
        player.Data.Vigor = 0;
        Assert.Empty(Get(1,1440+1439));
    }

    [Fact]
    public async Task House_story_prerequisites_multistep_and_duplicate_callbacks_share_state()
    {
        var story = new HouseStoryProgress(player, sync, HouseStoryProgress.Puzzle);
        Assert.Null(await story.Advance(111, false));
        Assert.NotNull(await story.Advance(1, false));
        Assert.Null((await story.Advance(111, false))!["tbRewards"]);
        Assert.NotNull((await story.Advance(111, false))!["tbRewards"]);
        Assert.Null(await new HouseStoryProgress(player, sync, 156).Advance(111, false));
        Assert.Equal(8u, Value(1, 7));
        Assert.Equal(1u, Value(156, 335));
    }

    [Fact]
    public async Task Wish_needs_distinct_positions_and_a_complete_page_before_payment()
    {
        var story = new HouseStoryProgress(player, sync, HouseStoryProgress.Wish);
        Assert.Null(await story.Advance(101, true));
        story.OpenWish();
        Assert.False(story.SetPart(101,4,1));
        Assert.True(story.SetPart(101,1,1));
        Assert.True(story.SetPart(101,1,1));
        Assert.True(story.SetPart(101,2,1));
        Assert.Null(await story.Advance(101, true));
        Assert.Null(await story.Advance(102, true));
        Assert.True(story.SetPart(101,3,1));
        Assert.NotNull(await story.Advance(101, true));
        Assert.Null(await story.ClaimPage(1));
        Assert.NotNull(await story.Advance(102, true));
        var ids = JsonNode.Parse("[102,101,101,999]")!.AsArray();
        Assert.Equal(2,(await story.ClaimTasks(ids, false))!["tbID"]!.AsArray().Count);
        Assert.Null(await story.ClaimTasks(ids, false));
        Assert.NotNull(await story.ClaimPage(1));
        Assert.Null(await story.ClaimPage(1));
        Assert.Equal(12u,Value(1,7));
        Assert.Equal(2u,Value(180,3));
    }

    [Fact]
    public void Exchange_preserves_reserved_pieces_remainders_and_transferable_stock()
    {
        var house = new OfflineHouse(player, sync);
        house.RefreshPuzzle(21004);
        Assert.True(house.SaveLayout([new(0,1,1)]));
        RewardGrant.GetOrCreateAttr(player,101,3031).Val = 4 | (3u << 15);
        Assert.Equal(0u,house.ExchangeClips([(1,7)]));
        Assert.Equal(0u,house.ExchangeClips([(1,4),(1,2)]));
        Assert.Equal(0u,house.ExchangeClips([(1,4),(9,1)]));
        Assert.Equal(1u,house.ExchangeClips([(1,6)]));
        Assert.Equal(2u,Value(101,3031));
        Assert.Equal(1u | (1u << 15),Value(101,3039));
        Assert.Equal(0u,house.ExchangeClips([(1,6)]));
    }
}
