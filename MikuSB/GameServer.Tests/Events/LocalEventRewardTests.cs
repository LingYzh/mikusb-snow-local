using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Tests.Activity;
using MikuSB.Proto;
using Xunit;

namespace MikuSB.GameServer.Tests.Events;

[Collection("Offline progress")]
public sealed class LocalEventRewardTests(OfflineProgressData data)
{
    [Fact]
    public void Training_saturates_the_daily_objective_without_an_inactive_return_or_coop_credit()
    {
        var player = data.NewPlayer();
        var sync = new NtfSyncPlayer();
        LocalEventRewards.RecordTraining(player, sync);
        LocalEventRewards.RecordTraining(player, sync);
        Assert.Equal(2u, OfflineActivityQuests.ReadProgress(player, 12103));
        Assert.Contains(player.Data.Attrs, a => a.Gid == 50 && a.Val == 12103);
        Assert.DoesNotContain(player.Data.Attrs, a => a.Gid == 23 || a.Gid == 7 && a.Sid is 4115 or 7437);
        Assert.NotEmpty(sync.Custom);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("{}")]
    [InlineData("null")]
    public async Task A_damaged_private_ledger_cannot_create_a_new_welcome_claim(string raw)
    {
        var player = data.NewPlayer();
        player.SetStrAttr(OfflineState.ServerGroup, 515, raw);
        var sync = new NtfSyncPlayer();
        var now = DateTimeOffset.UtcNow;
        Assert.Empty(LocalEventRewards.Options(player, "welcome", now));
        await LocalEventRewards.Claim(player, sync, "welcome", 1, "welcome", now);
        Assert.Equal(raw, player.Data.StrAttrs.Single(a => a.Gid == OfflineState.ServerGroup && a.Sid == 515).Val);
        Assert.Empty(sync.Custom);
        Assert.Empty(sync.Items);
    }

    [Fact]
    public async Task Unopened_story_and_unknown_actions_do_not_mutate_or_invent_progress()
    {
        var player = data.NewPlayer();
        var sync = new NtfSyncPlayer();
        var now = DateTimeOffset.UtcNow;
        var count = player.Data.Attrs.Count;
        foreach (var action in new[] { "wish", "not_an_event" })
        {
            Assert.Empty(LocalEventRewards.Options(player, action, now));
            await LocalEventRewards.Claim(player, sync, action, 101, "wish", now);
        }
        Assert.Equal(count, player.Data.Attrs.Count);
        Assert.DoesNotContain(player.Data.StrAttrs, a => a.Gid == OfflineState.ServerGroup && a.Sid == 515);
        Assert.Empty(sync.Custom);
    }
}
