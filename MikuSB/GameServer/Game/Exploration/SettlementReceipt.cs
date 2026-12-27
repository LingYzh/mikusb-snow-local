using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Player;

namespace MikuSB.GameServer.Game.Exploration;

// Reconnect.Send_SettleInfo retries every two seconds. A successful attempt keeps its
// response until the next Begin. Never re-run the action or repeat the inventory delta.
internal sealed class SettlementReceipt
{
    internal const uint Offset = 40;
    public JsonObject? Request { get; set; }
    public JsonNode? Payload { get; set; }

    internal static uint Slot(string api) => api switch
    {
        "DLC_Chapter_LevelSettlement" => 200 + Offset,
        "VirCaptureLevel_LevelSettlement" => 201 + Offset,
        "VirCaptureTower_LevelSettlement" => 202 + Offset,
        "VirCaptureTrial_LevelSettlement" => 203 + Offset,
        "AlienDefense_LevelSettlement" => 220 + Offset,
        "ElementLogic_LevelSettlement" => 221 + Offset,
        "FarmWarLogic_LevelSettlement" => 223 + Offset,
        "DefendLogic_LevelSettlement" => 225 + Offset,
        "Repression_Chapter_LevelSettlement" => 226 + Offset,
        _ => 0
    };

    // Only retain gameplay fields. Lua may serialize the same table in a different key order.
    private static JsonObject Identity(JsonObject request) => new(request
        .Where(kv => kv.Key is not ("tbLog" or "tbMonster"))
        .Select(kv => KeyValuePair.Create(kv.Key, kv.Value?.DeepClone())));

    internal static JsonNode? Replay(PlayerInstance player, uint slot, JsonObject request)
    {
        var last = OfflineState.Read<SettlementReceipt>(player, slot);
        return last.Request != null && JsonNode.DeepEquals(last.Request, Identity(request)) ? last.Payload : null;
    }

    internal static void Store(PlayerInstance player, uint slot, JsonObject request, JsonNode payload) =>
        OfflineState.Write(player, slot, new SettlementReceipt { Request = Identity(request), Payload = payload });
}
