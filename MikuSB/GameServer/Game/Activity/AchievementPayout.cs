using MikuSB.Data;
using MikuSB.Database;
using MikuSB.Database.Inventory;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Activity;

// One native achievement request can pay several objectives, then a chapter or point bonus.
// Keep their normal order and sync, but commit the player and inventory only once.
internal sealed class AchievementPayout(PlayerInstance player) : IDisposable
{
    private readonly uint[] attrs = player.Data.Attrs.Select(a => a.Val).ToArray();
    private readonly uint level = player.Data.Level, vigor = player.Data.Vigor;
    private readonly int exp = player.Data.Exp;
    private readonly uint next = player.InventoryManager.InventoryData.NextUniqueUid;
    private readonly Dictionary<BaseGameItemInfo, uint> stacks = [];
    private bool saved;

    // Previous successful objectives have already credited the in-memory balance. Reserve
    // a complete objective against that balance before changing its low receipt bit.
    internal bool Fits(IEnumerable<uint[]> rewards)
    {
        var bag = player.InventoryManager.InventoryData;
        var space = new OnlineRewards.ClaimSpace(new OnlineState(player, null));
        var newStacks = new HashSet<ulong>();
        uint equipment = 0;
        foreach (var configured in rewards)
        {
            // DLC mission 21335 omits the count. RewardGrant defaults it to one.
            uint[] row = configured.Length == 4 ? [.. configured, 1] : configured;
            if (row is not [> 0, > 0, > 0, > 0, > 0]) return false;
            var template = GameResourceTemplateId.FromGdpl(row);
            if (row[0] is 2 or 3 or 6)
            {
                var item = new SimpleItem { G = row[0], D = row[1], P = row[2], L = row[3], Count = row[4] };
                if (!MailEquipment.CanGrant(item, template)) return false;
                if (row[0] != 6) { equipment += row[4]; continue; }
                if (bag.Items.Values.FirstOrDefault(i => i.TemplateId == template) is { } part)
                {
                    if (part.ItemCount != 1 || part.Expiration != 0) return false;
                    continue;
                }
                newStacks.Add(template);
                continue;
            }
            if (space.OwnsProfile(row)) continue;
            if (!space.TryReserve(row)) return false;
            if (row[0] == 4 && RewardGrant.CashId(template) != 0) continue;
            BaseGameItemInfo? held;
            if (row[0] == 4)
            {
                var box = GameData.OtherItemData[template];
                if (box.LuaType == "playerexp_box") continue;
                var expiry = InventoryExpiry.ExpiresAt(box.Expiration, DateTimeOffset.UtcNow);
                held = bag.Items.Values.FirstOrDefault(i => i.TemplateId == template && i.Expiration == expiry);
                if (box.UseMode != 2 || (ulong)(held?.ItemCount ?? 0) + row[4] > (box.GMnum > 0 ? box.GMnum : 99999u))
                    return false;
            }
            else held = bag.Items.Values.FirstOrDefault(i => i.TemplateId == template);
            if (held == null) newStacks.Add(template);
            else
            {
                if (row[0] is not (4 or 5) || held.UniqueId == 0 || bag.Items.GetValueOrDefault(held.UniqueId) != held)
                    return false;
                stacks.TryAdd(held, held.ItemCount);
            }
        }
        var needed = equipment + (uint)newStacks.Count;
        var first = bag.NextUniqueUid;
        if ((ulong)first + needed > uint.MaxValue) return false;
        for (var id = first; id < first + needed; id++)
            if (id == 0 || InventoryFlags.Find(bag, id) != null || player.CharacterManager.GetCharacterByGUID(id) != null)
                return false;
        return true;
    }

    internal bool Commit(NtfSyncPlayer sync) =>
        saved = CommunityStore.Transaction(() => DatabaseHelper.TrySaveDatabaseType(player.Data) &&
            (sync.Items.Count == 0 || DatabaseHelper.TrySaveDatabaseType(player.InventoryManager.InventoryData)));

    public void Dispose()
    {
        if (saved) return;
        // XP, cash, points and task updates edit existing values or append new attributes.
        (player.Data.Level, player.Data.Exp, player.Data.Vigor) = (level, exp, vigor);
        var current = player.Data.Attrs;
        current.RemoveRange(attrs.Length, current.Count - attrs.Length);
        for (var i = 0; i < attrs.Length; i++) current[i].Val = attrs[i];
        foreach (var (stack, count) in stacks) stack.ItemCount = count;
        var bag = player.InventoryManager.InventoryData;
        while (bag.NextUniqueUid > next)
        {
            var id = --bag.NextUniqueUid;
            bag.Items.Remove(id);
            bag.Weapons.Remove(id);
            bag.SupportCards.Remove(id);
        }
    }
}
