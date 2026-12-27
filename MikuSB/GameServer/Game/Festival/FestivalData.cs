using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.Proto;
using MikuSB.Util;

namespace MikuSB.GameServer.Game.Festival;

// Read the exported tables once. Paths and index names come from handlers, never from a request.
internal static class FestivalData
{
    private static readonly ConcurrentDictionary<string, Lazy<JsonObject[]>> Tables = new();
    private static readonly ConcurrentDictionary<(string, string), Dictionary<uint, JsonObject>> Indexes = new();

    internal static JsonObject[] Rows(string table) => Tables.GetOrAdd(table, path => new(() =>
    {
        var file = Path.Combine(ConfigManager.Config.Path.ResourcePath, path + ".json");
        if (!File.Exists(file)) return [];
        using var stream = File.OpenRead(file);
        return JsonNode.Parse(stream) switch
        {
            JsonObject row => [row],
            JsonArray array => array.OfType<JsonObject>().ToArray(),
            _ => []
        };
    })).Value;

    internal static JsonObject? Row(string table, uint key, string field = "ID") =>
        key == 0 ? null : Indexes.GetOrAdd((table, field), k => Rows(k.Item1).Where(r => r.U(k.Item2) > 0)
            .GroupBy(r => r.U(k.Item2)).ToDictionary(g => g.Key, g => g.Last())).GetValueOrDefault(key);

    internal static uint U(this JsonNode? node, string key) => node is JsonObject obj ? Num(obj[key]) : 0;
    internal static uint Num(this JsonNode? node)
    {
        if (node is not JsonValue value) return 0;
        if (value.TryGetValue<uint>(out var u)) return u;
        if (value.TryGetValue<int>(out var i) && i > 0) return (uint)i;
        if (value.TryGetValue<double>(out var d) && d is > 0 and <= uint.MaxValue && d == Math.Truncate(d)) return (uint)d;
        return uint.TryParse(ScriptRequest.Text(value), out u) ? u : 0;
    }
    internal static uint At(this JsonNode? node, int i) => node is JsonArray array && i >= 0 && i < array.Count ? array[i].Num() : 0;
    internal static uint[] Ids(this JsonNode? node) => node is JsonArray array ? array.Select(Num).ToArray() : [];
    internal static IEnumerable<JsonArray> Arrays(this JsonNode? node) => node is JsonArray a ? a.OfType<JsonArray>() : [];
    internal static uint[][] Awards(this JsonNode? node)
    {
        if (node is not JsonArray a || a.Count == 0) return [];
        var rows = a[0] is JsonArray ? a.Arrays().Select(Ids) : [a.Ids()];
        return rows.Where(r => r.Length is 4 or 5 && r[0] > 0 && (r.Length == 4 || r[4] > 0)).ToArray();
    }

    internal static long Timestamp(JsonNode? node) =>
        DateTime.TryParseExact(ScriptRequest.Text(node)?.Trim('[', ']'), "yyyyMMddHHmm",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? new DateTimeOffset(time, TimeSpan.FromHours(8)).ToUnixTimeSeconds() : 0;

    internal static JsonObject? Latest(string table, string start = "StartTime")
    {
        var stamp = DateTime.UtcNow.AddHours(8).ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);
        return Rows(table).Where(row => string.CompareOrdinal(ScriptRequest.Text(row[start])?.Trim('[',']'), stamp) <= 0)
            .MaxBy(row => ScriptRequest.Text(row[start]), StringComparer.Ordinal);
    }
    internal static JsonObject Error(string field = "sErr") => new() { [field] = "error.BadParam" };
    internal static uint NewSeed() => (uint)Random.Shared.Next(1, int.MaxValue);
}

