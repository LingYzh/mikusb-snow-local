using MikuSB.GameServer.Game.Activity;
using MikuSB.Proto;
using MikuSB.Database;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Activity;

[CallGSApi("Activity_Refresh")]
public class Activity_Refresh : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var id = ActivityRequestParser.ReadId(ActivityRequestParser.ReadRequest(param), "nId");
        if (!OfflineActivityState.IsPublished(id)) return;

        var sync = new NtfSyncPlayer();
        var player = connection.Player!;
        var prior = player.Data.Attrs.FirstOrDefault(a => a.Gid == OfflineActivityState.GroupId && a.Sid == id * 10)?.Val;
        if (!OfflineActivityState.ApplyRefresh(player, id, sync))
            return;
        if (prior != OfflineActivityState.StartUnix) DatabaseHelper.SaveDatabaseType(player.Data);

        // Activity.lua registers ActivityQuest_Refresh, not Activity_Refresh.
        await CallGSRouter.SendScript(connection, "ActivityQuest_Refresh", $$"""{"nId":{{id}}}""", sync);
    }
}
