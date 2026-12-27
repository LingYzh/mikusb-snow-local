using System.Text.Json;
using MikuSB.Database;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Tower;

[CallGSApi("ClimbTowerLogic_RecordChallenged")]
public sealed class ClimbTowerLogic_RecordChallenged : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        using var request = JsonDocument.Parse(param);
        var id = ActivityRequestParser.ReadId(request.RootElement, "nID");
        if (TowerProgress.Section(TowerProgress.CurrentCycle, id) == 0)
            return Task.CompletedTask;

        var player = connection.Player!;
        var attr = RewardGrant.GetOrCreateAttr(player, TowerProgress.Group, TowerProgress.LevelStateBase + id);
        if ((attr.Val & 0xf000) != 0)
            return Task.CompletedTask;
        attr.Val |= 1u << 12;
        DatabaseHelper.SaveDatabaseType(player.Data);
        return connection.SendPacket(CmdIds.NtfSetAttr, new NtfSetAttr { Gid = attr.Gid, Sid = attr.Sid, Val = attr.Val });
    }
}
