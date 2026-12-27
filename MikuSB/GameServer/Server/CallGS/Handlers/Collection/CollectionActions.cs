using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Database;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Community;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Collection;

[CallGSApi("RikiLogic_AddExploreRiki")]
[CallGSApi("RikiLogic_AddSouvenirRiki")]
[CallGSApi("RikiLogic_SetCGRikiLoading")]
internal sealed class CollectionActions : OfflineImmediateAction
{
    internal override string ResponseApi(string api) => api == "RikiLogic_SetCGRikiLoading" ? api : "";

    internal override (JsonNode Payload, NtfSyncPlayer? Sync) Apply(PlayerInstance player, string api, JsonNode? args)
    {
        var sync = new NtfSyncPlayer();
        var id = ScriptRequest.UInt(args);
        if (api == "RikiLogic_SetCGRikiLoading")
        {
            if (args is not JsonObject request || !IsList(request["tbID1"]) || !IsList(request["tbID2"]) ||
                !LocalCollection.SelectLoading(player, sync, Numbers(request["tbID1"]), Numbers(request["tbID2"])))
                return (Error(), null);
        }
        else if (api == "RikiLogic_AddExploreRiki")
        {
            if (!LocalCollection.Explore(player, sync, id)) return (Error(), null);
        }
        else
        {
            var hasBox = id != 0 && player.InventoryManager.InventoryData.Items.Values.Any(i =>
                i.ItemCount > 0 && GameData.OtherItemData.TryGetValue(i.TemplateId, out var box) &&
                box.LuaType == "riki_souvenir_box" && box.Param1 == id);
            if ((!hasBox && !LocalMailbox.HasSouvenir(player, id)) ||
                !LocalCollection.Souvenir(player, sync, id)) return (Error(), null);
        }
        if (sync.Custom.Count == 0) return (new JsonObject(), null);
        DatabaseHelper.SaveDatabaseType(player.Data);
        return (new JsonObject(), sync);

        static bool IsList(JsonNode? node) => node is JsonArray or JsonObject { Count: 0 };
    }
}
