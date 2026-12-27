using MikuSB.Database;
using MikuSB.GameServer.Game.Player;

namespace MikuSB.GameServer.Game.Community;

internal static class CommunityStore
{
    internal static bool Transaction(Func<bool> save)
    {
        var db = DatabaseHelper.sqlSugarScope;
        if (db == null) return false;
        try
        {
            return db.Ado.UseTran(() =>
            {
                if (!save()) throw new InvalidOperationException("Local player state could not be saved.");
            }).IsSuccess;
        }
        catch (Exception)
        {
            return false;
        }
    }

    internal static bool Write<T>(PlayerInstance player, uint slot, T value,
        PlayerInstance? peer = null, T? peerValue = null) where T : class
    {
        var original = GetSlot(player, slot);
        var other = peer == null ? null : GetSlot(peer, slot);
        OfflineState.Write(player, slot, value);
        if (peer != null) OfflineState.Write(peer, slot, peerValue!);
        var saved = peer == null
            ? DatabaseHelper.TrySaveDatabaseType(player.Data)
            : Transaction(() => DatabaseHelper.TrySaveDatabaseType(player.Data) && DatabaseHelper.TrySaveDatabaseType(peer.Data));
        if (saved) return true;
        Restore(player, slot, original);
        if (peer != null) Restore(peer, slot, other);
        return false;
    }

    internal static string? GetSlot(PlayerInstance player, uint slot) =>
        player.Data.StrAttrs.FirstOrDefault(x => x.Gid == OfflineState.ServerGroup && x.Sid == slot)?.Val;

    internal static void Restore(PlayerInstance player, uint slot, string? original)
    {
        if (original == null) OfflineState.Clear(player, slot);
        else player.SetStrAttr(OfflineState.ServerGroup, slot, original);
    }
}
