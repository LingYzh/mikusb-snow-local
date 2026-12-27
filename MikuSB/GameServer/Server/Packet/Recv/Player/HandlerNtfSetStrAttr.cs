using MikuSB.Database;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.Packet.Recv.Login;

[Opcode(CmdIds.NtfSetStrAttr)]
public class HandlerNtfSetStrAttr : Handler
{
    public override async Task OnHandle(Connection connection, byte[] data, ushort seqNo)
    {
        var req = NtfSetStrAttr.Parser.ParseFrom(data);
        // Server-owned balances, claim markers and private state are never accepted from the client.
        if (req.Gid is 30 or OfflineState.ServerGroup) return;
        var player = connection.Player!;

        player.SetStrAttr(req.Gid, req.Sid, req.Val);
        DatabaseHelper.SaveDatabaseType(player.Data);

        await player.OnHeartBeat();
    }
}
