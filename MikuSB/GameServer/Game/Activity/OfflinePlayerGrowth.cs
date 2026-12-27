using System.Text.Json;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Activity;

internal static class OfflinePlayerGrowth
{
    public const uint ActivityId = 24;
    private const uint BonusLevelLimit = 60;
    private static readonly IReadOnlyDictionary<uint, int> ExpToNextLevel = LoadLevels();

    public static void GrantStageExperience(PlayerInstance player, NtfSyncPlayer sync, int baseExp, uint attempts) =>
        GrantExperience(player, sync, baseExp, attempts, OfflineActivityState.IsPublished(ActivityId));

    public static void GrantExperience(PlayerInstance player, NtfSyncPlayer sync, long baseExp,
        uint attempts = 1, bool stageBonus = false)
    {
        var level = player.Data.Level;
        if (baseExp <= 0 || !ExpToNextLevel.ContainsKey(level))
            return;
        long exp = Math.Max(0, player.Data.Exp);
        for (uint attempt = 0; attempt < attempts; attempt++)
        {
            exp += stageBonus && level < BonusLevelLimit ? baseExp * 3 / 2 : baseExp;
            while (ExpToNextLevel.TryGetValue(level, out var needed) && exp >= needed)
            {
                exp -= needed;
                level++;
            }
        }
        if (!ExpToNextLevel.ContainsKey(level))
            exp = 0;
        player.Data.Level = level;
        player.Data.Exp = (int)exp;
        sync.Core[(uint)PlayerCoreAttribute.Level] = level;
        sync.Core[(uint)PlayerCoreAttribute.Exp] = (uint)exp;
        OfflineActivityQuests.RecordPlayerLevel(player, sync);
    }

    private static Dictionary<uint, int> LoadLevels()
    {
        var path = Path.Combine(OfflineActivityState.ResourceRoot, "player", "levels.json");
        using var table = JsonDocument.Parse(File.ReadAllBytes(path));
        return table.RootElement.EnumerateArray().Where(row => row.TryGetProperty("MaxExp", out var exp) &&
                exp.ValueKind == JsonValueKind.Number && exp.GetInt32() > 0)
            .ToDictionary(row => row.GetProperty("Level").GetUInt32(), row => row.GetProperty("MaxExp").GetInt32());
    }
}
