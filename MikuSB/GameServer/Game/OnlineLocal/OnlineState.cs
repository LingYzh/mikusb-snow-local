using MikuSB.Data;
using MikuSB.Database;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.Proto;
using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Game.OnlineLocal;

internal static class OnlineTables
{
    // The exports contain multiple seasons. Keep each index tied to its resource root.
    private static readonly ConcurrentDictionary<(string Root, string Table, string Column),
        Dictionary<uint, JsonObject>> Index = new();

    internal static JsonObject? Row(string table, uint key, string column = "Id") =>
        key == 0 ? null : Index.GetOrAdd((OfflineActivityState.ResourceRoot, table, column), static k =>
            Rows(k.Table).Where(r => Value(r, k.Column) != 0).GroupBy(r => Value(r, k.Column))
                .ToDictionary(g => g.Key, g => g.Last())).GetValueOrDefault(key);

    internal static JsonObject? Mode(uint id) => Row("online/online", id);

    internal static uint Sid(uint id, uint offset) => 10000 + (id - 1) * 100 + offset;

    internal static uint Number(this JsonNode? node, string key) => Value(node, key);
    internal static uint At(this JsonNode? node, int index) =>
        node is JsonArray array && index >= 0 && index < array.Count ? ScriptRequest.UInt(array[index]) : 0;

    internal static bool TryUInt(this JsonObject req, string key, out uint number)
    {
        number = 0;
        return req[key] is JsonValue value && value.TryGetValue(out number);
    }

    internal static bool? Flag(this JsonObject req, string key) =>
        req[key] is JsonValue value && value.TryGetValue<bool>(out var flag) ? flag : null;

    internal static uint[] Requested(JsonNode? list) =>
        list is JsonArray { Count: > 0 and <= 256 } ? Numbers(list).Distinct().ToArray() : [];

    internal static uint[][] Rewards(JsonNode? list) =>
        list is JsonArray a ? a.OfType<JsonArray>().Select(Numbers)
            .Where(r => r.Length == 5 && r.All(n => n != 0)).ToArray() : [];

    internal static uint Start(JsonObject row)
    {
        var raw = ScriptRequest.Text(row["StartTime"]);
        return raw is null or "" or "[-1]" ? 1 :
            (uint)Math.Max(1, OfflineActivityState.Timestamp(raw));
    }

    internal const uint LocalEnd = 2_145_888_000; // Historical activities stay playable through 2037.
    internal const string WorldList = "challenge/worldboss/worldbosslist";

    internal static JsonObject? World(uint id, uint phase) => Rows(WorldList)
        .FirstOrDefault(r => r.Number("Id") == id && r.Number("ActID") == phase);

    internal static JsonObject? WorldLevel(uint level)
    {
        var description = Row("challenge/worldboss/worldbossleveldes", level, "ID");
        return Row("challenge/worldboss/worldbosslevel", description.Number("LevelID"), "LevelID");
    }

    internal static IEnumerable<uint> Tasks(JsonObject row, params string[] columns) =>
        columns.SelectMany(column => Numbers(row[column])).Where(id => id > 0).Distinct();
}

// A request can touch many small attributes on a fully unlocked save. Index just the groups
// requested in batches and retain references to their original records for updates.
internal sealed class OnlineState(PlayerInstance player, NtfSyncPlayer? sync)
{
    internal PlayerInstance Player => player;
    internal NtfSyncPlayer Sync => sync!;
    internal bool Changed { get; private set; }
    private readonly Dictionary<uint, Dictionary<uint, PlayerAttr>> groups = [];

    internal void Index(uint gid)
    {
        if (groups.ContainsKey(gid)) return;
        var records = new Dictionary<uint, PlayerAttr>();
        foreach (var attr in player.Data.Attrs)
            if (attr.Gid == gid) records.TryAdd(attr.Sid, attr);
        groups[gid] = records;
    }

    private PlayerAttr? Find(uint gid, uint sid) =>
        groups.TryGetValue(gid, out var map) ? map.GetValueOrDefault(sid) :
            player.Data.Attrs.FirstOrDefault(a => a.Gid == gid && a.Sid == sid);

    internal uint Get(uint gid, uint sid) => Find(gid, sid)?.Val ?? 0;

    internal void Set(uint gid, uint sid, uint value, bool force = false)
    {
        var attr = Find(gid, sid);
        if (attr == null)
        {
            if (value == 0 && !force) return;
            attr = new PlayerAttr { Gid = gid, Sid = sid };
            if (groups.TryGetValue(gid, out var map)) map[sid] = attr;
            player.Data.Attrs.Add(attr);
        }
        var changed = attr.Val != value;
        attr.Val = value;
        Changed |= changed;
        if ((changed || force) && sync != null) RewardGrant.SyncAttr(player, sync, attr);
    }

    internal void Str(uint gid, uint sid, string value)
    {
        player.SetStrAttr(gid, sid, value);
        Sync.CustomStr[player.ToShiftedAttrKey(gid, sid)] = value;
        Changed = true;
    }

    internal void Fill(uint gid, uint sid, uint value)
    {
        if (Get(gid, sid) == 0) Set(gid, sid, value);
    }

    internal void Add(uint group, uint sid, uint increase = 1) =>
        Set(group, sid, (uint)Math.Min(uint.MaxValue, (ulong)Get(group, sid) + increase));

    internal void Resend(uint gid)
    {
        Index(gid);
        foreach (var attr in groups[gid].Values) RewardGrant.SyncAttr(player, Sync, attr);
    }

    internal void SaveChanges()
    {
        if (Changed) DatabaseHelper.MarkDirty(player.Uid);
    }

    internal async Task<JsonArray> Grant(IEnumerable<uint[]> items)
    {
        var rewards = items.ToArray();
        if (rewards.Length == 0) return [];
        await RewardGrant.GrantManyAsync(player, Sync, rewards);
        RewardGrant.Save(player);
        return RewardGrant.ToAwardArray(rewards);
    }

    internal uint[] Team(uint index)
    {
        if (index == 0 || index > int.MaxValue ||
            player.LineupManager?.LineupData.LineupInfo.GetValueOrDefault((int)index) is not { } lineup)
            return [];
        var members = new List<uint>();
        foreach (var guid in new[] { lineup.Member1, lineup.Member2, lineup.Member3 })
        {
            if (guid == 0 || player.CharacterManager.GetCharacterByGUID(guid) is not { } card) continue;
            var d = (uint)(card.TemplateId >> 16 & 0xffff);
            var p = (uint)(card.TemplateId >> 32 & 0xffff);
            if (d is > 0 and < 1000 && p is > 0 and < 100) members.Add(d * 100 + p);
        }
        return members.ToArray();
    }
}
