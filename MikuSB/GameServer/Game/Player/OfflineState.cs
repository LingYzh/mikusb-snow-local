using MikuSB.Database;
using System.Text.Json;

namespace MikuSB.GameServer.Game.Player;

// Store small, server-only records in the existing JSON field. Never send these through
// Player.StrAttrs: the client has its own layout for each activity and its own size limits.
internal static class OfflineState
{
    internal const uint ServerGroup = 10020;

    internal static T Read<T>(PlayerInstance player, uint slot) where T : class, new()
    {
        var raw = player.Data.StrAttrs.FirstOrDefault(x => x.Gid == ServerGroup && x.Sid == slot)?.Val;
        if (string.IsNullOrEmpty(raw)) return new T();
        // An unreadable claim ledger must not silently become an empty, payable ledger.
        return JsonSerializer.Deserialize<T>(raw) ?? throw new JsonException($"Invalid offline record {slot}.");
    }

    private static readonly JsonSerializerOptions LedgerJson = new() { AllowDuplicateProperties = false };

    // A missing ledger is a new save. An existing blank or conflicting ledger
    // must not become an empty claim history. Leave the original rows untouched.
    internal static T ReadLedger<T>(PlayerInstance player, uint slot) where T : class, new()
    {
        string? raw = null;
        foreach (var row in player.Data.StrAttrs)
        {
            if (row.Gid != ServerGroup || row.Sid != slot) continue;
            if (raw != null || string.IsNullOrWhiteSpace(row.Val))
                throw new JsonException($"Ambiguous offline record {slot}.");
            raw = row.Val;
        }
        return raw == null ? new T() : JsonSerializer.Deserialize<T>(raw, LedgerJson)
            ?? throw new JsonException($"Invalid offline record {slot}.");
    }

    internal static void Write<T>(PlayerInstance player, uint slot, T data)
    {
        var value = JsonSerializer.Serialize(data);
        player.SetStrAttr(ServerGroup, slot, value);
        DatabaseHelper.MarkDirty(player.Uid);
    }

    internal static void Clear(PlayerInstance player, uint slot)
    {
        if (player.Data.StrAttrs.RemoveAll(x => x.Gid == ServerGroup && x.Sid == slot) > 0)
            DatabaseHelper.MarkDirty(player.Uid);
    }
}
