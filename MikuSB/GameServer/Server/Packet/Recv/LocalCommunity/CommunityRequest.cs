using Google.Protobuf;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using MikuSB.TcpSharp;
using System.Text.Json;

namespace MikuSB.GameServer.Server.Packet.Recv.LocalCommunity;

internal abstract class CommunityRequest(int response) : Handler
{
    internal int Response { get; } = response;
    internal virtual IMessage Failure => new SimpleBoolean();
    internal abstract ValueTask<IMessage> Execute(PlayerInstance player, byte[] data);

    internal async ValueTask<IMessage> Reply(Connection connection, byte[] data)
    {
        if (CommunityLogin.Active(connection) is not { } player || data.Length > 64 * 1024) return Failure;
        try
        {
            return await Execute(player, data);
        }
        catch (Exception e) when (e is InvalidProtocolBufferException or JsonException or FormatException)
        {
            // Never report a successful mutation when the request or private ledger is unreadable.
            return Failure;
        }
    }

    internal BasePacket Receipt(IMessage reply)
    {
        // Proto3 normally elides a default scalar. Keep the field present on denials so a
        // native consumer can distinguish a negative result from a bodyless acknowledgment.
        if (reply is SimpleBoolean { Data: false } or SimpleUint { Data: 0 })
            return new BasePacket((ushort)Response, [8, 0]);
        var packet = new BasePacket((ushort)Response);
        packet.SetData(reply);
        return packet;
    }

    public sealed override async Task OnHandle(Connection connection, byte[] data, ushort seqNo)
    {
        var reply = await Reply(connection, data);
        await connection.SendPacket(Receipt(reply));
    }
}
