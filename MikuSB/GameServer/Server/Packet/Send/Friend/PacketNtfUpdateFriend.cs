using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using MikuSB.TcpSharp;

namespace MikuSB.GameServer.Server.Packet.Send.Friend;

public class PacketNtfUpdateFriend : BasePacket
{
    public PacketNtfUpdateFriend(PlayerInstance player) : base(CmdIds.NtfUpdateFriend)
    {
        SetData(LocalFriends.Contacts(player));
    }
}
