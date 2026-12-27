using MikuSB.Database;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Diagnostics;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.Packet.Recv.Login;

[Opcode(CmdIds.NtfSetAttr)]
public class HandlerNtfSetAttr : Handler
{
    public override async Task OnHandle(Connection connection, byte[] data, ushort seqNo)
    {
        var req = NtfSetAttr.Parser.ParseFrom(data);
        if (req.Gid == 71 && req.Sid == 1 || req.Gid == 10009 && req.Sid is 20035 or 20037)
            return; // Friend vigor is maintained by the daily grant, never by client display updates.
        if (req.Gid == 136 && !LocalFeedback.ValidCardVoice(req.Sid, req.Val)) return;
        var player = connection.Player!;
        var attr = player.Data.Attrs
            .FirstOrDefault(x => x.Gid == req.Gid && x.Sid == req.Sid);

        if (attr != null)
        {
            attr.Val = req.Val;
        }
        else
        {
            player.Data.Attrs.Add(new PlayerAttr
            {
                Gid = req.Gid,
                Sid = req.Sid,
                Val = req.Val
            });
        }
        DatabaseHelper.SaveDatabaseType(player.Data);
        await player.OnHeartBeat();
    }
}
