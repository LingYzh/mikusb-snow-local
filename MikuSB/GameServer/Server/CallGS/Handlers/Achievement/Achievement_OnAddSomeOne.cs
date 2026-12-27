using System.Text.Json;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Achievement;

// Client notifies the server that an achievement trigger condition was met. No response required.
// param: {nType}
[CallGSApi("Achievement_OnAddSomeOne")]
public class Achievement_OnAddSomeOne : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var req = ActivityRequestParser.ReadRequest(param);
        if (req.ValueKind != JsonValueKind.Object || !req.TryGetProperty("nType", out var type) ||
            type.ValueKind != JsonValueKind.Number || !type.TryGetUInt32(out var eventType) || eventType is not (139 or 195))
            return;

        uint id = 0;
        if (eventType == 139 && (!req.TryGetProperty("tbParam", out var route) || route.ValueKind != JsonValueKind.Array ||
            route.GetArrayLength() != 1 || route[0].ValueKind != JsonValueKind.Number || !route[0].TryGetUInt32(out id)))
            return;

        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        if (!OfflineActivityQuests.RecordEvent(player, sync, eventType, id, 1))
            return;
        RewardGrant.Save(player);
        await CallGSRouter.SendScript(connection, "ActivityQuest_Refresh", "{}", sync);
    }
}
