using MikuSB.Data;
using MikuSB.Data.Excel;

namespace MikuSB.GameServer.Game.Reward;

internal static class ItemBoxRewards
{
    // A null result means the request or configuration is invalid. A probability box can roll no items.
    public static List<uint[]>? Resolve(uint index, uint count, uint[]? selection = null, int? group = null,
        Random? random = null)
    {
        if (count == 0 || !GameData.ItemBoxes.TryGetValue(index, out var entries) || entries.Count == 0)
            return null;

        random ??= Random.Shared;
        var awards = new List<uint[]>();
        switch (entries[0].ObtainType)
        {
            case "Fix":
                foreach (var entry in entries)
                    if (!Add(entry, count)) return null;
                break;
            case "Select":
                if (selection == null) return null;
                var chosen = entries.FirstOrDefault(e => (!group.HasValue || (e.Group ?? 1) == group) &&
                    e.GDPLN.SequenceEqual(selection));
                if (chosen == null || !Add(chosen, count)) return null;
                break;
            case "Random":
                // Roll once per box per group, aggregating identical drops before granting.
                foreach (var options in entries.GroupBy(e => e.Group ?? 1))
                {
                    var choices = options.ToArray();
                    var total = choices.Sum(e => Math.Max(0, e.Weight ?? 1));
                    if (total == 0) return null;
                    var won = new uint[choices.Length];
                    for (var i = 0u; i < count; i++)
                    {
                        var roll = random.Next(total);
                        for (var j = 0; j < choices.Length; j++)
                        {
                            roll -= Math.Max(0, choices[j].Weight ?? 1);
                            if (roll >= 0) continue;
                            won[j]++;
                            break;
                        }
                    }
                    for (var i = 0; i < won.Length; i++)
                        if (won[i] > 0 && !Add(choices[i], won[i])) return null;
                }
                break;
            case "Prob":
                foreach (var entry in entries)
                {
                    uint won = 0;
                    for (var i = 0u; i < count; i++)
                        if (random.Next(10_000) < entry.Weight) won++;
                    if (won != 0 && !Add(entry, won)) return null;
                }
                break;
            default:
                return null;
        }
        return awards;

        bool Add(ItemBoxExcel entry, uint multiplier)
        {
            var row = entry.GDPLN;
            var total = (ulong)(row.Length == 5 ? row[4] : 1) * multiplier;
            if (total is 0 or > uint.MaxValue)
                return false;
            awards.Add([row[0], row[1], row[2], row[3], (uint)total]);
            return true;
        }
    }
}