internal sealed class FestivalPlayer(PlayerInstance player, NtfSyncPlayer sync)
{
    // Only index groups requested as a batch, e.g. recycling several hundred cards at once.
    private Dictionary<uint, Dictionary<uint, PlayerAttr>>? indexed;
    internal PlayerInstance Player => player;
    internal NtfSyncPlayer Sync => sync;
    internal uint Get(uint gid, uint sid) => indexed?.TryGetValue(gid, out var fields) == true
        ? fields.GetValueOrDefault(sid)?.Val ?? 0
        : player.Data.Attrs.FirstOrDefault(a => a.Gid == gid && a.Sid == sid)?.Val ?? 0;
    internal Dictionary<uint, uint> Values(uint gid)
    {
        indexed ??= [];
        if (!indexed.TryGetValue(gid, out var fields))
        {
            indexed[gid] = fields = [];
            foreach (var attr in player.Data.Attrs)
                if (attr.Gid == gid) fields.TryAdd(attr.Sid, attr);
        }
        return fields.ToDictionary(pair => pair.Key, pair => pair.Value.Val);
    }
    internal string? Str(uint gid, uint sid) => player.Data.StrAttrs.FirstOrDefault(a => a.Gid == gid && a.Sid == sid)?.Val;
    internal void Set(uint gid, uint sid, uint value)
    {
        PlayerAttr attr;
        if (indexed?.TryGetValue(gid, out var fields) == true)
        {
            if (!fields.TryGetValue(sid, out attr!))
            {
                fields[sid] = attr = new PlayerAttr { Gid = gid, Sid = sid };
                player.Data.Attrs.Add(attr);
            }
        }
        else attr = RewardGrant.GetOrCreateAttr(player, gid, sid);
        attr.Val = value;
        RewardGrant.SyncAttr(player, sync, attr);
    }
    internal void Inc(uint gid, uint sid, uint amount = 1) => Set(gid, sid, (uint)Math.Min(uint.MaxValue, (ulong)Get(gid, sid) + amount));
    internal void Text(uint gid, uint sid, string value)
    {
        player.SetStrAttr(gid, sid, value);
        sync.CustomStr[player.ToShiftedAttrKey(gid, sid)] = value;
    }
    // A retry can follow a lost sync. Send the current values, never reapply the award.
    internal void Resend(Func<uint, uint, bool> includes)
    {
        foreach (var attr in player.Data.Attrs)
            if (includes(attr.Gid, attr.Sid)) RewardGrant.SyncAttr(player, sync, attr);
    }

    internal async Task<JsonArray> Give(IEnumerable<uint[]> items)
    {
        var rows = items.ToArray();
        await RewardGrant.GrantManyAsync(player, sync, rows);
        return RewardGrant.ToAwardArray(rows);
    }
    internal uint Begin(uint slot, uint id, uint mode = 0, uint difficulty = 0)
    {
        var seed = FestivalData.NewSeed();
        OfflineState.Write(player, slot, new FestivalRun { Id = id, Seed = seed, Mode = mode, Difficulty = difficulty });
        return seed;
    }
    internal FestivalRun? Run(uint slot, uint id, uint seed, bool requireSeed = true)
    {
        var run = OfflineState.Read<FestivalRun>(player, slot);
        return id > 0 && run?.Id == id && run.Seed > 0 && (!requireSeed || run.Seed == seed) ? run : null;
    }
}

internal sealed class FestivalRun
{
    public uint Id { get; set; }
    public uint Seed { get; set; }
    public uint Mode { get; set; }
    public uint Difficulty { get; set; }
    public bool? Won { get; set; }
    public JsonObject? Result { get; set; }
}

internal abstract class FestivalAction : OfflineActionHandler
{
    internal override string ResponseApi(string api) => api switch
    {
        "DreamCard_LevelOut" or "DreamCard_UpdateData3" or "DreamCard_CleanData" or
        "FishingServer_ReadFishRecord" or "ClimbTowerLogic_TowerGiveUp" or "DonoDuelArena_LevelFail" or
        "GirlRush_LevelFail" or "FunTimed_LevelExit" or "Chess_LevelFail" or "RichManLoveLogic_EnterMapLog" or
        "chess.apply_map_complete" or "chess.apply_on_map_save" or "chess.client_operation_log" => "",
        "chess.apply_get_reward" => "chess.get_reward_callback",
        "DreamCard_EndlessLevelSettlement" => "DreamCard_LevelSettlement",
        "BossLogic_OneClicReward" => "BossLogic_GetReward",
        "TargetShoot_C2SMsg" => "TargetShoot_S2CMsg",
        _ => api
    };

    internal sealed override async Task<(JsonNode Payload, NtfSyncPlayer? Sync)> Execute(PlayerInstance player, string api, JsonNode? args)
    {
        var sync = new NtfSyncPlayer();
        var context = new FestivalPlayer(player, sync);
        return (await Apply(context, api, args as JsonObject ?? new(), args as JsonArray), sync);
    }
    internal abstract Task<JsonNode> Apply(FestivalPlayer p, string api, JsonObject req, JsonArray? list);
}
