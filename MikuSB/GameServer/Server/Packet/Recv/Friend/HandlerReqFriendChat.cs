using Google.Protobuf;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server.Packet.Recv.LocalCommunity;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.Packet.Recv.Friend;

[Opcode(CmdIds.ReqFriendChat)]
internal sealed class HandlerReqFriendChat() : CommunityRequest(CmdIds.RspFriendChat)
{
    internal override async ValueTask<IMessage> Execute(PlayerInstance player, byte[] data)
    {
        var req = ChatMsg.Parser.ParseFrom(data);
        if (req.Recver is 0 or > int.MaxValue || req.Emoji > uint.MaxValue || (string.IsNullOrWhiteSpace(req.Text) && req.Emoji == 0))
            return Failure;
        var uid = (int)req.Recver;
        lock (LocalFriends.Gate)
            if (!LocalFriends.ContactIds(player, LocalFriends.Book(player)).Contains(uid)) return Failure;

        if (LocalFriends.ServerContact(uid))
        {
            // Keep the configured command contact distinct from a real user's UID.
            await player.ReceiveMessage((uint)player.Uid, (uint)uid, req.Text, (uint)req.Emoji);
        }
        else
        {
            if (req.Text.Length > 100 || Listener.GetActiveConnection(uid)?.Player is not { } peer ||
                peer.Data.Attrs.Any(a => a.Gid == 126 && a.Sid == 3 && a.Val != 0)) return Failure;
            var message = new ChatMsg
            {
                Type = ChatType.Friend, Sender = (ulong)player.Uid, Recver = (ulong)uid, Emoji = req.Emoji,
                Text = ChatMessageHelper.NormalizeForClient(req.Text), Profile = player.ToServerFriendProto(),
                TimeStamp = ChatMessageHelper.BuildClientTimestamp()
            };
            await peer.SendPacket(CmdIds.NtfFriendChat, message);
            await player.SendPacket(CmdIds.NtfFriendChat, message);
        }
        return new SimpleBoolean { Data = true };
    }
}
