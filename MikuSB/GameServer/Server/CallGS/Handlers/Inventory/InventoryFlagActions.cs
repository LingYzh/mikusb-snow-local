using System.Text.Json.Nodes;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Inventory;

[CallGSApi("Item_SetLock")]
[CallGSApi("Item_CleanRed")]
[CallGSApi("Item_SetReadFlag")]
internal sealed class InventoryFlagActions : OfflineActionHandler
{
    internal override string ResponseApi(string api) => api == "Item_CleanRed" ? "" : api;

    internal override Task<(JsonNode Payload, NtfSyncPlayer? Sync)> Execute(PlayerInstance player, string api, JsonNode? args)
    {
        var sync = new NtfSyncPlayer();
        var result = new JsonObject();
        if (api == "Item_CleanRed" && args is JsonArray ids)
        {
            foreach (var node in ids)
                InventoryFlags.Update(player, sync, ScriptRequest.UInt(node), ItemFlagEnum.FLAG_READED, true);
        }
        else
        {
            var locking = api == "Item_SetLock";
            var field = locking ? "Lock" : "bReaded";
            var flag = locking ? ItemFlagEnum.FLAG_LOCK : ItemFlagEnum.FLAG_READED;
            if (args is JsonObject p && p[field] is JsonValue val && val.TryGetValue<bool>(out var set) &&
                ScriptRequest.UInt(p["ItemId"]) is > 0 and var id && InventoryFlags.Update(player, sync, id, flag, set))
            {
                result["ItemId"] = id;
                result[field] = set;
            }
            else result["sErr"] = "error.BadParam";
        }
        return Task.FromResult<(JsonNode, NtfSyncPlayer?)>((result, sync.Items.Count > 0 ? sync : null));
    }
}
