using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Database;
using MikuSB.Database.Inventory;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Girl;

[CallGSApi("GirlSkin_ChangeSkinType")]
[CallGSApi("GirlSkin_ChangeSkinType2")]
internal sealed class GirlSkin_ChangeSkinType : OfflineImmediateAction
{
    internal override string ResponseApi(string api) => api == "GirlSkin_ChangeSkinType2" ? "" : api;

    internal override (JsonNode Payload, NtfSyncPlayer? Sync) Apply(PlayerInstance player, string api, JsonNode? args)
    {
        var id = Value(args, "nSkinId");
        if (args is not JsonObject obj || obj["nType"] is not JsonValue value ||
            !value.TryGetValue<uint>(out var type) || FindSkinItem(player, id) is not { } skin ||
            !GirlSkin_Change.Owned(player, skin.UniqueId))
            return (Error(), null);
        var bag = player.InventoryManager.InventoryData;
        var selected = ClampClientSkinType(type);
        var oldType = skin.SkinType;
        bag.SkinTypesBySkinId ??= [];
        var hadEntry = bag.SkinTypesBySkinId.TryGetValue(skin.UniqueId, out var oldEntry);
        skin.SkinType = selected;
        bag.SkinTypesBySkinId[skin.UniqueId] = selected;
        if ((!hadEntry || oldEntry != selected || oldType != selected) && !DatabaseHelper.TrySaveDatabaseType(bag))
        {
            skin.SkinType = oldType;
            if (hadEntry) bag.SkinTypesBySkinId[skin.UniqueId] = oldEntry;
            else bag.SkinTypesBySkinId.Remove(skin.UniqueId);
            return (Error(), null);
        }
        return (new JsonObject { ["nType"] = selected, ["nSkinId"] = skin.UniqueId },
            new NtfSyncPlayer { Items = { skin.ToProto() } });
    }

    internal static uint ClampClientSkinType(uint skinType) => Math.Min(skinType, 1);

    internal static GameSkinInfo? FindSkinItem(PlayerInstance player, uint skinId)
    {
        if (player.InventoryManager.InventoryData.Skins.TryGetValue(skinId, out var item)) return item;
        // Legacy preferences may be keyed by icon. Resolving them must not change the inventory UID.
        if (!GameData.CardSkinData.TryGetValue(skinId, out var row)) return null;
        var template = GameResourceTemplateId.FromGdpl(row.Genre, row.Detail, row.Particular, row.Level);
        return player.InventoryManager.GetSkinItemByTemplateId(template);
    }
}
