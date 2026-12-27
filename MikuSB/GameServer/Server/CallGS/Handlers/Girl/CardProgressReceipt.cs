using MikuSB.Database;
using MikuSB.Database.Character;
using MikuSB.Database.Inventory;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Player;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Girl;

// Training edits one card, the exact stacks it consumes and the player's progress attributes.
// A failed transaction must leave both the current session and the next login unchanged.
internal sealed class CardProgressReceipt(PlayerInstance player, CharacterInfo card) : IDisposable
{
    private readonly (uint Level, int Exp, uint Break, uint ProLevel) previous =
        (card.Level, card.Exp, card.Break, card.ProLevel);
    private readonly uint[] spines = card.Spines.ToArray();
    private readonly uint[] attributes = player.Data.Attrs.Select(a => a.Val).ToArray();
    private readonly string[] strings = player.Data.StrAttrs.Select(a => a.Val).ToArray();
    private readonly Dictionary<BaseGameItemInfo, uint> materials = [];
    private bool saved;

    internal void Watch(BaseGameItemInfo? stack)
    {
        if (stack != null) materials.TryAdd(stack, stack.ItemCount);
    }

    internal bool Commit() => saved = CommunityStore.Transaction(() =>
        DatabaseHelper.TrySaveDatabaseType(player.Data) &&
        (materials.Count == 0 || DatabaseHelper.TrySaveDatabaseType(player.InventoryManager.InventoryData)) &&
        DatabaseHelper.TrySaveDatabaseType(player.CharacterManager.CharacterData));

    public void Dispose()
    {
        if (saved) return;
        (card.Level, card.Exp, card.Break, card.ProLevel) = previous;
        card.Spines.Clear();
        card.Spines.AddRange(spines);
        foreach (var (item, count) in materials)
        {
            item.ItemCount = count;
            player.InventoryManager.InventoryData.Items[item.UniqueId] = item;
        }
        var attrs = player.Data.Attrs;
        attrs.RemoveRange(attributes.Length, attrs.Count - attributes.Length);
        for (int i = 0; i < attributes.Length; ++i) attrs[i].Val = attributes[i];
        var text = player.Data.StrAttrs;
        text.RemoveRange(strings.Length, text.Count - strings.Length);
        for (int i = 0; i < strings.Length; ++i) text[i].Val = strings[i];
    }
}
