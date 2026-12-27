using MikuSB.Data;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Festival;
using MikuSB.GameServer.Game.House;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Activity;

public static partial class LocalEventRewards
{
    internal static bool Owned(PlayerInstance player, IReadOnlyList<uint> row)
    {
        if (row is not [1 or 7 or 10 or 15, _, _, _, 1]) return false;
        var id = GameResourceTemplateId.FromGdpl(row);
        return row[0] switch
        {
            1 => player.CharacterManager.GetCharacter(id) is { Expiration: 0, Count: > 0 },
            7 => player.InventoryManager.InventoryData.Skins.Values.Any(i => i.TemplateId == id && i.Expiration == 0 && i.ItemCount > 0),
            _ => player.InventoryManager.InventoryData.Items.Values.Any(i => i.TemplateId == id && i.Expiration == 0 && i.ItemCount > 0)
        };
    }

    // Use the existing transactional grant, including its staged character + default gear.
    // The envelope is never delivered or added to the mailbox. Retry rolls use the same seed.
    private static async Task<bool> Grant(PlayerInstance player, NtfSyncPlayer sync, Ledger ledger,
        uint id, uint step, IReadOnlyList<IReadOnlyList<uint>> rewards)
    {
        var batch = new Mail { Pid = (ulong)player.Uid, Mid = ((ulong)id << 32) | step };
        foreach (var row in rewards)
        {
            if (Owned(player, row)) continue;
            batch.Attachments.Add(new SimpleItem { G = row[0], D = row[1], P = row[2], L = row[3], Count = row[4] });
        }
        if (batch.Attachments.Count == 0) return CommunityStore.Write(player, Slot, ledger);
        var posted = await MailAward.Grant(player, batch, () => OfflineState.Write(player, Slot, ledger), Slot);
        if (posted == null) return false;
        sync.MergeFrom(posted);
        return true;
    }

    // These actions update existing attributes in place and append new ones.
    private sealed class Progress(PlayerInstance player, uint first, uint second)
    {
        private readonly int count = player.Data.Attrs.Count;
        private readonly (PlayerAttr Attr, uint Value)[] before = player.Data.Attrs
            .Where(a => a.Gid == first || a.Gid == second).Select(a => (a, a.Val)).ToArray();

        public void Restore()
        {
            foreach (var (attr, value) in before) attr.Val = value;
            var attrs = player.Data.Attrs;
            attrs.RemoveRange(count, attrs.Count - count);
        }
    }

    private static async Task<bool> CommitWish(PlayerInstance player, NtfSyncPlayer sync, uint id, Ledger ledger)
    {
        // Wish 701 can also restore island tasks already reached in this save.
        var progress = new Progress(player, HouseStoryProgress.Wish, 163);
        var saved = false;
        try
        {
            var story = new HouseStoryProgress(player, sync, HouseStoryProgress.Wish);
            saved = await story.AdvanceLocalWish(id) && CommunityStore.Write(player, Slot, ledger);
            return saved;
        }
        finally
        {
            if (!saved) progress.Restore();
        }
    }

    private static async Task<bool> CommitBoard(PlayerInstance player, NtfSyncPlayer sync, uint[] ids) =>
        (await BoardMissions.ClaimLocal(player, sync, ids)).Count > 0;
}
