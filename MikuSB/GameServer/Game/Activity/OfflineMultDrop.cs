using System.Text.Json;
using MikuSB.Data;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using Newtonsoft.Json.Linq;

namespace MikuSB.GameServer.Game.Activity;

internal static class OfflineMultDrop
{
    private const uint DateGroup = 10009;
    private static readonly IReadOnlyDictionary<uint, uint> Limits = GameData.ActivityData.Values
        .Where(row => row.Class == "mult_drop" && OfflineActivityState.IsPublished(row.Id) && row.CustomData is JArray { Count: > 0 })
        .ToDictionary(row => row.Id, row => row.CustomData![0]!.Value<uint>());
    private static readonly HashSet<uint> EligibleLevels = LoadLevels();

    internal static bool IsRegularAction(uint levelId) => EligibleLevels.Contains(levelId);

    public static void Refresh(PlayerInstance player, NtfSyncPlayer? sync = null)
    {
        foreach (var id in Limits.Keys)
        {
            var uses = GetTodayUsage(player, id);
            if (sync != null)
                RewardGrant.SyncAttr(player, sync, uses);
        }
    }

    public static uint Consume(PlayerInstance player, NtfSyncPlayer sync, uint levelId, uint attempts)
    {
        if (!EligibleLevels.Contains(levelId))
            return 0;

        foreach (var (id, limit) in Limits)
        {
            var uses = GetTodayUsage(player, id);
            var available = uses.Val < limit ? Math.Min(attempts, limit - uses.Val) : 0;
            uses.Val += available;
            RewardGrant.SyncAttr(player, sync, uses);
            return available;
        }
        return 0;
    }

    private static PlayerAttr GetTodayUsage(PlayerInstance player, uint id)
    {
        var use = RewardGrant.GetOrCreateAttr(player, OfflineActivityState.GroupId, id * 10 + 3);
        var day = RewardGrant.GetOrCreateAttr(player, DateGroup, id);
        var today = OfflineActivityState.SignDayNow();
        if (day.Val != today)
        {
            day.Val = today;
            use.Val = 0;
        }
        return use;
    }

    private static HashSet<uint> LoadLevels()
    {
        var path = Path.Combine(OfflineActivityState.ResourceRoot, "daily");
        var chapters = Read<DailyConfig>(Path.Combine(path, "daily.json")).Where(row => row.ID is >= 1 and <= 5)
            .SelectMany(row => row.Chapter).ToHashSet();
        return Read<ChapterConfig>(Path.Combine(path, "daily_chapter.json")).Where(row => chapters.Contains(row.ID))
            .SelectMany(row => row.Level).ToHashSet();
    }

    private static T[] Read<T>(string path) => JsonSerializer.Deserialize<T[]>(File.ReadAllBytes(path)) ?? [];
    private sealed record DailyConfig(uint ID, uint[] Chapter);
    private sealed record ChapterConfig(uint ID, uint[] Level);
}
