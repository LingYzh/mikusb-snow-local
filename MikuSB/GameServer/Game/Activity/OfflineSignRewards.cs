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
