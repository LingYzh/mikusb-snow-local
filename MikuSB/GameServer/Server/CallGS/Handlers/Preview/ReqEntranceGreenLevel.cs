using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Preview;

[CallGSApi("ReqEntranceGreenLevel")]
internal sealed class ReqEntranceGreenLevel : OfflineImmediateAction
{
    internal override (JsonNode Payload, NtfSyncPlayer? Sync) Apply(PlayerInstance player, string api, JsonNode? args)
    {
        var levels = new JsonArray();
        foreach (var row in Rows("manifestation/support_manifestation"))
        {
            var id = Value(row, "Id");
            if (id > 0 && row["EntranceGreenLevel"] is JsonValue field && field.TryGetValue<uint>(out var level))
                levels.Add(new JsonArray(id, level));
        }
        return (levels, null);
    }
}
