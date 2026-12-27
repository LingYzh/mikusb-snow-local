using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Server.Kestrel.Transport.Sockets;
using MikuSB.Configuration;

namespace MikuSB.SdkServer;

/// <summary>Keep mandatory sockets reserved until Kestrel takes ownership.</summary>
internal sealed class SdkBindings : IDisposable
{
    private readonly Dictionary<IPEndPoint, Socket> _pending = [];
    public IPAddress Address { get; }
    public int Http { get; }
    public int Https { get; }

    public SdkBindings(ConfigContainer config)
    {
        var web = config.HttpServer;
        Address = IPAddress.Parse(web.BindAddress);
        bool Available(int port) =>
            port != config.GameServer.Port && (!config.Proxy.Enabled || port != config.Proxy.Port)
            && port is not (5100 or 5200 or 5201 or 21000 or 21001 or LocalEndpoint.DefaultProxyPort);
        try
        {
            Https = web.HttpsPort = Reserve(LocalPortBinding.Bind(Address, web.HttpsPort, true,
                p => Available(p) && p != web.Port && (!LocalEndpoint.IsLoginAlias(p) || p == LocalEndpoint.DefaultLoginPort)));
            Http = web.Port = Reserve(LocalPortBinding.Bind(Address, web.Port, true,
                p => Available(p) && p != web.HttpsPort && !LocalEndpoint.IsLoginAlias(p)));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private int Reserve(Socket socket)
    {
        var endpoint = (IPEndPoint)socket.LocalEndPoint!;
        _pending.Add(endpoint, socket);
        return endpoint.Port;
    }

    public Socket Take(EndPoint endpoint) =>
        endpoint is IPEndPoint ip && _pending.Remove(ip, out var socket)
            ? socket : SocketTransportOptions.CreateDefaultBoundListenSocket(endpoint);

    public void Dispose()
    {
        foreach (var socket in _pending.Values) socket.Dispose();
        _pending.Clear();
    }
}
