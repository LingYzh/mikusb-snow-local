using System.Text.Json;
using MikuSB.GameServer.Game.Activity;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.DLC;

[CallGSApi("DLCLogic_CheckOpenAct")]
public sealed class DLCLogic_CheckOpenAct : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        var sync = new NtfSyncPlayer();
        var id = TryRequest(param, out var choice)
            ? OfflineDlcHistory.Open(connection.Player!, choice, sync) : 0;
        if (id == 0)
            return CallGSRouter.SendScript(connection, "DLCLogic_CheckOpenAct", """{"bOpen":false}""");

        var response = new
        {
            bOpen = true, nId = id, nRequested = choice,
            nStartTime = OfflineActivityState.StartUnix, nEndTime = OfflineDlcHistory.EndUnix,
            nEnterStartTime = OfflineActivityState.StartUnix, nCloseEndTime = OfflineDlcHistory.EndUnix
        };
        return CallGSRouter.SendScript(connection, "DLCLogic_CheckOpenAct", JsonSerializer.Serialize(response), sync);
    }

    // Preserve the original no-argument CallGS. Only nDlcId selects a season.
    private static bool TryRequest(string param, out uint? choice)
    {
        choice = null;
        if (string.IsNullOrWhiteSpace(param)) return true;
        var data = ActivityRequestParser.ReadRequest(param);
        if (data.ValueKind == JsonValueKind.Array) return data.GetArrayLength() == 0;
        if (data.ValueKind != JsonValueKind.Object) return false;
        if (!data.EnumerateObject().Any()) return true;
        if (!data.TryGetProperty("nDlcId", out var id) || data.EnumerateObject().Count() != 1 ||
            id.ValueKind != JsonValueKind.Number || !id.TryGetUInt32(out var value)) return false;
        choice = value;
        return true;
    }
}
