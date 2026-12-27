using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Tests.Activity;
using MikuSB.Proto;
using Xunit;

namespace MikuSB.GameServer.Tests.Player;

[Collection("Offline progress")]
public sealed class PlayerVigorTests(OfflineProgressData fixture)
{
    private readonly PlayerInstance player = fixture.NewPlayer();
    private readonly NtfSyncPlayer sync = new();
    private const uint Start = 1700000000;

    private void Check(uint balance, uint stamp)
    {
        player.SyncVigor(sync);
        Assert.Equal(balance, player.Data.Vigor);
        Assert.Equal(balance, sync.Core[(uint)PlayerCoreAttribute.Vigor]);
        Assert.Equal(stamp, sync.Core[(uint)PlayerCoreAttribute.VigorTime]);
    }

    [Fact]
    public void Charges_preserve_the_running_interval_and_relog_credits_only_whole_points()
    {
        Assert.False(player.RefreshVigor(Start - 1));
        player.SpendVigor(5, sync, Start);
        Assert.Equal(Start, sync.Core[(uint)PlayerCoreAttribute.VigorTime]);
        player.SpendVigor(2, sync, Start + 301);
        Check(233, Start);
        Assert.False(player.RefreshVigor(Start + 359));
        Assert.True(player.RefreshVigor(Start + 360));
        Check(234, Start + 360);
        Assert.False(player.RefreshVigor(Start + 360));

        var loggedIn = new PlayerInstance(player.Data) { Uid = player.Uid };
        Assert.True(loggedIn.RefreshVigor(Start + 1085));
        loggedIn.SyncVigor(sync);
        Assert.Equal(236u, sync.Core[(uint)PlayerCoreAttribute.Vigor]);
        Assert.Equal(Start + 1080, sync.Core[(uint)PlayerCoreAttribute.VigorTime]);
        Assert.True(loggedIn.RefreshVigor(uint.MaxValue));
        Assert.Equal(240u, loggedIn.Data.Vigor);
        Assert.DoesNotContain(player.Data.StrAttrs, a => a.Gid == OfflineState.ServerGroup && a.Sid == PlayerInstance.VigorSlot);
        Assert.False(loggedIn.RefreshVigor(uint.MaxValue));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("invalid")]
    [InlineData("1700000001")]
    [InlineData("4294967296")]
    public void Missing_or_invalid_stamps_start_now_without_granting_free_vigor(string? raw)
    {
        player.Data.Vigor = 2;
        if (raw != null) player.SetStrAttr(OfflineState.ServerGroup, PlayerInstance.VigorSlot, raw);
        Assert.True(player.RefreshVigor(Start));
        Check(2, Start);
        Assert.True(player.RefreshVigor(Start - 5));
        Check(2, Start - 5);
        Assert.False(player.RefreshVigor(Start + 354));
        Assert.True(player.RefreshVigor(Start + 355));
        Check(3, Start + 355);
    }

    [Fact]
    public void Bonus_vigor_is_preserved_and_time_at_or_above_cap_never_counts_toward_the_next_charge()
    {
        player.Data.Vigor = 200;
        player.RefreshVigor(Start);
        player.Data.Vigor += 100;
        Assert.True(player.RefreshVigor(Start + 359));
        Check(300, 0);
        player.SpendVigor(60, sync, Start + 720);
        Check(240, 0);
        player.SpendVigor(1, sync, Start + 900);
        Check(239, Start + 900);
        Assert.Throws<InvalidOperationException>(() => player.SpendVigor(240, sync, Start + 901));
        Check(239, Start + 900);
        Assert.True(player.RefreshVigor(Start + 1260));
        Check(240, 0);
    }
}
