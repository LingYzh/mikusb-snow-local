using System.Net;
using System.Net.Sockets;

namespace MikuSB.Configuration;

/// <summary>Reserve once and pass the same socket to the listener, including when Windows chooses a port.</summary>
public static class LocalPortBinding
{
    public static bool Unavailable(SocketException error) =>
        error.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied;

    public static Socket Bind(IPAddress address, int preferred, bool adaptive, Func<int, bool> allowed)
    {
        if (!LocalEndpoint.IsPort(preferred))
            throw new ArgumentOutOfRangeException(nameof(preferred), $"Invalid local port {preferred}.");

        for (var offset = 0; offset <= (adaptive ? 32 : 0); offset++)
        {
            var port = preferred + offset;
            if (port > 65535 || !allowed(port)) continue;
            try { return BindExact(address, port); }
            catch (SocketException ex) when (adaptive && Unavailable(ex)) { }
        }
        if (!adaptive) throw new ArgumentException($"Local port {preferred} conflicts with a configured service.");

        for (var attempt = 0; attempt < 8; attempt++)
        {
            var socket = BindExact(address, 0);
            if (allowed(Port(socket))) return socket;
            socket.Dispose();
        }
        throw new InvalidOperationException($"No available local port for {address}:{preferred}.");
    }

    public static int Port(Socket socket) => ((IPEndPoint)socket.LocalEndPoint!).Port;

    public static Socket BindExact(IPAddress address, int port)
    {
        var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            socket.ExclusiveAddressUse = true;
            socket.Bind(new IPEndPoint(address, port));
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
