using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Activity;
using System.Globalization;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Gacha;

// Only the opt-in menu needs the dated catalogue. Login and legacy responses remain unchanged.
internal static class OfflineGachaCatalog
{
    internal const uint Version = 1;
    internal sealed record Entry(uint Id, uint Day, uint Type, uint Tag, uint DailyLimit, uint RookieLimit,
        uint[] Choices, uint[] Assignment);
    private static readonly Lazy<Dictionary<uint, Entry>> Entries = new(() =>
        LocalTables.Rows("gacha/gacha").Select(Read).OfType<Entry>().ToDictionary(x => x.Id));

    private static Entry? Read(JsonObject row)
    {
        var id = LocalTables.Value(row, "ID");
        if (id == 0 || row["PoolTime"] is not JsonArray { Count: >= 2 } time ||
            !DateTime.TryParseExact(time[0]?.ToString(), "yyyyMMddHHmm", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var start) || row["Type"] is not JsonValue kind ||
            !kind.TryGetValue<uint>(out var type) || type > 6)
            return null;
        uint[] targets = row["PickUp"] is JsonObject target
            ? target.Select(p => uint.TryParse(p.Key, out var key) ? key : 0u).Order().ToArray() : [];
        if (type is 3 or 4 or 6 ? targets.Length < (type == 6 ? 1 : 2) : targets.Length != 0) return null;
        var assigned = row["AssignItem"] is JsonArray {Count: >= 2} reward && ScriptRequest.UInt(reward[0]) == 1
            ? LocalTables.Numbers(reward[1]) : [];
        return new Entry(id, (uint)(start.Year * 10000 + start.Month * 100 + start.Day), type,
            LocalTables.Value(row,"ProtectTag"), LocalTables.Value(row,"DailyTimeLimit"),
            LocalTables.Value(row,"FreshmanTime"), targets, assigned);
    }

    private static bool Probability(uint id) =>
        GameData.GachaProbabilityData.TryGetValue(id, out var prob) && prob.Weights.Any(w => w > 0);

    private static bool Direct(Entry row, GachaExcel cfg) =>
        row.Choices.Length == 0 && cfg.Pool is { Count: > 0 } &&
        cfg.Pool.All(name => GameData.GachaPoolData.TryGetValue(name, out var pool) && pool.Count != 0) &&
        Probability(cfg.Probability) && Probability(cfg.ProbabilityTen);

    internal static Entry? Find(uint id)
    {
        if (!Entries.Value.TryGetValue(id, out var row) || !GameData.GachaData.TryGetValue(id, out var cfg) ||
            cfg.ProtectTag != row.Tag || row.DailyLimit == 0 || row.Type == 0 && row.RookieLimit == 0) return null;
        // Several type-6 weapon choices have no drop table on the parent by design.
        if (row.Choices.Length == 0) return Direct(row, cfg) ? row : null;
        foreach (var child in row.Choices)
            if (!Entries.Value.TryGetValue(child, out var choice) || choice.Tag != row.Tag ||
                !GameData.GachaData.TryGetValue(child, out var selected) || selected.ProtectTag != row.Tag ||
                !Direct(choice, selected)) return null;
        return row;
    }

    internal static void Append(JsonObject response, uint request)
    {
        var pools = new JsonArray();
        foreach (var id in Entries.Value.Keys.Order())
        {
            if (Find(id) is not { } row) continue;
            var choices = new JsonArray();
            foreach (var target in row.Choices) choices.Add(target);
            pools.Add(new JsonArray(row.Id, row.Day, row.Type, row.Tag, choices, row.DailyLimit));
        }
        response["nLocalGacha"] = Version;
        response["nLocalRequest"] = request;
        response["bLocalNoCost"] = true;
        response["bLocalRecords"] = true;
        response["tbLocalPools"] = pools;
    }
}
