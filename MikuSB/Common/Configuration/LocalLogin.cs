using System.IO;
using System.Net;
using System.Net.Sockets;

namespace MikuSB.Configuration;

/// <summary>Check the game-local SOCKS path without sending an account or invoking a login API.</summary>
public static class LocalLogin
{
    public static async Task CheckAsync(LocalEndpoint session, CancellationToken cancel = default)
    {
        if (!session.Ready || !LocalEndpoint.IsPort(session.ProxyPort))
            throw new InvalidOperationException("本机登录代理未就绪，请检查代理开关并重启本地服务。");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        using var client = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        try
        {
            var token = timeout.Token;
            await client.ConnectAsync(IPAddress.Loopback, session.ProxyPort, token).ConfigureAwait(false);
            using var stream = client.GetStream();

            // SOCKS5, no credentials. Exercise the same fixed loopback alias as the login SDK.
            await stream.WriteAsync(new byte[] { 5, 1, 0 }, token).ConfigureAwait(false);
            var reply = new byte[10];
            await stream.ReadExactlyAsync(reply.AsMemory(0, 2), token).ConfigureAwait(false);
            if (reply[0] != 5 || reply[1] != 0) throw new IOException("本机代理握手失败。");
            const int alias = 18443;
            await stream.WriteAsync(new byte[] { 5, 1, 0, 1, 127, 0, 0, 1, alias >> 8, alias & 255 }, token)
                .ConfigureAwait(false);
            await stream.ReadExactlyAsync(reply, token).ConfigureAwait(false);
            if (reply[0] != 5 || reply[1] != 0 || reply[3] != 1)
                throw new IOException("本机代理未能建立登录连接。");
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new TimeoutException($"本地登录回环超时。请检查代理 {session.ProxyPort} 和登录端口 {session.HttpsPort}。");
        }
        catch (Exception ex) when (ex is SocketException or IOException)
        {
            throw new IOException($"登录回环连接失败。代理 {session.ProxyPort} → 登录 {session.HttpsPort}。{ex.Message}");
        }
    }
}
