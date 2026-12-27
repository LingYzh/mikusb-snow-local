using MikuSB.Data;
using MikuSB.Database;
using MikuSB.GameServer.Game.Activity;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Activity;

[CallGSApi("Activity_Flag")]
public sealed class Activity_Flag : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        if (!ActivityRequestParser.TryReadActivityId(param, out var id) ||
            !OfflineActivityState.IsPublished(id))
            return Task.CompletedTask;

        // The device-level red dot is acknowledged on every public page. Only
        // daily and extra missions need a projection of the shared quest slots.
        var reply = $$"""{"nId":{{id}}}""";
        if (!GameData.ActivityData.TryGetValue(id, out var activity) ||
            activity.Class is not ("daily_mission" or "extra_mission"))
            return CallGSRouter.SendScript(connection, "ActivityQuest_Flag", reply);

        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        if (OfflineDailyMissions.Refresh(player, sync))
            DatabaseHelper.SaveDatabaseType(player.Data);
        OfflineDailyMissions.SyncPage(player, sync, activity.Class == "extra_mission");
        return CallGSRouter.SendScript(connection, "ActivityQuest_Flag", reply, sync);
    }
}
