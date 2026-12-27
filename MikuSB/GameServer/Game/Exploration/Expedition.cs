using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using MikuSB.Util;

namespace MikuSB.GameServer.Game.Exploration;

// Keep tables and all derived indexes in the same resource root. A day refresh can run
// before the first exploration command, including while another resource set is in use.
internal sealed class ExplorationCache<T>(Func<T> load)
{
    private readonly ConcurrentDictionary<string, Lazy<T>> roots = new();
    internal T Value => roots.GetOrAdd(ConfigManager.Config.Path.ResourcePath,
        static (_, factory) => new Lazy<T>(factory), load).Value;
}

// Resource arrays are immutable after publication. Only configuration paths, never request data, are passed here.
internal static class ExplorationTables
{
    private static readonly ExplorationCache<ConcurrentDictionary<string, JsonObject[]>> Tables = new(() => new());
    private static readonly ExplorationCache<ConcurrentDictionary<(string Path, string Key), Dictionary<uint, JsonObject>>> Indexes = new(() => new());

    internal static JsonObject[] Rows(string path) => Tables.Value.GetOrAdd(path, static relative =>
    {
        var file = Path.Combine(OfflineActivityState.ResourceRoot, relative + ".json");
        if (!File.Exists(file)) return [];
        using var stream = File.OpenRead(file);
        return JsonNode.Parse(stream) is JsonArray rows ? rows.OfType<JsonObject>().ToArray() : [];
    });

    internal static JsonObject? Find(string path, uint id, string key = "ID") =>
        Indexes.Value.GetOrAdd((path, key), static k =>
        {
            Dictionary<uint, JsonObject> index = [];
            foreach (var row in Rows(k.Path))
                if (row.U(k.Key) is > 0 and var n)
                    index[n] = row;
            return index;
        }).GetValueOrDefault(id);

