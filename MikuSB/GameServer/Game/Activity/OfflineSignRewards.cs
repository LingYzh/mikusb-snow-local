using MikuSB.Data;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Player;
using System.Text.Json;

namespace MikuSB.GameServer.Game.Activity;

public static class OfflineSignRewards
{
    private static readonly Dictionary<(uint ActivityId, uint DayId), uint[][]> Day = Load("signday.json");
    private static readonly Dictionary<(uint ActivityId, uint DayId), uint[][]> Short = Load("signshort.json");
    public static readonly IReadOnlyDictionary<uint, bool> Activities = Day.Keys.Select(key => key.ActivityId)
        .Distinct().ToDictionary(id => id, _ => false)
        .Concat(Short.Keys.Select(key => key.ActivityId).Distinct().Select(id => new KeyValuePair<uint, bool>(id, true)))
        .GroupBy(entry => entry.Key).ToDictionary(group => group.Key, group => group.Last().Value);

    public static IReadOnlyList<IReadOnlyList<uint>> Get(uint id, uint day, bool isShort)
    {
        var catalog = isShort ? Short : Day;
        return catalog.TryGetValue((id, day), out var rewards) ? rewards : [];
    }

    // Full-unlock profiles start with several materials already at their cap.
    // Fit only free calendar rewards, never a paid order or the cached catalog.
    internal static bool FitSupplies(PlayerInstance player, List<IReadOnlyList<uint>> rewards)
    {
        var remaining = new Dictionary<ulong, uint>();
        var capped = false;
        for (var i = 0; i < rewards.Count; i++)
        {
            var row = rewards[i];
            if (row is not [5, _, _, _, > 0]) continue;
            var id = GameResourceTemplateId.FromGdpl(row);
            if (!GameData.SuppliesData.TryGetValue(id, out var template)) continue;
            if (!remaining.TryGetValue(id, out var space))
            {
                var limit = InventoryManager.GetSuppliesMaxCount(template);
                var owned = player.InventoryManager.GetNormalItemByTemplateId(id)?.ItemCount ?? 0;
                space = limit - Math.Min(owned, limit);
            }
            remaining[id] = space - Math.Min(row[4], space);
            if (row[4] <= space) continue;
            capped = true;
            if (space == 0) rewards.RemoveAt(i--);
            else rewards[i] = [row[0], row[1], row[2], row[3], space];
        }
        return capped;
    }

    private static Dictionary<(uint, uint), uint[][]> Load(string name)
    {
        var path = Path.Combine(OfflineActivityState.ResourceRoot, "activity", "sign", name);
        using var stream = File.OpenRead(path);
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.EnumerateArray().ToDictionary(
            row => (row.GetProperty("ActivityId").GetUInt32(), row.GetProperty("DayId").GetUInt32()),
            row => row.GetProperty("SignReward").EnumerateArray()
                .Select(reward => reward.EnumerateArray().Select(value => value.GetUInt32()).ToArray())
                .ToArray());
    }
}
