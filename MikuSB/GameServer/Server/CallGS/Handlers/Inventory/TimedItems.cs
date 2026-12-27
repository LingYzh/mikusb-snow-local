using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Inventory;

[CallGSApi("Item_Expiration")]
[CallGSApi("TokenBox_Use")]
internal sealed class TimedItems : OfflineActionHandler
{
    internal override Task<(JsonNode Payload, NtfSyncPlayer? Sync)> Execute(PlayerInstance player, string api, JsonNode? args)
    {
        var sync = new NtfSyncPlayer();
        var p = args as JsonObject;
        JsonNode result;
        if (api == "Item_Expiration")
        {
            var rows = p?["tbItems"] as JsonArray ?? [];
            var awards = InventoryExpiry.Recycle(player, sync, rows.Select(LocalTables.Numbers), DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            result = JsonSerializer.SerializeToNode(awards)!;
        }
        else if (p?["tbList"] is JsonArray ids &&
                 ItemBoxService.UseItems(player, sync, ids.Select(ScriptRequest.UInt).ToArray(), 1, tokenOnly: true) != null)
            result = new JsonObject { ["tbAward"] = new JsonArray() };
        else result = LocalTables.Error();
        return Task.FromResult<(JsonNode, NtfSyncPlayer?)>((result, sync.Items.Count != 0 ? sync : null));
    }
}
