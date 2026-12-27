using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Gacha;

// A single snapshot drives the local menu, its confirmation and the draw response.
// The game day rolls at 04:00 (UTC+8), the same boundary as the other daily tasks.
internal readonly record struct LocalDrawCounts(uint Total, uint Today, uint Day)
{
    internal JsonObject ToJson() => new()
    {
        ["nTotal"] = Total, ["nToday"] = Today,
        ["nReset"] = ((long)Day + 1) * 86400 - 4 * 3600
    };

    internal LocalDrawCounts Add(uint amount) => new(Total + amount, Today + amount, Day);
}

// Gacha.GetRecordIDs groups pulls by ProtectTag, including a selection's linked pool.
// Keep the compact log private to this save. Login never sends it to other screens.
internal sealed class LocalDrawHistory
{
    private const uint Slot = 523;
    private const int MaxRows = 200;
    private const long Window = 91L * 86400;

    public sealed record Draw(uint Pool, long Time, uint[] Item);
    public Dictionary<uint, List<Draw>> Groups { get; init; } = [];
    public uint Day { get; set; }

    internal static LocalDrawHistory Read(PlayerInstance player) =>
        OfflineState.Read<LocalDrawHistory>(player, Slot);

    internal LocalDrawCounts Counts(uint total, uint daily, long now)
    {
        var today = OfflineActivityState.SignDay(now);
        // Old builds incremented the daily attribute forever. Only dated pulls
        // can identify today's usage before the first day-stamped settlement.
        if (Day == 0)
            daily = (uint)Groups.Values.Sum(rows => rows.Count(draw =>
                OfflineActivityState.SignDay(draw.Time) == today));
        else if (Day != today)
            daily = 0;
        return new LocalDrawCounts(total, daily, today);
    }

    private static uint Group(GachaExcel cfg) => cfg.ProtectTag ?? (0x80000000 | cfg.ID);

    internal void Append(PlayerInstance player, GachaExcel cfg, List<List<uint>> awards, long now)
    {
        Day = OfflineActivityState.SignDay(now);
        var key = Group(cfg);
        if (!Groups.TryGetValue(key, out var rows)) Groups[key] = rows = [];
        rows.RemoveAll(row => now - row.Time > Window);
        foreach (var award in awards) rows.Add(new Draw(cfg.ID, now, [.. award]));
        if (rows.Count > MaxRows) rows.RemoveRange(0, rows.Count - MaxRows);
        OfflineState.Write(player, Slot, this);
    }

    internal JsonArray Records(GachaExcel cfg, long now)
    {
        var records = new JsonArray();
        if (!Groups.TryGetValue(Group(cfg), out var rows)) return records;
        for (var i = rows.Count - 1; i >= 0; i--)
        {
            var row = rows[i];
            if (now - row.Time > Window || row.Item is not [var g, var d, var p, var l]) continue;
            records.Add(new JsonObject
            {
                ["tbGDPL"] = new JsonArray(g, d, p, l), ["nTime"] = row.Time, ["nOrder"] = i + 1
            });
        }
        return records;
    }
}

[CallGSApi("LocalGacha_Records")]
internal sealed class LocalGachaRecords : OfflineImmediateAction
{
    internal override (JsonNode Payload, NtfSyncPlayer? Sync) Apply(PlayerInstance player, string api, JsonNode? args)
    {
        var request = args as JsonObject;
        var id = ScriptRequest.UInt(request?["nGachaId"]);
        var serial = ScriptRequest.UInt(request?["nLocalRequest"]);
        var reply = new JsonObject { ["nGachaId"] = id, ["nLocalRequest"] = serial };
        if (serial == 0 || OfflineGachaCatalog.Find(id) == null)
            reply["sErr"] = "error.BadParam";
        else
            reply["tbRecords"] = LocalDrawHistory.Read(player).Records(
                GameData.GachaData[id], DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        return (reply, null);
    }
}
