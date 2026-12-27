using System.Net;
using System.Net.Sockets;
using MikuSB.Configuration;

namespace MikuSB.TcpSharp;

public static class GamePortBinding
{
    public static Socket Start(GameServerConfig game, int http, int proxy, int https = LocalEndpoint.DefaultLoginPort)
    {
        var socket = LocalPortBinding.Bind(IPAddress.Parse(game.BindAddress), game.Port, game.AutoPort,
            port => LocalEndpoint.ValidGamePort(port, http, proxy) && port != https);
        Listen(socket);
        game.Port = LocalPortBinding.Port(socket);
        return socket;
    }

    public static Socket Open(IPAddress address, int port) => Listen(LocalPortBinding.BindExact(address, port));

    private static Socket Listen(Socket socket)
    {
        try { socket.Listen(100); return socket; }
        catch { socket.Dispose(); throw; }
    }
}
