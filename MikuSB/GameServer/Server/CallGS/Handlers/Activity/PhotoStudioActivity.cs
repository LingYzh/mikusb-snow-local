using System.Text.Json;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Activity;

[CallGSApi("PSCamera_SetLog")]
public sealed class PSCamera_SetLog : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        using var document = JsonDocument.Parse(param);
        var request = document.RootElement;
        if (request.ValueKind != JsonValueKind.Object || !request.TryGetProperty("MapId", out var map) ||
            map.ValueKind != JsonValueKind.Number || !map.TryGetUInt32(out var mapId) || mapId == 0)
            return;

        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        if (!OfflineActivityQuests.RecordEvent(player, sync, 337, 1, 1))
            return;

        RewardGrant.Save(player);
        await CallGSRouter.SendScript(connection, "ActivityQuest_Refresh", """{"nId":23}""", sync);
    }
}
