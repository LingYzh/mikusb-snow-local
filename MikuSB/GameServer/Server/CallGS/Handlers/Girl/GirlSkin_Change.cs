using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.Database;
using MikuSB.Database.Character;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Community;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Girl;

[CallGSApi("GirlSkin_Change")]
[CallGSApi("GirlSkin_RandomChange")]
[CallGSApi("GirlSkin_ResetRandomChange")]
internal sealed class GirlSkin_Change : OfflineImmediateAction
{
    private const uint Group = 58, Sid = 2;
    internal override (JsonNode Payload, NtfSyncPlayer? Sync) Apply(PlayerInstance player, string api, JsonNode? args)
    {
        var raw = player.Data.StrAttrs.FirstOrDefault(x => x.Gid == Group && x.Sid == Sid)?.Val;
        Dictionary<uint, uint> originals;
        try { originals = string.IsNullOrEmpty(raw) ? [] : JsonSerializer.Deserialize<Dictionary<uint, uint>>(raw) ?? []; }
        catch (JsonException) { return (Error(), null); }

        var reset = api == "GirlSkin_ResetRandomChange";
        var random = api == "GirlSkin_RandomChange";
        var changes = new Dictionary<uint, uint>();
        if (reset)
        {
            foreach (var (id, original) in originals) changes[id] = original;
            originals.Clear();
        }
        else if (random && args is JsonObject request)
        {
            var cards = Numbers(request["tbCardId"]);
            var skins = Numbers(request["tbId"]);
            if (cards.Length == 0 || cards.Length != skins.Length) return (Error(), null);
            for (int i = 0; i < cards.Length; i++)
                if (!changes.TryAdd(cards[i], skins[i])) return (Error(), null);
        }
        else if (!random)
            changes[Value(args, "CardId")] = Value(args, "Id");
        else return (Error(), null);

        var plan = new List<(CharacterInfo Card, uint Skin, uint Previous)>();
        var owned = player.InventoryManager.InventoryData.Skins;
        foreach (var (id, target) in changes)
        {
            var card = player.CharacterManager.GetCharacterByGUID(id);
            if (card is not { Count: > 0, Expiration: 0 } || !CanEquip(card, target))
            {
                if (reset) continue; // A removed trial outfit must not block the other originals.
                return (Error(), null);
            }
            if (random) originals.TryAdd(id, card.SkinId);
            else if (!reset) originals.Remove(id);
            plan.Add((card, target, card.SkinId));
        }

        var sync = new NtfSyncPlayer();
        var affected = new HashSet<uint>();
        var oldFlags = new Dictionary<uint, ItemFlagEnum>();
        foreach (var (card, target, _) in plan)
        {
            affected.Add(card.SkinId);
            affected.Add(target);
            card.SkinId = target;
            sync.Items.Add(card.ToProto());
        }
        foreach (var id in affected)
        {
            if (!owned.TryGetValue(id, out var skin)) continue;
            oldFlags[id] = skin.Flag;
            var inUse = player.CharacterManager.CharacterData.Characters.Any(c => c.SkinId == id);
            skin.Flag = inUse ? skin.Flag | ItemFlagEnum.FLAG_USE : skin.Flag & ~ItemFlagEnum.FLAG_USE;
            sync.Items.Add(skin.ToProto());
        }
        var value = originals.Count == 0 ? "null" : JsonSerializer.Serialize(originals);
        if ((raw ?? "null") != value)
        {
            player.SetStrAttr(Group, Sid, value);
            sync.CustomStr[player.ToShiftedAttrKey(Group, Sid)] = value;
        }
        if ((plan.Count != 0 || sync.CustomStr.Count != 0) && !CommunityStore.Transaction(() =>
            (sync.CustomStr.Count == 0 || DatabaseHelper.TrySaveDatabaseType(player.Data)) &&
            DatabaseHelper.TrySaveDatabaseType(player.InventoryManager.InventoryData) &&
            DatabaseHelper.TrySaveDatabaseType(player.CharacterManager.CharacterData)))
        {
            foreach (var (card, _, previous) in plan) card.SkinId = previous;
            foreach (var (id, flag) in oldFlags) owned[id].Flag = flag;
            if (raw == null) player.Data.StrAttrs.RemoveAll(x => x.Gid == Group && x.Sid == Sid);
            else player.SetStrAttr(Group, Sid, raw);
            return (Error(), null);
        }
        return (new JsonObject(), sync);

        bool CanEquip(CharacterInfo card, uint skinId)
        {
            if (skinId == 0) return reset || random && card.SkinId == 0;
            if (!Owned(player, skinId)) return false;
            var skin = owned[skinId];
            return (uint)(skin.TemplateId >> 16) == (uint)(card.TemplateId >> 16);
        }
    }

    internal static bool Owned(PlayerInstance player, uint id) =>
        player.InventoryManager.InventoryData.Skins.TryGetValue(id, out var skin) &&
        skin.ItemType == ItemTypeEnum.TYPE_CARD_SKIN && skin.ItemCount > 0 &&
        (skin.Expiration == 0 || skin.Expiration > DateTimeOffset.UtcNow.ToUnixTimeSeconds());
}
