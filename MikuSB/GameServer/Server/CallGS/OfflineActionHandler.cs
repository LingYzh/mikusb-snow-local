using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS;

// The same action can be reached directly or inside the reconnect settlement envelope.
// Registration binds one instance per API. Player state always belongs to the request.
internal abstract class OfflineActionHandler : ICallGSHandler
{
    internal string Api { get; set; } = "";
    internal bool Settlement { get; set; }

    internal virtual string ResponseApi(string api) => api;

    internal abstract Task<(JsonNode Payload, NtfSyncPlayer? Sync)> Execute(
        PlayerInstance player, string api, JsonNode? args);

    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var responseApi = ResponseApi(Api);
        var args = ScriptRequest.ParseNode(param);
        if (args == null && !string.IsNullOrWhiteSpace(param) && !param.AsSpan().Trim().SequenceEqual("null"))
        {
            if (CallGSRouter.ShopRequest(Api)) await CallGSRouter.RejectShopRequest(connection);
            else if (CallGSRouter.SupportRequest(Api)) await CallGSRouter.RejectSupportRequest(connection);
            else if (responseApi.Length > 0) await CallGSRouter.SendScript(connection, responseApi, """{"sErr":"error.BadParam","sError":"error.BadParam"}""");
            return;
        }
        var (payload, sync) = await Execute(connection.Player!, Api, args);
        if (CallGSRouter.ShopRequest(Api) && payload is JsonObject failed && failed["sErr"] != null)
            await CallGSRouter.RejectShopRequest(connection, sync, ScriptRequest.Text(failed["sErr"]));
        else if (CallGSRouter.SupportRequest(Api) && payload is JsonObject error && ScriptRequest.Text(error["sErr"]) is { } reason)
            await CallGSRouter.RejectSupportRequest(connection, reason);
        else if (responseApi.Length > 0)
            await CallGSRouter.SendScript(connection, responseApi, payload.ToJsonString(), sync!);
        else if (sync != null)
            await connection.SendPacket(CmdIds.NtfSyncAttr, sync);
    }
}

internal abstract class OfflineImmediateAction : OfflineActionHandler
{
    internal sealed override Task<(JsonNode Payload, NtfSyncPlayer? Sync)> Execute(
        PlayerInstance player, string api, JsonNode? args) => Task.FromResult(Apply(player, api, args));

    internal abstract (JsonNode Payload, NtfSyncPlayer? Sync) Apply(
        PlayerInstance player, string api, JsonNode? args);
}
