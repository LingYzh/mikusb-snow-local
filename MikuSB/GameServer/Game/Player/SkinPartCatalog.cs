using MikuSB.Data;
using MikuSB.Enums.Item;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Game.Player;

// card_skin_parts.CardSkinID is a single four-number GDPL, not the nested "profile" field.
internal static class SkinPartCatalog
{
    internal static async ValueTask<bool> CompleteOfflineSet(PlayerInstance player)
    {
        var bag = player.InventoryManager.InventoryData;
        if (GameData.CardSkinData.Count == 0 || bag.Skins.Count < GameData.CardSkinData.Count) return false;
        var skins = bag.Skins.Values.Where(x => x is { ItemType: ItemTypeEnum.TYPE_CARD_SKIN, ItemCount: > 0, Expiration: 0 })
            .Select(x => x.TemplateId).ToHashSet();
        if (!GameData.CardSkinData.Values.All(x => skins.Contains(
            GameResourceTemplateId.FromGdpl(x.Genre, x.Detail, x.Particular, x.Level)))) return false;

        var present = bag.Items.Values.Where(x => x.ItemType == ItemTypeEnum.TYPE_CARD_SKIN_PART)
            .Select(x => x.TemplateId).ToHashSet();
        var changed = false;
        foreach (var (skin, part, _) in Entries())
        {
            if (!skins.Contains(skin) || !present.Add(part)) continue;
            var added = await player.InventoryManager.AddSkinPartItem(ItemTypeEnum.TYPE_CARD_SKIN_PART,
                (ushort)(part >> 16), (ushort)(part >> 32), (ushort)(part >> 48), sendPacket: false);
            changed |= added != null;
        }
        return changed;
    }

    internal static IEnumerable<(ulong Skin, ulong Part, uint Slot)> Entries()
    {
        foreach (var row in Rows("item/templates/card_skin_parts"))
        {
            var skin = Numbers(row["CardSkinID"]);
            if (skin.Length != 4 || Value(row, "Close") != 0 ||
                !GameData.CardSkinPartsData.TryGetValue(Value(row, "Icon"), out var part) ||
                part.Detail is < 1 or > 10) continue;
            yield return (GameResourceTemplateId.FromGdpl(skin), part.TemplateId, part.Detail);
        }
    }
}
