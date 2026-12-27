using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Rogue;

// These tables contain mixed numeric, empty-string, array and dictionary columns.
// Cache read-only rows and indexes, never attach a shared node to a response.
internal static class RogueData
{
    private static readonly ConcurrentDictionary<string, Lazy<JsonObject[]>> Tables = new();
    private static readonly ConcurrentDictionary<(string Path, string Field), Dictionary<uint, JsonObject>> Indexes = new();

    internal static JsonObject[] Rows(string name)
    {
        var path = Path.Combine(OfflineActivityState.ResourceRoot, name + ".json");
        return Tables.GetOrAdd(path, static p => new(() =>
            JsonNode.Parse(File.ReadAllText(p))!.AsArray().OfType<JsonObject>()
                .Where(r => r["ID"]?.ToString().StartsWith("##", StringComparison.Ordinal) != true).ToArray())).Value;
    }

    internal static JsonObject? Find(string name, uint id, string field = "ID") =>
        id == 0 ? null : Indexes.GetOrAdd((Path.Combine(OfflineActivityState.ResourceRoot, name), field),
            _ => Rows(name).GroupBy(x => x.U(field)).ToDictionary(g => g.Key, g => g.First())).GetValueOrDefault(id);

    internal static uint Num(this JsonNode? value, uint fallback = 0) =>
        value is JsonValue && uint.TryParse(value.ToString(), out var n) ? n : fallback;
    internal static uint U(this JsonNode? row, string key, uint fallback = 0) =>
        row is JsonObject o ? o[key].Num(fallback) : fallback;
    internal static JsonNode? At(this JsonNode? list, int i) =>
        list is JsonArray a && i >= 0 && i < a.Count ? a[i] : null;
    internal static uint[] Ids(this JsonNode? list) =>
        list is JsonArray a ? a.Select(v => v.Num()).ToArray() : [];
    internal static JsonArray List(this JsonNode? node) => node as JsonArray ?? [];
    internal static bool Yes(this JsonNode? node) => node is JsonValue v &&
        (v.TryGetValue<bool>(out var b) ? b : node.Num() == 1);
    internal static JsonObject Error(string key = "error.BadParam") =>
        new() { ["sErr"] = key, ["sError"] = key, ["sErrTip"] = key };
    internal static uint Seed() => (uint)Random.Shared.Next(1, 1_000_000_000);
    internal static JsonArray AwardRows(IEnumerable<uint[]> rows) =>
        JsonSerializer.SerializeToNode(rows)!.AsArray();

    internal static T? Pick<T>(IEnumerable<T> source, Func<T, uint> weight) where T : class
    {
        var rows = source.ToArray();
        var sum = rows.Sum(row => (long)weight(row));
        if (sum <= 0) return null;
        var roll = Random.Shared.NextInt64(sum);
        foreach (var row in rows)
            if ((roll -= weight(row)) < 0) return row;
        return null;
    }

    internal static uint[] TaskIds(JsonObject row) => new[] { "Daily", "Weekly", "Normal", "ManualTask", "TaskList" }
        .SelectMany(k => row[k].Ids()).Where(id => id > 0).Distinct().ToArray();
}

internal class RoguePlayer(PlayerInstance player, uint group, uint stringGroup)
{
    protected readonly PlayerInstance Player = player;
    internal NtfSyncPlayer Sync { get; } = new();
    private Dictionary<uint, PlayerAttr>? index;

    // Avoid rescanning the player's entire attribute list for large inventories.
    protected void IndexGroup()
    {
        index = [];
        foreach (var row in Player.Data.Attrs)
            if (row.Gid == group) index.TryAdd(row.Sid, row);
    }
    private PlayerAttr? Attr(uint sid) => index != null ? index.GetValueOrDefault(sid) :
        Player.Data.Attrs.FirstOrDefault(a => a.Gid == group && a.Sid == sid);
    protected uint Get(uint sid) => Attr(sid)?.Val ?? 0;
    protected void Put(uint sid, uint value)
    {
        var attr = Attr(sid);
        if ((attr?.Val ?? 0) == value) return;
        if (attr == null)
        {
            attr = new PlayerAttr { Gid = group, Sid = sid };
            Player.Data.Attrs.Add(attr);
            index?.Add(sid, attr);
        }
        attr.Val = value;
        RewardGrant.SyncAttr(Player, Sync, attr);
    }

    protected void Add(uint sid, uint n = 1) => Put(sid, (uint)Math.Min(uint.MaxValue, (ulong)Get(sid) + n));
    protected void Flag(uint sid, uint bit) => Put(sid, Get(sid) | (1u << (int)bit));
    protected bool Has(uint sid, uint bit) => (Get(sid) & (1u << (int)bit)) != 0;
    protected string? Str(uint sid) => Player.Data.StrAttrs.FirstOrDefault(x => x.Gid == stringGroup && x.Sid == sid)?.Val;
    protected JsonNode? Read(uint sid)
    {
        var raw = Str(sid);
        if (string.IsNullOrWhiteSpace(raw)) return null;
        try { return JsonNode.Parse(raw); }
        catch (JsonException) { return null; }
    }
    protected void Save(uint sid, JsonNode data) => SaveString(sid, data.ToJsonString());
    protected void SaveString(uint sid, string data)
    {
        Player.SetStrAttr(stringGroup, sid, data);
        Sync.CustomStr[Player.ToShiftedAttrKey(stringGroup, sid)] = data;
    }
    protected uint Cash(uint id) => Player.Data.Attrs.FirstOrDefault(x => x.Gid == 1 && x.Sid == id * 2 + 1)?.Val ?? 0;
    protected bool Spend(uint id, uint amount) => id > 0 && RewardGrant.TryConsumeCash(Player, Sync, id, amount);
    protected void Credit(uint id, uint amount) => RewardGrant.GrantCash(Player, Sync, id, amount);
    protected void SetCash(uint id, uint amount)
    {
        var before = Cash(id);
        if (before < amount) Credit(id, amount - before);
        else if (before > amount) Spend(id, before - amount);
    }

    protected virtual Task Grant(IReadOnlyList<uint[]> rows) => RewardGrant.GrantManyAsync(Player, Sync, rows);

    protected async Task<JsonObject> Claim(JsonNode? requested, JsonObject activity, string field = "tbAwardList")
    {
        var ids = requested.Ids().Distinct().ToArray();
        if (ids.Length == 0 || ids.Except(RogueData.TaskIds(activity)).Any()) return RogueData.Error();
        List<uint[]> rewards = [];
        foreach (var id in ids)
        {
            if (OfflineActivityQuests.Claimable(Player, id) is not { Count: > 0 } grant) continue;
            await Grant(grant);
            OfflineActivityQuests.MarkClaimed(Player, Sync, id);
            rewards.AddRange(grant);
        }
        return new JsonObject { [field] = RewardGrant.ToAwardArray(rewards) };
    }

    private static readonly ConcurrentDictionary<JsonObject, (uint Id, uint Type, uint[] Parameters)[]> Tasks = new();

    protected void Progress(JsonObject activity, Func<uint, uint[], uint> value, bool add = true)
    {
        var tasks = Tasks.GetOrAdd(activity, static row => RogueData.TaskIds(row)
            .Select(id => (id, OfflineActivityQuests.QuestType(id), OfflineActivityQuests.Parameters(id))).ToArray());
        foreach (var (id, type, parameters) in tasks)
        {
            var n = value(type, parameters);
            if (n != 0) OfflineActivityQuests.RecordGameResult(Player, Sync, id, n, add);
        }
    }
}
