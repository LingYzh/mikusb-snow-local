using System.Net;
using System.Net.Sockets;
using MikuSB.Configuration;
using MikuSB.TcpSharp;
using Xunit;

namespace MikuSB.GameServer.Tests.Network;

public sealed class LocalPortTests
{
    private static readonly IPAddress Address = IPAddress.Loopback;

    [Fact]
    public void AutoModeKeepsTheActualListenerAndAvoidsUnrelatedSockets()
    {
        using var other = GamePortBinding.Open(Address, 0);
        var preferred = LocalPortBinding.Port(other);
        var options = new GameServerConfig { BindAddress = "127.0.0.1", Port = preferred };
        using var active = GamePortBinding.Start(options, 21500, 18888);
        Assert.NotEqual(preferred, options.Port);
        Assert.Equal(options.Port, LocalPortBinding.Port(active));
        Assert.Throws<SocketException>(() => LocalPortBinding.BindExact(Address, options.Port));
        Assert.Equal(preferred, LocalPortBinding.Port(other));
    }

    [Fact]
    public void ManualModeLeavesOtherListenersAlone()
    {
        using var other = GamePortBinding.Open(Address, 0);
        var preferred = LocalPortBinding.Port(other);
        var options = new GameServerConfig { BindAddress = "127.0.0.1", Port = preferred, AutoPort = false };
        var error = Record.Exception(() => { using var unexpected = GamePortBinding.Start(options, 21500, 18888); });
        if (LocalEndpoint.ValidGamePort(preferred, 21500, 18888)) Assert.IsType<SocketException>(error);
        else Assert.IsType<ArgumentException>(error);
        Assert.Equal(preferred, options.Port);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1023)]
    [InlineData(65536)]
    [InlineData(-20)]
    public void InvalidPreferenceFailsBeforeBinding(int preferred) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => LocalPortBinding.Bind(Address, preferred, true, _ => true));

    [Theory]
    [InlineData(11443)]
    [InlineData(13443)]
    [InlineData(18443)]
    [InlineData(19443)]
    [InlineData(31443)]
    [InlineData(18888)]
    [InlineData(21500)]
    public void LoginHttpAndProxyPortsCannotBeFixedGamePorts(int preferred) =>
        Assert.False(LocalEndpoint.ValidGamePort(preferred, 21500, 18888));

    [Fact]
    public void SkipReservedRangeAndUseAnOsAllocatedPort()
    {
        using var active = LocalPortBinding.Bind(Address, 65535, true, port=>port < 65535);
        Assert.InRange(LocalPortBinding.Port(active), 1024, 65534);
    }

    [Fact]
    public void KernelFallbackRejectsDisallowedPortsAndHasABoundedRetryCount() =>
        Assert.Throws<InvalidOperationException>(() => LocalPortBinding.Bind(Address, 24130, true, _ => false));

    [Fact]
    public void DiscoveryIsScopedToTheInstallation()
    {
        var path = Path.Combine(Path.GetTempPath(), "Snow", "Server");
        Assert.Equal(LocalEndpoint.Channel(path), LocalEndpoint.Channel(path + Path.DirectorySeparatorChar));
        Assert.NotEqual(LocalEndpoint.Channel(path), LocalEndpoint.Channel(path + "Other"));
    }
}
