using MikuSB.Database;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Tower;

[CallGSApi("ClimbTowerLogic_CheckCycleLevel")]
public class ClimbTowerLogic_CheckCycleLevel : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        const string api = "ClimbTowerLogic_CheckCycleLevel";
        var player = connection.Player!;
        var cycle = TowerProgress.CurrentCycle;
        if (cycle == null)
            return CallGSRouter.SendScript(connection, api, "{}");

        var sync = new NtfSyncPlayer();
        if (TowerProgress.UpdateCycle(player, sync, cycle))
            DatabaseHelper.SaveDatabaseType(player.Data);
        return CallGSRouter.SendScript(connection, api, Reply(cycle.ID, cycle.End, DateTime.UtcNow.AddHours(8)), sync);
    }

    // The server keeps the last cycle after the resource calendar ends. The
    // native countdown would immediately ask for a new cycle on every reply.
    internal static string Reply(uint id, DateTime? end, DateTime now) => end <= now
        ? System.Text.Json.JsonSerializer.Serialize(new { timeID = id, cfg = new { nEndTime = 2_082_657_600 } })
        : $$"""{"timeID":{{id}}}""";
}
