using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Exploration.ExplorationTables;

namespace MikuSB.GameServer.Game.Exploration;

internal static class ExplorationStages
{
    private static IEnumerable<IReadOnlyList<uint>> Drops(JsonNode? ids)
    {
        foreach (var id in ids.Numbers())
            if (GameData.DropData.TryGetValue(id, out var drop))
                foreach (var groupId in drop.GroupIds())
                    if (GameData.DropGroupData.TryGetValue(groupId, out var group))
                        foreach (var item in group.Roll(Random.Shared))
                            if (item.Count >= 4) yield return item;
    }

    internal static async Task<JsonArray> Clear(Expedition e, JsonObject level, uint mask, uint count = 1)
    {
        var id = level.U("ID");
        var awards = new JsonArray();
        var first = !e.Passed(id);
        e.Pass(id, mask & StarMask(level["StarCondition"]), count);
        for (var i = 0; i < count; i++)
        {
            var items = Drops(level["BaseDropID"]).Concat(Drops(level["RandomDropID"]));
            if (first && i == 0) items = items.Concat(Drops(level["FirstDropID"]));
            awards.Add(await e.Grant(items));
        }
        if (level.U("PlayerExp") is > 0 and var exp)
            OfflinePlayerGrowth.GrantStageExperience(e.Player, e.Sync, (int)exp, count);
        return awards;
    }

    internal static async Task<JsonArray> ClaimStars(Expedition e, JsonObject chapter, uint group, uint sid,
        uint wanted, bool grouped, uint? score = null)
    {
        var result = new JsonArray();
        var milestones = Milestones(chapter["StarAward"]).ToArray();
        if (milestones.Length == 0 || wanted > milestones.Length) return result;
        var value = score ?? e.Stars(chapter);
        for (int i = 0; i < Math.Min(31, milestones.Length); i++)
        {
            var bit = 1u << (i + 1);
            var (threshold, items) = milestones[i];
            if (wanted != 0 && wanted != i + 1 || threshold == 0 || threshold > value || items.Length == 0 ||
                (e.Get(group, sid) & bit) != 0) continue;
            e.Set(group, sid, e.Get(group, sid) | bit);
            var bundle = await e.Grant(items);
            if (grouped) result.Add(bundle);
            else foreach (var row in bundle) result.Add(row?.DeepClone());
        }
        return result;
    }

    internal static uint KillCount(JsonNode? kills) =>
        (uint)Math.Min(uint.MaxValue, kills.Values().Sum(v => (long)v.U()));

    // The client sends metrics, not a score. Keep ratios intact through interpolation
    // and round down once. Converting 1/3 to decimal first loses a point on front 483.
    internal static uint? Score(JsonNode? rules, JsonObject request)
    {
        decimal total = 0, divisor = 1;
        foreach (var rule in rules.Values().OfType<JsonArray>())
        {
            if (Metric(rule.At(0).U(), request) is not { } metric) return null;
            var (x, scale) = metric;
            var points = rule.Skip(1).OfType<JsonArray>().Where(a => a.Count == 2)
                .Select(a => (X: (decimal)a[0].Number() * scale, Y: (decimal)a[1].Number())).OrderBy(p => p.X).ToArray();
            if (points.Length == 0) continue;
            if (x < points[0].X && points[0].X <= 0) continue;
            var prev = points[0].X <= 0 ? points[0] : (X: 0m, Y: 0m);
            decimal width = 1;
            foreach (var next in points)
            {
                if (next.X > x)
                {
                    width = next.X - prev.X;
                    prev.Y = prev.Y * width + (next.Y - prev.Y) * (x - prev.X);
                    break;
                }
                prev = next;
            }
            total = total * width + prev.Y * divisor;
            divisor *= width;
        }
        return divisor > 0 ? (uint)Math.Clamp(Math.Floor(total / divisor), 0, uint.MaxValue) : null;
    }

    private static (decimal Value, decimal Scale)? Metric(uint type, JsonObject request)
    {
        static decimal? Read(JsonNode? value) =>
            value is JsonValue && decimal.TryParse(value.ToString(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var n) && n >= 0 ? n : null;
        switch (type)
        {
            case 1:
                if (Read(request["nTime"]) is not { } elapsed || Read(request["nTotalTime"]) is not { } total ||
                    total > uint.MaxValue)
                    return null;
                return elapsed >= total ? (0, 1) : (total - elapsed, total);
            case 2:
                if (request["tbKill"] is not (JsonArray or JsonObject) ||
                    request["tbKill"].Values().Any(v => v is not JsonValue || !uint.TryParse(v.ToString(), out _)))
                    return null;
                return (KillCount(request["tbKill"]), 1);
            case 3:
                if (request["tbHP"] is not (JsonArray or JsonObject)) return null;
                decimal sum = 0;
                int count = 0;
                foreach (var entry in request["tbHP"].Values())
                {
                    if (Read(entry) is not { } hp) return null;
                    sum += Math.Min(1, hp);
                    count++;
                }
                return (sum, Math.Max(1, count));
            case 4: return Read(request["nTotalDamage"]) is { } damage ? (damage, 1) : null;
            case 5: return uint.TryParse(request["nPassNum"]?.ToString(), out var passed) ? (-(decimal)passed, 1) : null;
            default: return null;
        }
    }
}
