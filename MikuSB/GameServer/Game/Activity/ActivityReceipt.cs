using MikuSB.Database;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Activity;

// Activity and calendar handlers change progress in place and append attributes.
// Keep these staged values and outgoing notifications private until the entire
// batch (including any new stacks) has been saved by the shared grant transaction.
internal sealed class ActivityReceipt(PlayerInstance player) : IDisposable
{
    private readonly uint[] before = player.Data.Attrs.Select(a => a.Val).ToArray();
    private bool saved;
    internal NtfSyncPlayer Sync { get; } = new();

    internal async Task<bool> Commit(uint activity, uint step, IReadOnlyList<IReadOnlyList<uint>> rows,
        Action? onGrant = null, uint? slot = null)
    {
        if (rows.Count == 0)
        {
            // E.g. one of the first four daily tasks, before the group prize.
            if (Sync.Custom.Count == 0 && onGrant == null) return saved = true;
            var previous = slot is { } key ? CommunityStore.GetSlot(player, key) : null;
            try
            {
                onGrant?.Invoke();
                saved = CommunityStore.Transaction(() => DatabaseHelper.TrySaveDatabaseType(player.Data));
                return saved;
            }
            finally
            {
                if (!saved && slot is { } ledger) CommunityStore.Restore(player, ledger, previous);
            }
        }
        var batch = new Mail { Pid = (ulong)player.Uid, Mid = ((ulong)activity << 32) | step };
        foreach (var row in rows)
        {
            if (row.Count is not (4 or 5)) return false;
            batch.Attachments.Add(new SimpleItem
            {
                G = row[0], D = row[1], P = row[2], L = row[3], Count = row.Count == 5 ? row[4] : 1
            });
        }
        var delta = await MailAward.Grant(player, batch, onGrant ?? NoChange, slot);
        if (delta == null) return false;
        saved = true;
        Sync.MergeFrom(delta);
        return true;
    }

    private static void NoChange() { }

    public void Dispose()
    {
        if (saved) return;
        var attrs = player.Data.Attrs;
        attrs.RemoveRange(before.Length, attrs.Count - before.Length);
        for (var i = 0; i < before.Length; i++) attrs[i].Val = before[i];
    }
}
