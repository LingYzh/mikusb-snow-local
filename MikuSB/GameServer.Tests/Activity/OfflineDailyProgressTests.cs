using System.Text.Json;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.Packet.Send.Friend;
using MikuSB.Proto;
using Xunit;

namespace MikuSB.GameServer.Tests.Activity;

[Collection("Offline progress")]
public sealed class OfflineDailyProgressTests(OfflineProgressData data)
{
    private readonly PlayerInstance player = data.NewPlayer();
    private readonly NtfSyncPlayer sync = new();
    private readonly uint today = OfflineActivityState.SignDayNow();

    private uint Value(uint gid, uint sid) =>
        player.Data.Attrs.SingleOrDefault(a => a.Gid == gid && a.Sid == sid)?.Val ?? 0;

    private void Record(uint type, uint key = 0, uint amount = 1) =>
        OfflineActivityQuests.RecordEvent(player, sync, type, key, amount);

    private Task<IReadOnlyList<uint[]>> Claim(params uint[] ids) =>
        OfflineActivityQuests.Claim(player, sync, GameData.ActivityData[96], ids);

    [Fact]
    public async Task Five_distinct_daily_completions_award_once_across_single_and_batch_claims()
    {
        Assert.True(OfflineDailyMissions.Refresh(player, sync));
        Assert.Equal(12001u, Value(50, 963));
        Record(195);
        Record(195);
        Record(8);
        Record(60, 2);
        Assert.Equal(0u, Value(50, 967));
        Assert.Empty(await Claim(12007, 12007, 99000, 12101));
        Assert.Equal(3u, Value(7, 12007));
        Record(4, 4, 149);
        Assert.Empty(await Claim(12101));
        Record(4, 4);
        Assert.Equal(12101u, Value(50, 967));
        Assert.Empty(await Claim(12007, 9999));
        Assert.Equal(2, (await Claim(12009, 12101, 12101)).Count);
        Assert.Equal(20u, Value(1, 5));
        Assert.Equal(2000u, Value(1, 7));
        Assert.Equal(1u, Value(50, 968));
        Assert.Empty(await Claim(12001, 12010));
        Assert.Equal(20u, Value(1, 5));
        Assert.False(OfflineDailyMissions.Refresh(player, sync));
        Assert.Empty(await OfflineActivityQuests.Claim(player, sync, GameData.ActivityData[170], [12009]));
    }

    [Fact]
    public async Task Rollover_keeps_extra_history_and_clears_daily_flags_before_the_first_new_event()
    {
        Record(120);
        Record(8);
        Record(68);
        Record(4, 3, 10000);
        Assert.Equal(2, (await Claim(12005)).Count);
        RewardGrant.GetOrCreateAttr(player, 10009, 96).Val = today - 1;
        Record(4, 3, 3000);
        Assert.Equal(6000u, Value(7, 12005));
        Assert.Equal(0u, Value(50, 968));
        Assert.Equal(0u, Value(50, 964));
        Assert.Equal(2u, Value(7, 12001));
        Assert.False(OfflineActivityQuests.IsFinished(player, 12005));
        Assert.True(OfflineDailyMissions.IsExtraFinished(player, 12005));
        Assert.Equal(2u, Value(7, 1509));
        OfflineDailyMissions.SyncPage(player, sync, extra: true);
        Assert.Equal(20000u, sync.Custom[player.ToShiftedAttrKey(7, 12005)]);
        OfflineDailyMissions.SyncPage(player, sync, extra: false);
        Assert.Equal(6000u, sync.Custom[player.ToPackedAttrKey(7, 12005)]);
        Assert.Empty(await Claim(12005));
        Record(120);
        Assert.True(OfflineActivityQuests.IsFinished(player, 1509));
    }

    [Fact]
    public async Task Execution_rewards_include_only_earned_tiers_and_the_last_one_completes_the_mission()
    {
        Record(14, 1, 5);
        Record(4, 3, 80);
        Assert.Equal(0u, Value(2, 106));
        var groups = await OfflineDailyAchievements.Claim(player, sync, [101, 102, 102, 201], [1, 1, 2, 99]);
        Assert.Equal(3, groups.Count);
        Assert.Equal(30u, Value(8, 1));
        Assert.Equal(1u, Value(8, 10));
        Assert.Equal(0u, Value(8, 11));
        Assert.Equal(40, player.Data.Exp);
        Assert.Equal(0u, Value(7, 12102));
        Record(4, 4, 60);
        Assert.Equal(2, (await OfflineDailyAchievements.Claim(player, sync, [106], [2])).Count);
        Assert.Equal(5u, Value(1, 5));
        Assert.Equal(2u, Value(7, 12102));
        Assert.Empty(await OfflineDailyAchievements.Claim(player, sync, [101, 106], [1, 2]));
        Assert.Equal(5u, Value(1, 5));
        RewardGrant.GetOrCreateAttr(player, 10009, 96).Val = today - 1;
        Assert.Empty(await OfflineDailyAchievements.Claim(player, sync, [102], [2]));
        Assert.Equal(0u, Value(8, 1));
        Assert.Equal(0u, Value(2, 102));
        Assert.Equal(0u, Value(8, 11));
    }

    [Fact]
    public void Local_friend_is_distinct_and_vigor_is_per_account_and_per_day()
    {
        var profiles = PlayerProfileArray.Parser.ParseFrom(new PacketNtfUpdateFriend(player).Body).List;
        Assert.Equal(2, profiles.Count);
        Assert.Equal((ulong)player.Uid, profiles[0].Pid);
        var id = profiles[1].Pid;
        var req = new IDArray { Ids = { id, id } };
        Assert.False(OfflineFriendVigor.Apply(player, sync, new IDArray { Ids = { profiles[0].Pid } }, false, today));
        Assert.True(OfflineFriendVigor.Apply(player, sync, req, false, today));
        Assert.True(OfflineActivityQuests.IsFinished(player, 12003));
        Assert.False(OfflineFriendVigor.Apply(player, sync, req, false, today));
        Assert.True(OfflineFriendVigor.Apply(player, sync, req, true, today));
        Assert.False(OfflineFriendVigor.Apply(player, sync, req, true, today));
        Assert.Equal(242u, player.Data.Vigor);
        Assert.Equal(2u, Value(71, 1));
        Assert.True(OfflineFriendVigor.Status(player, today).List.Single().ReturnVigor);
        Assert.False(OfflineFriendVigor.Status(data.NewPlayer(), today).List.Single().VigorGot);
        Assert.True(OfflineFriendVigor.Apply(player, sync, req, true, today + 1));
        Assert.Equal(244u, player.Data.Vigor);
        Assert.Equal(2u, Value(71, 1));
    }

    [Theory]
    [InlineData("""{"tbIdList":[-1,0,"12",3.5,{},"bad",4294967296,14]}""", 2)]
    [InlineData("""{"tbIdList":{}}""", 0)]
    [InlineData("null", 0)]
    public void Client_id_lists_skip_malformed_entries_without_aborting_the_batch(string json, int count)
    {
        using var document = JsonDocument.Parse(json);
        var ids = ActivityRequestParser.ReadIds(document.RootElement, "tbIdList").ToArray();
        Assert.Equal(count, ids.Length);
        Assert.All(ids, id => Assert.True(id is 12 or 14));
    }
}
