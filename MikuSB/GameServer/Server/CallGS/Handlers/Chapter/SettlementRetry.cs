using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Chapter;

// Reconnect.lua keeps one settlement in flight, retrying its unchanged body five times at 2 s.
// The gameplay handler always validates the request first. Fill missing fields only on an
// identical confirmed receipt. Never reissue grants, restore an old balance or convert an error.
internal sealed record SettlementRetry(PlayerInstance Owner, string Request, string Reply, long Started, NtfSyncPlayer Changes)
{
    // Chapter handlers consume a seed once, then return an empty list on resend.
    // Keep the original result but calculate the inventory delta from the current save.
    internal static SettlementRetry? Find(Connection connection, string request, long now)
    {
        if (connection.LastSettlement is not { } last) return null;
        if (!ReferenceEquals(last.Owner, connection.Player) || now - last.Started is < 0 or > 12000)
        {
            connection.LastSettlement = null;
            return null;
        }
        return request == last.Request ? last : null;
    }

    internal static NtfSyncPlayer? Recover(Connection connection, string request, string reply,
        NtfSyncPlayer? sync, long now)
    {
        if (connection.Player is not { } player) return sync;
        if (Find(connection, request, now) is { } last && reply == last.Reply)
            return last.Current(sync ?? new NtfSyncPlayer());

        if (sync is { } delta && (delta.Custom.Count + delta.CustomStr.Count + delta.Items.Count +
            delta.Core.Count + delta.Money.Count != 0))
            connection.LastSettlement = new SettlementRetry(player, request, reply, now, delta);
        return sync;
    }

    private NtfSyncPlayer Current(NtfSyncPlayer sync)
    {
        if (Changes.Custom.Count != 0)
            foreach (var attr in Owner.Data.Attrs)
            {
                var packed = Owner.ToPackedAttrKey(attr.Gid, attr.Sid);
                var shifted = Owner.ToShiftedAttrKey(attr.Gid, attr.Sid);
                if (Changes.Custom.ContainsKey(packed)) sync.Custom.TryAdd(packed, attr.Val);
                if (Changes.Custom.ContainsKey(shifted)) sync.Custom.TryAdd(shifted, attr.Val);
            }
        if (Changes.CustomStr.Count != 0)
            foreach (var attr in Owner.Data.StrAttrs)
            {
                if (attr.Gid == OfflineState.ServerGroup) continue;
                var key = Owner.ToShiftedAttrKey(attr.Gid, attr.Sid);
                if (Changes.CustomStr.ContainsKey(key)) sync.CustomStr.TryAdd(key, attr.Val);
            }
        if (Changes.Core.ContainsKey((uint)PlayerCoreAttribute.Level))
            sync.Core[(uint)PlayerCoreAttribute.Level] = Owner.Data.Level;
        if (Changes.Core.ContainsKey((uint)PlayerCoreAttribute.Exp))
            sync.Core[(uint)PlayerCoreAttribute.Exp] = (uint)Math.Max(0, Owner.Data.Exp);
        if (Changes.Core.ContainsKey((uint)PlayerCoreAttribute.Vigor) ||
            Changes.Core.ContainsKey((uint)PlayerCoreAttribute.VigorTime))
            Owner.SyncVigor(sync);
        if (Changes.Money.Count != 0)
            foreach (var (key, value) in Owner.BuildMoneySync()) sync.Money.TryAdd(key, value);

        if (Changes.Items.Count == 0) return sync;
        var sent = sync.Items.Select(item => item.Id).ToHashSet();
        foreach (var old in Changes.Items)
        {
            if (old.Id is 0 or > uint.MaxValue || !sent.Add(old.Id)) continue;
            var id = (uint)old.Id;
            var item = InventoryFlags.Find(Owner.InventoryManager.InventoryData, id);
            if (item?.TemplateId == old.Template) sync.Items.Add(item.ToProto());
            else if (Owner.CharacterManager.GetCharacterByGUID(id) is { } role && role.TemplateId == old.Template)
                sync.Items.Add(role.ToProto());
            else if (item == null)
                sync.Items.Add(new Item { Id = old.Id, Template = old.Template, Count = 0 });
        }
        return sync;
    }
}
