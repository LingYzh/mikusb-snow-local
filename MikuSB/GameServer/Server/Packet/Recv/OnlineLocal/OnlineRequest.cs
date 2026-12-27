using Google.Protobuf;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using MikuSB.TcpSharp;
using System.Text.Json;

namespace MikuSB.GameServer.Server.Packet.Recv.OnlineLocal;

internal sealed class OnlineReply(IMessage body)
{
    internal sealed record Dispatch(PlayerInstance Target, int Opcode, IMessage Message);
    internal IMessage Body { get; set; } = body;
    internal List<Dispatch> Messages { get; } = [];

    internal void Notify(PlayerInstance player, int opcode, IMessage message) =>
        Messages.Add(new Dispatch(player, opcode, message));

    internal BasePacket Packet(int response)
    {
        var packet = new BasePacket((ushort)response);
        packet.SetData(Body);
        return packet;
    }
}

internal abstract class OnlineRequest(int request, int response) : Handler
{
    private static readonly LocalRooms Rooms = new();
    internal int Response => response;

    private IMessage Failure() => request switch
    {
        CmdIds.ReqRankList => new RankList(),
        CmdIds.ReqRank => new RankInfo(),
        CmdIds.ReqRoomStart => new RspRoomStart(),
        CmdIds.ReqChangeWorldChannel or CmdIds.ReqOnlineRoomReconnect or CmdIds.ReqOnlineRoomStart =>
            new SimpleUint(),
        _ => new SimpleBoolean()
    };

    internal OnlineReply Route(LocalRooms rooms, PlayerInstance? actor, byte[] data,
        IReadOnlyDictionary<int, PlayerInstance> active)
    {
        if (actor == null || actor.Uid <= 0 || actor.Uid != actor.Data.Uid || data.Length > 8192 ||
            !ReferenceEquals(active.GetValueOrDefault(actor.Uid), actor)) return new OnlineReply(Failure());
        try
        {
            if (request == CmdIds.ReqRankList)
                return new OnlineReply(OnlineRanks.List(actor, SimpleString.Parser.ParseFrom(data).Data));
            if (request == CmdIds.ReqRank)
                return new OnlineReply(OnlineRanks.Query(actor, StringArray.Parser.ParseFrom(data)));
            lock (LocalFriends.Gate)
                return rooms.Apply(actor, request, data, active);
        }
        catch (Exception ex) when (ex is InvalidProtocolBufferException or JsonException or FormatException)
        {
            return new OnlineReply(Failure());
        }
    }

    public sealed override async Task OnHandle(Connection connection, byte[] data, ushort seqNo)
    {
        Dictionary<int, PlayerInstance> active = [];
        var actor = CommunityLogin.Active(connection);
        if (actor != null)
        {
            if (request is CmdIds.ReqRank or CmdIds.ReqRankList) active[actor.Uid] = actor;
            else
            {
                lock (Listener.Connections)
                    foreach (var peer in Listener.Connections.Values.OfType<Connection>())
                        if (CommunityLogin.Active(peer) is { } player) active[player.Uid] = player;
            }
        }
        var reply = Route(Rooms, actor, data, active);
        async Task Deliver(OnlineReply.Dispatch msg)
        {
            if (msg.Target.Connection is { } peer && ReferenceEquals(CommunityLogin.Active(peer), msg.Target))
                await peer.SendPacket(msg.Opcode, msg.Message);
        }

        // Creation and acceptance callbacks read the pre-room attributes immediately.
        foreach (var msg in reply.Messages.Where(m => m.Opcode == CmdIds.NtfSyncAttr)) await Deliver(msg);
        await connection.SendPacket(reply.Packet(response));
        foreach (var msg in reply.Messages.Where(m => m.Opcode != CmdIds.NtfSyncAttr)) await Deliver(msg);
    }
}

[Opcode(CmdIds.ReqChangeWorldChannel)]
internal sealed class HandlerReqChangeWorldChannel() : OnlineRequest(CmdIds.ReqChangeWorldChannel, CmdIds.RspChangeWorldChannel);

[Opcode(CmdIds.ReqMatch)]
internal sealed class HandlerReqMatch() : OnlineRequest(CmdIds.ReqMatch, CmdIds.RspMatch);

[Opcode(CmdIds.ReqOnlineChat)]
internal sealed class HandlerReqOnlineChat() : OnlineRequest(CmdIds.ReqOnlineChat, CmdIds.RspOnlineChat);

[Opcode(CmdIds.ReqOnlineRecruit)]
internal sealed class HandlerReqOnlineRecruit() : OnlineRequest(CmdIds.ReqOnlineRecruit, CmdIds.RspOnlineRecruit);

[Opcode(CmdIds.ReqOnlineRoom)]
internal sealed class HandlerReqOnlineRoom() : OnlineRequest(CmdIds.ReqOnlineRoom, CmdIds.RspOnlineRoom);

[Opcode(CmdIds.ReqOnlineRoomAccept)]
internal sealed class HandlerReqOnlineRoomAccept() : OnlineRequest(CmdIds.ReqOnlineRoomAccept, CmdIds.RspOnlineRoomAccept);

[Opcode(CmdIds.ReqOnlineRoomChatAccept)]
internal sealed class HandlerReqOnlineRoomChatAccept() : OnlineRequest(CmdIds.ReqOnlineRoomChatAccept, CmdIds.RspOnlineRoomChatAccept);

[Opcode(CmdIds.ReqOnlineRoomExit)]
internal sealed class HandlerReqOnlineRoomExit() : OnlineRequest(CmdIds.ReqOnlineRoomExit, CmdIds.RspOnlineRoomExit);

[Opcode(CmdIds.ReqOnlineRoomInvite)]
internal sealed class HandlerReqOnlineRoomInvite() : OnlineRequest(CmdIds.ReqOnlineRoomInvite, CmdIds.RspOnlineRoomInvite);

[Opcode(CmdIds.ReqOnlineRoomReconnect)]
internal sealed class HandlerReqOnlineRoomReconnect() : OnlineRequest(CmdIds.ReqOnlineRoomReconnect, CmdIds.RspOnlineRoomReconnect);

[Opcode(CmdIds.ReqOnlineRoomStart)]
internal sealed class HandlerReqOnlineRoomStart() : OnlineRequest(CmdIds.ReqOnlineRoomStart, CmdIds.RspOnlineRoomStart);

[Opcode(CmdIds.ReqOnlineRoomUpdate)]
internal sealed class HandlerReqOnlineRoomUpdate() : OnlineRequest(CmdIds.ReqOnlineRoomUpdate, CmdIds.RspOnlineRoomUpdate);

[Opcode(CmdIds.ReqOnlineRoomUpdateMap)]
internal sealed class HandlerReqOnlineRoomUpdateMap() : OnlineRequest(CmdIds.ReqOnlineRoomUpdateMap, CmdIds.RspOnlineRoomUpdateMap);

[Opcode(CmdIds.ReqRank)]
internal sealed class HandlerReqRank() : OnlineRequest(CmdIds.ReqRank, CmdIds.RspRank);

[Opcode(CmdIds.ReqRankList)]
internal sealed class HandlerReqRankList() : OnlineRequest(CmdIds.ReqRankList, CmdIds.RspRankList);

[Opcode(CmdIds.ReqRoomStart)]
internal sealed class HandlerReqRoomStart() : OnlineRequest(CmdIds.ReqRoomStart, CmdIds.RspRoomStart);

[Opcode(CmdIds.ReqWorldChat)]
internal sealed class HandlerReqWorldChat() : OnlineRequest(CmdIds.ReqWorldChat, CmdIds.RspWorldChat);
