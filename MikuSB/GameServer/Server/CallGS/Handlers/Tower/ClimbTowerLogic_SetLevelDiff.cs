using MikuSB.Database;
using MikuSB.GameServer.Game.Activity;
using MikuSB.Proto;
using System.Text.Json;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Tower;

[CallGSApi("ClimbTowerLogic_SetLevelDiff")]
public class ClimbTowerLogic_SetLevelDiff : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        const string api = "ClimbTowerLogic_SetLevelDiff";
        var player = connection.Player!;
        using var request = JsonDocument.Parse(param);
        var diff = ActivityRequestParser.ReadId(request.RootElement, "nDiff");
        var sync = new NtfSyncPlayer();
        if (!TowerProgress.SelectDifficulty(player, sync, diff))
            return CallGSRouter.SendScript(connection, api, """{"sErr":"error.BadParam"}""");

        DatabaseHelper.SaveDatabaseType(player.Data);
        return CallGSRouter.SendScript(connection, api, "{}", sync);
    }
}
