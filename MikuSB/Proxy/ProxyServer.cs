using System.Buffers;
using System.Net;
using System.Net.Sockets;
using MikuSB.Configuration;
using MikuSB.Util;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace MikuSB.Proxy;

public sealed class ProxyServer(
    IOptions<ProxyOptions> options,
    Logger logger) : BackgroundService
{
    private const string ListenAddress = "127.0.0.1";
    private const int DefaultSocksPort = LocalEndpoint.DefaultProxyPort;

    private static readonly string[] TargetDomains =
    [
        "amazingseasuncdn.com",
        "amazingseasun.com",
        "seasungames.com",
        "snowbreak-game.com",
        "xoyo.games",
        "xoyo.com",
        "xgsdk.com",
        "cbjq.com",
        "xoyocdn.com",
        "yo.games",
        "qcloud.com",
        "xqdata.xoyo.games",
        "tencentcs.com"
    ];

    private readonly ProxyOptions _options = options.Value;
    private Socket? _listener;

    internal static Socket OpenListener(ConfigContainer cfg, ProxyOptions proxy)
    {
        var socket = LocalPortBinding.Bind(IPAddress.Parse(ListenAddress), proxy.Port, true,
            p => !LocalEndpoint.IsLoginAlias(p) && p != cfg.HttpServer.Port && p != cfg.HttpServer.HttpsPort &&
                 p != cfg.GameServer.Port && p is not (5100 or 5200 or 5201 or 21000 or 21001));
        try
        {
            socket.Listen();
            proxy.Port = LocalPortBinding.Port(socket);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        if (_options.Enabled)
        {
            _listener = OpenListener(ConfigManager.Config, _options);
            logger.Info($"MikuSB SOCKS5 proxy listening on {ListenAddress}:{_options.Port}");
        }
        return base.StartAsync(cancellationToken);
    }

    public override void Dispose()
    {
        base.Dispose();
        _listener?.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        if (_listener is not { } listener) return;
        var port = _options.Port;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var client = await listener.AcceptAsync(cancellationToken);
                _ = HandleClientAsync(client, port, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (SocketException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private async Task HandleClientAsync(Socket client, int listenPort, CancellationToken cancellationToken)
    {
        using (client)
        {
            try
            {
                using var clientStream = new NetworkStream(client);
                await NegotiateAsync(clientStream, cancellationToken);
                var request = await ReadConnectRequestAsync(clientStream, cancellationToken);
                if (request is null)
                    return;

                using var upstream = new TcpClient();
                var destination = ResolveDestination(request, listenPort);

                await upstream.ConnectAsync(destination.Host, destination.Port, cancellationToken);
                await SendConnectReplyAsync(clientStream, success: true, cancellationToken);

                if (ConfigManager.Config.HttpServer.EnableLog)
                    logger.Info($"SOCKS: {request.Host}:{request.Port} -> {destination.Host}:{destination.Port}");

                using var upstreamStream = upstream.GetStream();
                await TunnelAsync(clientStream, upstreamStream, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception ex) when (ex is IOException or SocketException)
            {
                if (ConfigManager.Config.HttpServer.EnableLog)
                    logger.Warn($"SOCKS client failed: {ex.Message}");
            }
            catch (Exception ex)
            {
                logger.Warn($"SOCKS client failed: {ex}");
            }
        }
    }

    private async Task NegotiateAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var header = new byte[2];
        await ReadExactAsync(stream, header, cancellationToken);

        if (header[0] != 0x05)
            throw new IOException("Unsupported SOCKS version");

        var methods = new byte[header[1]];
        if (methods.Length > 0)
            await ReadExactAsync(stream, methods, cancellationToken);

        await stream.WriteAsync(new byte[] { 0x05, 0x00 }, cancellationToken);
    }

    private async Task<SocksRequest?> ReadConnectRequestAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var header = new byte[4];
        await ReadExactAsync(stream, header, cancellationToken);

        if (header[0] != 0x05)
            throw new IOException("Invalid SOCKS request");

        if (header[1] != 0x01)
        {
            await SendConnectReplyAsync(stream, success: false, cancellationToken);
            return null;
        }

        var host = header[3] switch
        {
            0x01 => new IPAddress(await ReadBytesAsync(stream, 4, cancellationToken)).ToString(),
            0x03 => await ReadDomainAsync(stream, cancellationToken),
            0x04 => new IPAddress(await ReadBytesAsync(stream, 16, cancellationToken)).ToString(),
            _ => throw new IOException("Unsupported address type")
        };

        var portBytes = await ReadBytesAsync(stream, 2, cancellationToken);
        var port = (portBytes[0] << 8) | portBytes[1];
        return new SocksRequest(host, port);
    }

    private static async Task<string> ReadDomainAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var length = await ReadBytesAsync(stream, 1, cancellationToken);
        var domain = await ReadBytesAsync(stream, length[0], cancellationToken);
        return System.Text.Encoding.ASCII.GetString(domain);
    }

    private (string Host, int Port) ResolveDestination(SocksRequest request, int listenPort)
    {
        if (IsSelfReference(request.Host, request.Port, listenPort))
            throw new IOException("Proxy self-reference detected");

        if (request.Port is 5100 or 5200 or 5201 or 21000 or 21001)
            return ("127.0.0.1", ConfigManager.Config.GameServer.Port);

        // Some clients resolve the local login name before reaching SOCKS. Never
        // forward those fixed loopback aliases back to an obsolete portproxy.
        if (LocalEndpoint.IsLoginAlias(request.Port) && IsLocalHost(request.Host))
            return ("127.0.0.1", ConfigManager.Config.HttpServer.HttpsPort);

        if (IsVpnFakeIp(request.Host) && request.Port is 80 or 443)
            return ("127.0.0.1", request.Port == 80 ? ConfigManager.Config.HttpServer.Port : ConfigManager.Config.HttpServer.HttpsPort);

        if (IsOfficialGameIp(request.Host))
            return ("127.0.0.1", ConfigManager.Config.GameServer.Port);

        if (!ShouldRedirect(request.Host) && !IsVpnFakeIp(request.Host))
            return (request.Host, request.Port);

        return ("127.0.0.1", request.Port switch
        {
            80 => ConfigManager.Config.HttpServer.Port,
            443 or 893 or 11443 or 13443 or 18443 or 19443 or 31443 => ConfigManager.Config.HttpServer.HttpsPort,
            5100 or 5200 or 5201 or 21000 or 21001 => ConfigManager.Config.GameServer.Port,
            _ => ConfigManager.Config.HttpServer.HttpsPort
        });
    }

    private static bool IsOfficialGameIp(string host)
    {
        if (!IPAddress.TryParse(host, out var address))
            return false;
        var bytes = address.GetAddressBytes();
        if (bytes.Length != 4)
            return false;
        return (bytes[0] == 42 && bytes[1] == 192)
            || (bytes[0] == 124 && bytes[1] == 156)
            || (bytes[0] == 43 && bytes[1] == 129)
            || (bytes[0] == 150 && bytes[1] == 109);
    }

    private static bool IsVpnFakeIp(string host)
    {
        if (!IPAddress.TryParse(host, out var address))
            return false;
        var bytes = address.GetAddressBytes();
        return bytes.Length == 4 && bytes[0] == 198 && (bytes[1] == 18 || bytes[1] == 19);
    }

    private static bool ShouldRedirect(string host)
    {
        foreach (var domain in TargetDomains)
        {
            if (host.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static bool IsLocalHost(string host) =>
        host is "127.0.0.1" or "::1" || host.Equals("localhost", StringComparison.OrdinalIgnoreCase);

    private bool IsSelfReference(string host, int port, int listenPort)
    {
        if (port != listenPort && port != _options.Port && port != DefaultSocksPort)
            return false;

        return IsLocalHost(host);
    }

    private static async Task SendConnectReplyAsync(NetworkStream stream, bool success, CancellationToken cancellationToken)
    {
        var reply = success
            ? new byte[] { 0x05, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }
            : new byte[] { 0x05, 0x05, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };
        await stream.WriteAsync(reply, cancellationToken);
    }

    private static async Task TunnelAsync(NetworkStream clientStream, NetworkStream upstreamStream, CancellationToken cancellationToken)
    {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var upstreamToClient = CopyAsync(upstreamStream, clientStream, linkedCts.Token);
        var clientToUpstream = CopyAsync(clientStream, upstreamStream, linkedCts.Token);

        await Task.WhenAny(upstreamToClient, clientToUpstream);
        linkedCts.Cancel();

        try
        {
            await Task.WhenAll(upstreamToClient, clientToUpstream);
        }
        catch (OperationCanceledException)
        {
        }
        catch (IOException)
        {
        }
    }

    private static async Task CopyAsync(Stream source, Stream destination, CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(16 * 1024);
        try
        {
            while (true)
            {
                var bytesRead = await source.ReadAsync(buffer, cancellationToken);
                if (bytesRead <= 0)
                    break;

                await destination.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
                await destination.FlushAsync(cancellationToken);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static async Task<byte[]> ReadBytesAsync(Stream stream, int length, CancellationToken cancellationToken)
    {
        var buffer = new byte[length];
        await ReadExactAsync(stream, buffer, cancellationToken);
        return buffer;
    }

    private static async Task ReadExactAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var bytesRead = await stream.ReadAsync(buffer.AsMemory(offset), cancellationToken);
            if (bytesRead <= 0)
                throw new IOException("Unexpected EOF");
            offset += bytesRead;
        }
    }

    private sealed record SocksRequest(string Host, int Port);
}