    internal static double Number(this JsonNode? node) =>
        node is JsonValue && double.TryParse(node.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
            && double.IsFinite(x) ? x : 0;
    internal static string TimeText(JsonNode? v) => (v.At(0) ?? v)?.ToString() ?? "";
    internal static uint U(this JsonNode? node) =>
        node is JsonValue && uint.TryParse(node.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
    internal static uint U(this JsonNode? row, string key) => (row as JsonObject)?[key].U() ?? 0;
    internal static bool Yes(this JsonNode? node) => node is JsonValue && (node.ToString() is "true" or "1");
    internal static JsonNode? At(this JsonNode? node, int offset) =>
        node is JsonArray a && (uint)offset < a.Count ? a[offset] : null;
    internal static IEnumerable<JsonNode?> Values(this JsonNode? node) => node switch
    {
        JsonArray a => a,
        JsonObject o => o.Select(k => k.Value),
        _ => []
    };
    internal static uint[] Numbers(this JsonNode? node) => node.Values().Select(n => n.U()).ToArray();
    internal static uint[][] Items(this JsonNode? node) =>
        node.Values().OfType<JsonArray>().Select(a => a.Numbers()).Where(a => a.Length >= 4 && a[0] > 0).ToArray();
    internal static JsonObject Bad(string code = "error.BadParam") => new() { ["sErr"] = code };

    internal static JsonObject? Latest(string file, string start = "StartTime", string end = "EndTime")
    {
        var now = DateTime.Now;
        var candidates = Rows(file).Where(x => OfflineActivityState.ParseTime(TimeText(x[start])) <= now)
            .OrderByDescending(x => TimeText(x[start])).ToArray();
        return candidates.FirstOrDefault(x => OfflineActivityState.ParseTime(TimeText(x[end])) > now)
            ?? candidates.FirstOrDefault();
    }

    internal static uint Weighted(IEnumerable<(uint Id, uint Weight)> options)
    {
        var list = options.Where(p => p.Weight != 0).ToArray();
        var sum = list.Sum(p => (long)p.Weight);
        if (sum == 0) return 0;
        var roll = Random.Shared.NextInt64(sum);
        foreach (var (id, weight) in list)
            if ((roll -= weight) < 0) return id;
        return 0;
    }

    internal static uint StarMask(JsonNode? condition)
    {
        var count = condition switch
        {
            JsonObject o => o.Count, JsonArray a => a.Count,
            JsonValue v => Math.Max(0, v.ToString().Count(c => c == '{') - 1), _ => 0
        };
        return (1u << Math.Min(8, count)) - 1;
    }

    internal static IEnumerable<(uint Threshold, uint[][] Awards)> Milestones(JsonNode? rewards)
    {
        if (rewards is JsonObject map)
        {
            foreach (var (k, value) in map)
                if (uint.TryParse(k, out var target)) yield return (target, value.Items());
        }
        else if (rewards is JsonArray list)
        {
            foreach (var pair in list) yield return (pair.At(0).U(), pair.At(1).Items());
        }
    }
}

internal sealed class ExploreRun
{
    public uint Level { get; set; }
    public uint Seed { get; set; }
    public uint Chapter { get; set; }
    public uint Team { get; set; }
    public uint Count { get; set; } = 1;
    public bool Free { get; set; }
    public JsonObject? Options { get; set; }
}

// An instance is scoped to one request. Only bulk callers build an attribute index.
internal sealed class Expedition(PlayerInstance player, NtfSyncPlayer? sync = null)
{
    internal PlayerInstance Player => player;
    internal NtfSyncPlayer Sync { get; } = sync ?? new();
    internal bool Changed { get; private set; }
    internal bool Cleared { get; private set; }
    private Dictionary<(uint, uint), PlayerAttr>? index;
    internal void Index()
    {
        if (index != null) return;
        index = [];
        foreach (var a in player.Data.Attrs) index.TryAdd((a.Gid, a.Sid), a);
    }
    private PlayerAttr? Attr(uint g, uint s) => index != null ? index.GetValueOrDefault((g, s))
        : player.Data.Attrs.FirstOrDefault(a => a.Gid == g && a.Sid == s);
    internal uint Get(uint g, uint s) => Attr(g, s)?.Val ?? 0;
    internal void Set(uint g, uint s, uint value)
    {
        var attr = Attr(g, s);
        if ((attr?.Val ?? 0) == value) return;
        if (attr == null)
        {
            attr = new PlayerAttr { Gid = g, Sid = s };
            player.Data.Attrs.Add(attr);
            index?.TryAdd((g, s), attr);
        }
        attr.Val = value;
        RewardGrant.SyncAttr(player, Sync, attr);
        Changed = true;
    }
    internal void Add(uint g, uint s, uint n) => Set(g, s, (uint)Math.Min(uint.MaxValue, (ulong)Get(g, s) + n));
    internal void Max(uint g, uint s, uint value) => Set(g, s, Math.Max(Get(g, s), value));
    internal void Str(uint g, uint s, JsonNode node)
    {
        var raw = node.ToJsonString();
        player.SetStrAttr(g, s, raw);
        Sync.CustomStr[player.ToShiftedAttrKey(g, s)] = raw;
        Changed = true;
    }
    internal JsonNode? Str(uint g, uint s)
    {
        var text = player.Data.StrAttrs.FirstOrDefault(a => a.Gid == g && a.Sid == s)?.Val;
        if (string.IsNullOrEmpty(text)) return null;
        try { return JsonNode.Parse(text); } catch (JsonException) { return null; }
    }
    internal JsonObject Begin(uint slot, ExploreRun run)
    {
        run.Seed = (uint)Random.Shared.Next(1, 1_000_000_000);
        OfflineState.Clear(player, slot + SettlementReceipt.Offset);
        OfflineState.Write(player, slot, run);
        return new JsonObject { ["nSeed"] = run.Seed };
    }
    internal ExploreRun? Match(uint slot, uint level, uint? seed = null)
    {
        var run = OfflineState.Read<ExploreRun>(player, slot);
        return run.Seed > 0 && run.Level == level && (!seed.HasValue || run.Seed == seed) ? run : null;
    }
    internal JsonObject Fail(uint slot, uint level)
    {
        if (Match(slot, level) == null) return ExplorationTables.Bad();
        OfflineState.Clear(player, slot);
        return new JsonObject();
    }
    internal bool Passed(uint level) => Get(22, level) != 0 || (Get(21, level) & 256) != 0;
    // Condition.lua uses 1 for account level and 2 for a previously cleared stage.
    // FarmWar has its own condition numbering and evaluates it in FarmWarActions.
    internal bool Unlocked(JsonObject config)
    {
        var condition = config["Condition"];
        var prior = condition.U("2");
        return player.Data.Level >= condition.U("1") && (prior == 0 || Passed(prior));
    }
    internal void Pass(uint level, uint stars = 0, uint count = 1)
    {
        Set(21, level, Get(21, level) | 256 | (stars & 255));
        RecordClear(level, count);
    }
    internal void RecordClear(uint level, uint count = 1)
    {
        Cleared = true;
        Add(22, level, count);
        ExplorationMissions.Record(this, 2, count, level);
    }
    internal uint Stars(JsonObject chapter) =>
        (uint)chapter["Level"].Numbers().Sum(id => BitOperations.PopCount(Get(21, id) & 255));

    internal async Task<JsonArray> Grant(IEnumerable<IReadOnlyList<uint>> items)
    {
        var rows = items.ToArray();
        static bool CaptureXp(IReadOnlyList<uint> row) => row is [4, 1, 6, 8, ..];
        foreach (var row in rows.Where(CaptureXp)) CaptureProgress.AddExperience(this, row.Count > 4 ? row[4] : 1);
        await RewardGrant.GrantManyAsync(player, Sync, rows.Where(row => !CaptureXp(row)));
        return RewardGrant.ToAwardArray(rows);
    }

    internal JsonObject Open(JsonObject? config, uint group, uint sid, string key = "Id",
        string start = "StartTime", string end = "EndTime")
    {
        if (config == null || config.U(key) == 0) return new JsonObject { ["bOpen"] = false };
        Set(group, sid, config.U(key));
        return new JsonObject
        {
            ["bOpen"] = true, ["nId"] = config.U(key),
            ["nStartTime"] = OfflineActivityState.Timestamp(ExplorationTables.TimeText(config[start])),
            ["nEndTime"] = Math.Max(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 86400L,
                OfflineActivityState.Timestamp(ExplorationTables.TimeText(config[end])))
        };
    }

    internal async Task<JsonArray> ClaimQuests(IEnumerable<uint> allowed, IEnumerable<uint> requested)
    {
        var result = new JsonArray();
        var valid = allowed.ToHashSet();
        foreach (var id in requested.Where(valid.Contains).Distinct())
        {
            var items = await OfflineActivityQuests.ClaimQuest(player, Sync, id);
            if (items == null) continue;
            foreach (var item in RewardGrant.ToAwardArray(items)) result.Add(item?.DeepClone());
        }
        return result;
    }

    internal bool SpendItems(IEnumerable<uint[]> costs)
    {
        var needs = new Dictionary<ulong, uint>();
        foreach (var c in costs)
        {
            if (c.Length < 5 || c[0] == 0 || c[4] == 0) return false;
            var template = GameResourceTemplateId.FromGdpl(c);
            var n = needs.GetValueOrDefault(template);
            if (uint.MaxValue - n < c[4]) return false;
            needs[template] = n + c[4];
        }
        if (needs.Count == 0) return false;
        var inventory = player.InventoryManager.InventoryData.Items.Values;
        if (needs.Any(kv => !inventory.Any(i => i.TemplateId == kv.Key && i.ItemCount >= kv.Value))) return false;
        return needs.All(kv => RewardGrant.TryConsumeItem(player, Sync, kv.Key, kv.Value));
    }
}
