using MikuSB.Data;
using MikuSB.Database;
using MikuSB.Database.Player;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Preview;

internal static class PresentationScene
{
    internal const uint SceneGroup = 132, MainScene = 1, RandomGroup = 139, Mode = 901;

    internal static bool CanEnter(PlayerInstance player, uint room = 0, uint cardId = 0, uint skinId = 0)
    {
        var skin = skinId > 0 ? player.InventoryManager.GetSkinItem(skinId) : null;
        if (skinId > 0 && skin == null) return false;
        var row = Rows("item/templates/manifestation").FirstOrDefault(r => room != 0
            ? Value(r, "ManifestationId") == room
            : GameResourceTemplateId.FromGdpl(Numbers(r["profile"])) == skin?.TemplateId);
        if (row == null || Value(row, "Close") != 0 ||
            !Rows("manifestation/support_manifestation").Any(r => Value(r, "Id") == Value(row, "ManifestationId")))
            return false;
        var profile = Numbers(row["profile"]);
        if (profile.Length != 4) return false;
        var role = GameResourceTemplateId.FromGdpl(1, profile[1], profile[2], 1);
        var card = cardId > 0 ? PresentationChange.Card(player, cardId) : player.CharacterManager.GetCharacter(role);
        if (card is not { Count: > 0, Expiration: 0 } || card.TemplateId != role) return false;
        var outfit = GameResourceTemplateId.FromGdpl(profile);
        skin ??= player.InventoryManager.GetSkinItemByTemplateId(outfit);
        var ticket = GameResourceTemplateId.FromGdpl(Value(row, "Genre"), Value(row, "Detail"),
            Value(row, "Particular"), Value(row, "Level"));
        return skin?.TemplateId == outfit && PresentationChange.Owns(skin, ItemTypeEnum.TYPE_CARD_SKIN) &&
            PresentationChange.Owns(player.InventoryManager.GetNormalItemByTemplateId(ticket), ItemTypeEnum.TYPE_MANIFESTATION);
    }

    internal static bool Available(PlayerInstance player, uint id)
    {
        var scene = Rows("main/scene_change").FirstOrDefault(row => Value(row, "Id") == id);
        if (scene == null) return false;
        var unlock = Numbers(scene["UnlockItem"]);
        if (unlock.Length != 0 && !PresentationChange.Owns(
            player.InventoryManager.GetNormalItemByTemplateId(GameResourceTemplateId.FromGdpl(unlock)),
            (ItemTypeEnum)unlock[0])) return false;
        var room = Value(scene, "manifestation");
        return room == 0 || CanEnter(player, room);
    }

    // Both lists are discarded when switching modes. Sync zeroes too, since RandomShowGirl.Init
    // immediately re-reads the previous slots after a manual scene change.
    internal static bool Save(PlayerInstance player, NtfSyncPlayer sync, bool clear,
        params (uint Group, uint Slot, uint Value)[] updates)
    {
        var old = player.Data.Attrs;
        var next = new List<PlayerAttr>(old.Count + updates.Length);
        foreach (var attr in old)
        {
            if (clear && attr.Gid == RandomGroup && attr.Sid is >= 401 and <= 500 or >= 1000 and <= 2000)
                Set(attr.Gid, attr.Sid, 0);
            else next.Add(attr);
        }
        foreach (var (group, slot, value) in updates)
        {
            if (group != RandomGroup || slot == Mode)
                next.RemoveAll(a => a.Gid == group && a.Sid == slot);
            next.Add(new PlayerAttr { Gid = group, Sid = slot, Val = value });
            Set(group, slot, value);
        }
        player.Data.Attrs = next;
        if (DatabaseHelper.TrySaveDatabaseType(player.Data)) return true;
        player.Data.Attrs = old;
        return false;

        void Set(uint group, uint slot, uint value)
        {
            sync.Custom[player.ToPackedAttrKey(group, slot)] = value;
            sync.Custom[player.ToShiftedAttrKey(group, slot)] = value;
        }
    }
}
