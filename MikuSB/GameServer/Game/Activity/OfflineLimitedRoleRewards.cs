using System.Text.Json;
using MikuSB.Data;

namespace MikuSB.GameServer.Game.Activity;

public sealed record OfflineLimitedRoleReward(uint ActivityId, uint[] Role, uint[] Weapon, uint[][] Supports);

public static class OfflineLimitedRoleRewards
{
    private static readonly OfflineLimitedRoleReward[] Configs = Load();

    public static OfflineLimitedRoleReward? Find(IReadOnlyList<uint> role)
    {
        var template = GameResourceTemplateId.FromGdpl(role);
        return Configs.FirstOrDefault(config =>
            OfflineActivityState.IsPublished(config.ActivityId) &&
            GameResourceTemplateId.FromGdpl(config.Role) == template);
    }

    private static OfflineLimitedRoleReward[] Load()
    {
        var path = Path.Combine(OfflineActivityState.ResourceRoot, "item", "card", "limited_time.json");
        using var stream = File.OpenRead(path);
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.EnumerateArray().Select(row => new OfflineLimitedRoleReward(
            row.GetProperty("ActivityID").GetUInt32(),
            [row.GetProperty("Genre").GetUInt32(), row.GetProperty("Detail").GetUInt32(),
             row.GetProperty("Particular").GetUInt32(), row.GetProperty("Level").GetUInt32()],
            row.GetProperty("weapon")[0].EnumerateArray().Select(value => value.GetUInt32()).ToArray(),
            row.GetProperty("support_card").EnumerateArray()
                .Select(item => item.EnumerateArray().Select(value => value.GetUInt32()).ToArray())
                .ToArray())).ToArray();
    }
}
