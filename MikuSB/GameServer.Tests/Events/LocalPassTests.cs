using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Tests.Activity;
using MikuSB.Proto;
using MikuSB.Util;
using Xunit;

namespace MikuSB.GameServer.Tests.Events;

[Collection("Offline progress")]
public sealed class LocalPassTests(OfflineProgressData data)
{
    private static readonly DateTimeOffset Start = new(2026, 4, 9, 4, 0, 0, TimeSpan.FromHours(8));
    private static readonly BattlePassTimeExcel Period = new()
    {
        Id = 24, StartTime = "[202604090400]", EndTime = "[202605200400]"
    };

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(60)]
    public void Replay_preserves_all_original_window_boundaries(int cycle)
    {
        var shift = TimeSpan.FromDays(41 * cycle);
        foreach (var second in new[] { 0, 1, 41 * 86400 - 3601, 41 * 86400 - 3600, 41 * 86400 - 1 })
        {
            var source = Start.AddSeconds(second);
            Assert.Equal(source, LocalPassRewards.ReplayTime(Period, source + shift));
        }
        Assert.Equal(Start, LocalPassRewards.ReplayTime(Period, Start.AddDays(41) + shift));
    }

    [Fact]
    public void Malformed_and_future_windows_cannot_enable_purchases()
    {
        Assert.Null(LocalPassRewards.ReplayTime(Period, Start.AddSeconds(-1)));
        Assert.Null(LocalPassRewards.ReplayTime(Period, Start.AddYears(20)));
        Assert.Null(LocalPassRewards.ReplayTime(new BattlePassTimeExcel(), Start));
        Assert.Null(LocalPassRewards.ReplayTime(new BattlePassTimeExcel
            { StartTime = Period.EndTime, EndTime = Period.StartTime }, Start));
    }

    [Fact]
    public async Task Original_free_receipt_and_launch_options_share_one_ledger()
    {
        var player = data.NewPlayer();
        OfflineBattlePass.Refresh(player, null, OfflineActivityState.SignDay(Start.ToUnixTimeSeconds()));
        var snapshot = player.Data.Attrs.Select(a => (a.Gid, a.Sid, a.Val)).ToArray();
        var task = Assert.Single(LocalPassRewards.Options(player, "pass", Start));
        Assert.Equal(10001u, task.Id);
        Assert.Matches("^[A-Za-z0-9_-]{1,64}$", task.Key);
        Assert.Equal(snapshot, player.Data.Attrs.Select(a => (a.Gid, a.Sid, a.Val)));
        Assert.Empty(LocalPassRewards.Options(player, "other", Start));
        Assert.Empty(LocalPassRewards.Options(player, "pass", Start.AddDays(1)));
        var awards = OfflineBattlePass.ClaimTasks(player, new(), new(new System.Text.Json.Nodes.JsonArray(1u, 5001u)));
        Assert.Single(awards);
        var sync = new NtfSyncPlayer();
        Assert.Contains("失效", await LocalPassRewards.Claim(player, sync, "pass", task.Id, task.Key, Start));
        Assert.Empty(sync.Custom);
        Assert.Empty(LocalPassRewards.Options(player, "pass", Start));
    }

    [Fact]
    public async Task Additional_boxes_are_paid_ten_at_a_time_without_repeating_levels()
    {
        var player = data.NewPlayer();
        RewardGrant.GetOrCreateAttr(player, 25, 3).Val = 26_000;
        RewardGrant.GetOrCreateAttr(player, 25, 100).Val = 1;
        foreach (uint next in new uint[] { 11, 21, 26 })
        {
            Assert.Single(await OfflineBattlePass.ClaimLevels(player, new()));
            Assert.Equal(next, RewardGrant.GetOrCreateAttr(player, 25, 100).Val);
        }
        Assert.Empty(await OfflineBattlePass.ClaimLevels(player, new()));
    }

    [Fact]
    public void Invalid_training_state_does_not_create_milestones_or_replace_the_original()
    {
        var player = data.NewPlayer();
        foreach (var raw in new[] { "broken", "null", "{\"Weekly\":11}", "{\"SeasonClears\":4294967295}" })
        {
            player.SetStrAttr(OfflineState.ServerGroup, OfflineTrainingQuests.Slot, raw);
            Assert.Null(OfflineTrainingQuests.Read(player));
            Assert.Contains("无法读取", LocalPassRewards.Summary(player, Start));
            Assert.Equal(raw, Assert.Single(player.Data.StrAttrs).Val);
        }
    }
}
