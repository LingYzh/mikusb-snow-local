using System.Text.Json;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using Xunit;

namespace MikuSB.GameServer.Tests.Activity;

[Collection("Offline progress")]
public sealed class LocalRecordTests(OfflineProgressData data)
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;
    private static void Clear(PlayerInstance p, uint id, uint value = 1) =>
        RewardGrant.GetOrCreateAttr(p, OfflineActivityQuests.StageClearGroup, id).Val = value;

    [Fact]
    public void Unlocks_stars_skips_and_unrelated_counters_do_not_grant_milestones()
    {
        var p = data.NewPlayer();
        p.BuildPlayerAttr();
        Assert.Contains(p.Data.Attrs, a => a.Gid == 21 && a.Sid == 10101 && a.Val == 7);
        Assert.Contains(p.Data.Attrs, a => a.Gid == 22 && a.Sid == 10101 && a.Val == 1_700_000_000);
        foreach (var id in new uint[] { 10121, 256, 40525, 777777 }) Clear(p, id);
        Clear(p, 10101, 2);
        RewardGrant.GetOrCreateAttr(p, 0, 18).Val = 10_000;
        RewardGrant.GetOrCreateAttr(p, 0, 19).Val = uint.MaxValue;
        RewardGrant.GetOrCreateAttr(p, 24, 9502).Val = 4;
        var before = JsonSerializer.Serialize(p.Data);
        Assert.Empty(LocalRecordRewards.Options(p, "records", Now));
        Assert.Contains("首通 0 关", LocalRecordRewards.Summary(p, Now));
        Assert.Contains("塔防 4 次", LocalRecordRewards.Summary(p, Now));
        Assert.Equal(before, JsonSerializer.Serialize(p.Data));
    }

    [Fact]
    public async Task Options_are_tied_to_player_milestone_and_current_progress()
    {
        var p = data.NewPlayer();
        var other = data.NewPlayer();
        Clear(p, 10101);
        Clear(other, 10101);
        var first = Assert.Single(LocalRecordRewards.Options(p, "records", Now));
        Assert.Equal(101u, first.Id);
        Assert.Matches("^[0-9A-Za-z_-]{1,64}$", first.Key);
        Assert.Empty(LocalRecordRewards.Options(p, "welcome", Now));
        Clear(p, 10102);
        Assert.Equal(2, LocalRecordRewards.Clears(p));
        Assert.NotEqual(first.Key, Assert.Single(LocalRecordRewards.Options(p, "records", Now)).Key);
        var sync = new NtfSyncPlayer();
        var before = JsonSerializer.Serialize(p.Data);
        foreach (var test in new[] { (p, "records", 101u), (other, "records", 101u),
                     (p, "records", 102u), (p, "records", 1u), (p, "records", uint.MaxValue), (p, "pass", 101u) })
            await LocalRecordRewards.Claim(test.Item1, sync, test.Item2, test.Item3, first.Key, Now);
        Assert.Equal(0, sync.CalculateSize());
        Assert.Equal(before, JsonSerializer.Serialize(p.Data));
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("001")]
    [InlineData("256")]
    [InlineData("{")]
    [InlineData("null")]
    public async Task Invalid_receipts_are_preserved_and_never_reopened(string raw)
    {
        var p = data.NewPlayer();
        Clear(p, 10101);
        var choice = Assert.Single(LocalRecordRewards.Options(p, "records", Now));
        p.SetStrAttr(OfflineState.ServerGroup, LocalRecordRewards.Slot, raw);
        var before = JsonSerializer.Serialize(p.Data);
        Assert.Empty(LocalRecordRewards.Options(p, "records", Now));
        Assert.Contains("异常", LocalRecordRewards.Summary(p, Now));
        var sync = new NtfSyncPlayer();
        Assert.Contains("异常", await LocalRecordRewards.Claim(p, sync, "records", choice.Id, choice.Key, Now));
        Assert.Equal(before, JsonSerializer.Serialize(p.Data));
        Assert.Equal(0, sync.CalculateSize());
    }
}
