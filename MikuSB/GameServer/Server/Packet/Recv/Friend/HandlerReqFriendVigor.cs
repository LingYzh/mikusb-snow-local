using Google.Protobuf;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server.Packet.Recv.LocalCommunity;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.Packet.Recv.Friend;

[Opcode(CmdIds.ReqGiveFriendVigor)]
internal sealed class HandlerReqGiveFriendVigor() : HandlerReqFriendVigor(false);

[Opcode(CmdIds.ReqRecvFriendVigor)]
internal sealed class HandlerReqRecvFriendVigor() : HandlerReqFriendVigor(true);

internal abstract class HandlerReqFriendVigor(bool receive) :
    CommunityRequest(receive ? CmdIds.RspRecvFriendVigor : CmdIds.RspGiveFriendVigor)
{
    internal override async ValueTask<IMessage> Execute(PlayerInstance player, byte[] data)
    {
        var day = OfflineActivityState.SignDayNow();
        var sync = new NtfSyncPlayer();
        var changed = OfflineFriendVigor.Transfer(player, sync, IDArray.Parser.ParseFrom(data), receive, day);
        if (sync.Core.Count != 0 || sync.Custom.Count != 0) await player.SendPacket(CmdIds.NtfSyncAttr, sync);
        await player.SendPacket(CmdIds.NtfFriendVigor, OfflineFriendVigor.Status(player, day));
        if (!receive)
            foreach (var id in changed)
                if (Listener.GetActiveConnection(id)?.Player is { } peer)
                    await peer.SendPacket(CmdIds.NtfFriendVigor, OfflineFriendVigor.Status(peer, day));
        return new SimpleBoolean { Data = changed.Count != 0 };
    }
}
