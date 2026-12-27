using System.Net;
using System.Net.Sockets;
using MikuSB.Configuration;
using Xunit;

namespace MikuSB.GameServer.Tests.Network;

public sealed class LocalLoginTests
{
    private static LocalEndpoint Session(int port) => new(24130, 21500, 31444, port, "ready");

    [Fact]
    public async Task RequiresAReadyLocalProxy()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => LocalLogin.CheckAsync(Session(0)));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            LocalLogin.CheckAsync(Session(18889) with { Phase = "loading" }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChecksTheFixedLoginAliasWithNoApplicationData(bool accepted)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var pending = LocalLogin.CheckAsync(Session(((IPEndPoint)listener.LocalEndpoint).Port), stop.Token);
        using var connection = await listener.AcceptTcpClientAsync(stop.Token);
        using var stream = connection.GetStream();
        var greeting = new byte[3];
        await stream.ReadExactlyAsync(greeting, stop.Token);
        Assert.Equal(new byte[] { 5, 1, 0 }, greeting);
        await stream.WriteAsync(new byte[] { 5, 0 }, stop.Token);
        var request = new byte[10];
        await stream.ReadExactlyAsync(request, stop.Token);
        Assert.Equal(new byte[] { 5, 1, 0, 1, 127, 0, 0, 1 }, request[..8]);
        Assert.Equal(18443, (request[8] << 8) | request[9]);
        await stream.WriteAsync(new byte[] { 5, accepted ? (byte)0 : (byte)5, 0, 1, 0, 0, 0, 0, 0, 0 }, stop.Token);
        if (accepted) await pending;
        else await Assert.ThrowsAsync<IOException>(() => pending);
        Assert.Equal(0, await stream.ReadAsync(new byte[1], stop.Token));
    }

    [Fact]
    public async Task UnrelatedListenerCannotMasqueradeAsAReadyProxy()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var pending = LocalLogin.CheckAsync(Session(((IPEndPoint)listener.LocalEndpoint).Port), stop.Token);
        using var connection = await listener.AcceptTcpClientAsync(stop.Token);
        using var stream = connection.GetStream();
        await stream.ReadExactlyAsync(new byte[3], stop.Token);
        await stream.WriteAsync("HTTP"u8.ToArray(), stop.Token);
        await Assert.ThrowsAsync<IOException>(() => pending);
    }

    [Fact]
    public async Task ClosingTheLauncherCancelsAStalledProbe()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var pending = LocalLogin.CheckAsync(Session(((IPEndPoint)listener.LocalEndpoint).Port), stop.Token);
        using var connection = await listener.AcceptTcpClientAsync(stop.Token);
        await connection.GetStream().ReadExactlyAsync(new byte[3], stop.Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }
}
