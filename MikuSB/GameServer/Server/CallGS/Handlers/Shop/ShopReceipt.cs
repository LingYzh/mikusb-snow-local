using MikuSB.Database;
using MikuSB.Database.Inventory;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Player;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Shop;

// These grants append equipment and roles, change stack counts, and write progress.
// Retain only the relevant counts, attribute values and allocation cursors, never a cloned bag.
internal sealed class ShopReceipt : IDisposable
{
    private readonly PlayerInstance player;
    private readonly uint[] attrs;
    private readonly string[] strings;
    private readonly (uint Level, int Exp, uint Vigor) core;
    private readonly (BaseGameItemInfo Item, uint Count)[]? stacks;
    private readonly uint cursor, first, nextRole;
    private readonly int roleCount;
    private bool committed;

    internal ShopReceipt(PlayerInstance player, bool inventory = true)
    {
        this.player = player;
        var data = player.Data;
        core = (data.Level, data.Exp, data.Vigor);
        attrs = data.Attrs.Select(a => a.Val).ToArray();
        strings = data.StrAttrs.Select(a => a.Val).ToArray();
        if (!inventory) return;
        var bag = player.InventoryManager.InventoryData;
        cursor = bag.NextUniqueUid;
        InventoryFlags.RepairNextUniqueUid(player);
        first = bag.NextUniqueUid;
        var roles = player.CharacterManager.CharacterData;
        roleCount = roles.Characters.Count;
        nextRole = roles.NextCharacterGuid;
        stacks = bag.Items.Values.Where(t => t.ItemType is ItemTypeEnum.TYPE_SUPPLIES or ItemTypeEnum.TYPE_USEABLE)
            .Select(t => (t, t.ItemCount)).ToArray();
    }

    internal bool Commit()
    {
        if (stacks == null) return committed = DatabaseHelper.TrySaveDatabaseType(player.Data);
        var roles = player.CharacterManager.CharacterData;
        return committed = CommunityStore.Transaction(() =>
            DatabaseHelper.TrySaveDatabaseType(player.InventoryManager.InventoryData) &&
            (roles.Characters.Count == roleCount || DatabaseHelper.TrySaveDatabaseType(roles)) &&
            DatabaseHelper.TrySaveDatabaseType(player.Data));
    }

    public void Dispose()
    {
        if (committed) return;
        var data = player.Data;
        (data.Level, data.Exp, data.Vigor) = core;
        data.Attrs.RemoveRange(attrs.Length, data.Attrs.Count - attrs.Length);
        data.StrAttrs.RemoveRange(strings.Length, data.StrAttrs.Count - strings.Length);
        for (var i = 0; i < attrs.Length; i++) data.Attrs[i].Val = attrs[i];
        for (var i = 0; i < strings.Length; i++) data.StrAttrs[i].Val = strings[i];
        if (stacks == null) return;
        var bag = player.InventoryManager.InventoryData;
        var roles = player.CharacterManager.CharacterData;
        roles.Characters.RemoveRange(roleCount, roles.Characters.Count - roleCount);
        roles.NextCharacterGuid = nextRole;
        for (var id = first; id < bag.NextUniqueUid; id++)
        {
            bag.Items.Remove(id);
            bag.Weapons.Remove(id);
            bag.SupportCards.Remove(id);
            bag.Skins.Remove(id);
        }
        bag.NextUniqueUid = cursor;
        foreach (var (item, count) in stacks)
        {
            if (item.ItemCount == count) continue;
            item.ItemCount = count;
            bag.Items[item.UniqueId] = item;
        }
    }
}
