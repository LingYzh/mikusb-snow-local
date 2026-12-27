using MikuSB.GameServer.Game.Festival;
using MikuSB.Proto;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.DreamCard;

[CallGSApi("DreamCard_UpdateData")]
public class DreamCard_UpdateData : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var sync = new NtfSyncPlayer();
        var player = new FestivalPlayer(connection.Player!, sync);
        var result = Save(player, ScriptRequest.ParseNode(param));
        await CallGSRouter.SendScript(connection, "DreamCard_UpdateData", result.ToJsonString(), sync);
    }

    internal static JsonObject Save(FestivalPlayer p, JsonNode? entries)
    {
        // One client queue batch holds up to five records. Validate before overwriting any slot.
        if (entries is not JsonArray { Count: >= 1 and <= 5 } rows) return FestivalData.Error();
        foreach (var row in rows)
        {
            if (row is not JsonObject obj || ScriptRequest.UInt(obj["id"]) is < 1 or > 604 ||
                !obj.ContainsKey("data") || !DreamCardPeriods.CanWrite(p, obj))
                return FestivalData.Error();
            var data = obj["data"];
            var valid = obj.U("id") switch
            {
                601 => data is JsonObject archive && DreamCardActions.ValidArchive(archive) &&
                    (DreamCardPeriods.Matches(p, 3, archive.U("LevelId")) ||
                    !obj.ContainsKey("nOfflinePeriod") && DreamCardPeriods.LegacyBoard(p, archive.U("LevelId"))),
                > 601 => data is JsonArray or JsonObject { Count: 0 },
                _ => data is null or JsonObject or JsonArray { Count: 0 }
            };
            if (!valid) return FestivalData.Error();
        }
        // Original untagged clients also call SaveData4 during ordinary and
        // challenge setup. Do not overwrite the item list of a suspended board.
        if (rows.Count == 1 && rows[0].U("id") == 604 &&
            MikuSB.GameServer.Game.Player.OfflineState.Read<FestivalRun>(p.Player, DreamCardActions.Slot).Mode is 1 or 2)
            return new JsonObject();
        foreach (var row in rows)
        {
            if (row.U("id") == 601) DreamCardActions.ClearReceipt(p);
            p.Text(62, row.U("id"), row!["data"]?.ToJsonString() ?? "null");
        }
        return new JsonObject();
    }
}
