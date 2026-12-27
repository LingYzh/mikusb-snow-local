using System.Text.Json.Nodes;
using MikuSB.Database;
using MikuSB.Database.Character;
using MikuSB.Database.Inventory;
using MikuSB.Enums.Item;
using MikuSB.Enums.Player;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers;

internal static class PresentationChange
{
    internal static CharacterInfo? Card(PlayerInstance player, uint id) =>
        id != 0 && player.CharacterManager.GetCharacterByGUID(id) is { Count: > 0, Expiration: 0 } card ? card : null;

    internal static bool Owns(BaseGameItemInfo? item, ItemTypeEnum type) =>
        item is { UniqueId: > 0, ItemCount: > 0 } && item.ItemType == type &&
        (item.Expiration == 0 || item.Expiration > DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    // The account callbacks take an optional localized string. The lobby callback consumes an object.
    internal static Task Reject(Connection connection, string api) =>
        CallGSRouter.SendScript(connection, api, api == "PlayerSetting_ChangeShowCard"
            ? """{"sErr":"error.BadParam"}""" : "\"error.BadParam\"");

    internal static Task Show(Connection connection, string api, params (ProfileShowItemTypeEnum Slot, uint Id)[] updates)
    {
        var player = connection.Player!;
        var original = player.Data.ShowItems.ToArray();
        foreach (var (slot, id) in updates) player.SetShowItem((int)slot, id);
        if (!original.SequenceEqual(player.Data.ShowItems) && !DatabaseHelper.TrySaveDatabaseType(player.Data))
        {
            player.Data.ShowItems.Clear();
            player.Data.ShowItems.AddRange(original);
            return Reject(connection, api);
        }
        var sync = new NtfSyncPlayer();
        sync.ShowItems.AddRange(player.Data.ShowItems);
        return CallGSRouter.SendScript(connection, api,
            api == "PlayerSetting_ChangeShowCard" ? "{}" : ProfileSettingResponsePolicy.SuccessPayload, sync);
    }

    internal static Task SetCosmetic(Connection connection, string api, string param,
        ItemTypeEnum type, ProfileShowItemTypeEnum slot)
    {
        if (ScriptRequest.Parse(param)?["nID"] is not JsonValue value || !value.TryGetValue<uint>(out var id))
            return Reject(connection, api);
        if (id == 0) return Show(connection, api, (slot, 0));
        var item = connection.Player!.InventoryManager.GetNormalItem(id);
        return Owns(item, type) ? Show(connection, api, (slot, item!.UniqueId)) : Reject(connection, api);
    }
}
