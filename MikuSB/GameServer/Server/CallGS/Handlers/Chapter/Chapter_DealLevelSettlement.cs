using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.BossPvp;
using MikuSB.Proto;
using MikuSB.GameServer.Server.CallGS.Handlers.Activity;
using MikuSB.GameServer.Server.CallGS.Handlers.DreamCard;
using MikuSB.GameServer.Server.CallGS.Handlers.Tower;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Chapter;

[CallGSApi("Chapter_DealLevelSettlement")]
public class Chapter_DealLevelSettlement : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var req = ScriptRequest.Parse(param);
        var command = ScriptRequest.Text(req?["sCmd"]);
        if (command == "Chapter_LevelSettle") command = "Chapter_LevelSettlement";
        var result = await BuildSettlementPayload(connection, command, req?["tbParam"]);
        var response = new JsonObject
        {
            // An unreadable envelope (including duplicate keys) has no safe callback target.
            ["tbParam"] = req == null ? new JsonArray() :
                result?.Payload ?? new JsonObject { ["sErr"] = "error.BadParam", ["sError"] = "error.BadParam" }
        };
        // Reconnect.Received_SettleInfo clears its retry timer after dispatch. An unknown sCmd would throw first.
        if (result.HasValue) response["sCmd"] = command;

        var reply = response.ToJsonString();
        var sync = result?.ExtraSync;
        var now = Environment.TickCount64;
        if (command is "Chapter_LevelSettlement" or "Daily_LevelSettlement" or "Role_LevelSettlement" or "Chapter_NewPrologueSettlement" &&
            (result?.Payload is JsonArray { Count: 0 } || result?.Payload is JsonObject prologue && prologue["tbShowAward"] is JsonArray { Count: 0 }) &&
            SettlementRetry.Find(connection, param, now) is { } previous)
            reply = previous.Reply;
        if (result?.Payload is JsonArray || result?.Payload is JsonObject payload &&
            payload["sErr"] == null && payload["sError"] == null &&
            payload["err"] == null && payload["sErrTip"] == null)
            sync = SettlementRetry.Recover(connection, param, reply, sync, now);
        await CallGSRouter.SendScript(connection, "Chapter_DealLevelSettlement", reply, sync!);
    }

    private static async Task<(JsonNode Payload, NtfSyncPlayer? ExtraSync)?> BuildSettlementPayload(
        Connection connection, string? sCmd, JsonNode? tbParam)
    {
        if (string.IsNullOrEmpty(sCmd) || tbParam == null)
            return null;

        if (string.Equals(sCmd, "GachaTry_LevelSettlement", StringComparison.Ordinal))
            return await GachaTry_LevelSettlement.Settle(connection.Player!, tbParam as JsonObject);

        if (sCmd is "Chapter_LevelSettlement" or "Daily_LevelSettlement" or "Role_LevelSettlement" or
            "Chapter_NewPrologueSettlement")
            return await StageAttempt.Settle(connection.Player!, sCmd, tbParam);

        if (string.Equals(sCmd, "BossPvpLogic_LevelSettlement", StringComparison.Ordinal))
        {
            var (response, sync) = BossPvpService.FinishAttempt(connection.Player!, tbParam, won: true);
            return (response, sync);
        }

        if (string.Equals(sCmd, "BossPvpLogic_LevelFail", StringComparison.Ordinal))
        {
            var (response, sync) = BossPvpService.FinishAttempt(connection.Player!, tbParam, won: false);
            return (response, sync);
        }

        if (string.Equals(sCmd, "TowerLevel_LevelFail", StringComparison.Ordinal))
        {
            return TowerLevel_LevelFail.HandleFailure(connection.Player!, tbParam?.ToJsonString() ?? "{}");
        }

        if (string.Equals(sCmd, "TowerLevel_LevelSettlement", StringComparison.Ordinal))
        {
            var (response, sync) = TowerLevel_LevelSettlement.HandleSettlement(connection.Player!, tbParam);
            return (response, sync);
        }

        if (string.Equals(sCmd, "TowerEventChapter_LevelSettlement", StringComparison.Ordinal))
        {
            var (response, sync) = await TowerEventChapter_LevelSettlement.HandleSettlement(connection.Player!, tbParam);
            return (response, sync);
        }

        if (CallGSRouter.FindSettlement(sCmd) is { } action)
            return await action.Execute(connection.Player!, sCmd, tbParam);

        if (string.Equals(sCmd, "DreamCard_LevelSettlement", StringComparison.Ordinal))
        {
            var (response, sync) = DreamCard_LevelSettlement.HandleSettlement(connection.Player!, tbParam);
            return (response, sync);
        }

        return null;
    }

}
