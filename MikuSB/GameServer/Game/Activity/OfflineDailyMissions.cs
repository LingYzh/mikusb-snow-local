using MikuSB.Data;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using Newtonsoft.Json.Linq;

namespace MikuSB.GameServer.Game.Activity;

internal static class OfflineDailyMissions
{
    public const uint ActivityId = 96;
    private const uint CalendarGroup = 10009;
    private const uint ExtraHistoryGroup = 10011;
    private const uint FirstSlot = ActivityId * 10 + 3;
    private const uint AwardSlot = FirstSlot + 5;
    private const uint QuestGroup = OfflineActivityQuests.QuestGroup;
    private const uint ActivityGroup = OfflineActivityState.GroupId;

    private static readonly HashSet<uint> Tasks = GameData.ActivityData.TryGetValue(ActivityId, out var daily)
        && daily.Class == "daily_mission" && OfflineActivityState.IsPublished(ActivityId)
        ? OfflineActivityQuests.GetQuestIds(daily).ToHashSet() : [];
    private static readonly HashSet<uint> WishTasks = GameData.StarWishPeriods.Values
        .SelectMany(period => period.RepeatQuest).ToHashSet();
    private static readonly HashSet<uint> Shared = GameData.ActivityData.Values
        .Where(row => row.Class == "extra_mission" && OfflineActivityState.IsPublished(row.Id))
        .SelectMany(OfflineActivityQuests.GetQuestIds).Where(Tasks.Contains).ToHashSet();
    private static readonly uint[][] Awards = GameData.ActivityData.GetValueOrDefault(ActivityId)?.CustomData is JArray rows
        ? rows.OfType<JArray>().Where(row => row.Count == 5).Select(row => row.Values<uint>().ToArray()).ToArray() : [];

    public static bool Contains(uint id) => Tasks.Contains(id);

    public static bool Refresh(PlayerInstance player, NtfSyncPlayer? sync = null) =>
        RefreshDay(player, sync, OfflineActivityState.SignDayNow());

    internal static bool RefreshDay(PlayerInstance player, NtfSyncPlayer? sync, uint day)
    {
        var last = RewardGrant.GetOrCreateAttr(player, CalendarGroup, ActivityId);
        if (last.Val == day)
            return false;

        if (last.Val != 0 && (last.Val + 3) / 7 != (day + 3) / 7)
            OfflineAchievements.Reset(player, sync, tower: false);

        // The two pages share quest IDs. Preserve the best extra-mission progress, including old saves.
        foreach (var attr in player.Data.Attrs.Where(a => a.Gid == QuestGroup && a.Val != 0 && Shared.Contains(a.Sid)).ToArray())
        {
            var history = RewardGrant.GetOrCreateAttr(player, ExtraHistoryGroup, attr.Sid);
            history.Val = Math.Max(history.Val, attr.Val & ~1u);
        }
        foreach (var attr in player.Data.Attrs)
        {
            if (attr.Val == 0)
                continue;
            if (attr.Gid == QuestGroup && (Tasks.Contains(attr.Sid) || WishTasks.Contains(attr.Sid)) ||
                attr.Gid == 180 && attr.Sid == 4 ||
                attr.Gid == 70 && attr.Sid is 1 or 2 ||
                attr.Gid == ActivityGroup && attr.Sid is >= FirstSlot and <= AwardSlot ||
                attr.Gid == 71 && attr.Sid == 1 || OfflineDailyAchievements.IsDailyAttribute(attr))
                Set(player, sync, attr, 0);
        }
        last.Val = day;
        foreach (var task in Tasks.Where(OfflineActivityQuests.IsLoginQuest))
        {
            Set(player, sync, RewardGrant.GetOrCreateAttr(player, QuestGroup, task), 2);
            RecordCompletion(player, sync, task);
        }
        return true;
    }

    // The offline quest template exposes the full pool. The client's red dot checks five IDs and slot six.
    public static void RecordCompletion(PlayerInstance player, NtfSyncPlayer? sync, uint id)
    {
        for (var sid = FirstSlot; sid < AwardSlot; sid++)
        {
            var slot = RewardGrant.GetOrCreateAttr(player, ActivityGroup, sid);
            if (slot.Val == id)
                return;
            if (slot.Val != 0)
                continue;
            Set(player, sync, slot, id);
            return;
        }
    }

    public static async Task<IReadOnlyList<uint[]>> Claim(PlayerInstance player, NtfSyncPlayer sync,
        IEnumerable<uint> requested)
    {
        var awards = Prepare(player, sync, requested);
        if (awards.Count > 0) await RewardGrant.GrantManyAsync(player, sync, awards);
        return awards;
    }

    internal static IReadOnlyList<uint[]> Prepare(PlayerInstance player, NtfSyncPlayer sync, IEnumerable<uint> requested)
    {
        Refresh(player, sync);
        var submitted = false;
        foreach (var id in requested.Distinct())
        {
            if (!Tasks.Contains(id) || !OfflineActivityQuests.IsFinished(player, id))
                continue;
            var task = RewardGrant.GetOrCreateAttr(player, QuestGroup, id);
            if ((task.Val & 1) != 0)
                continue;
            Set(player, sync, task, task.Val | 1);
            submitted = true;
        }
        if (!submitted || Awards.Length == 0)
            return [];

        var claimed = RewardGrant.GetOrCreateAttr(player, ActivityGroup, AwardSlot);
        if (claimed.Val != 0 || !HasFiveCompletions(player, sync))
            return [];
        Set(player, sync, claimed, 1);
        return Awards;
    }

    private static bool HasFiveCompletions(PlayerInstance player, NtfSyncPlayer sync)
    {
        // Slot five alone can survive in an incomplete save. Only today's real
        // progress counts, and each completed quest can fill just one slot.
        var finished = player.Data.Attrs.Where(a => a.Gid == QuestGroup && Tasks.Contains(a.Sid)
            && OfflineActivityQuests.MeetsTarget(a.Sid, a.Val)).Select(a => a.Sid).ToHashSet();
        if (finished.Count < AwardSlot - FirstSlot) return false;
        for (var sid = FirstSlot; sid < AwardSlot; sid++)
        {
            var slot = RewardGrant.GetOrCreateAttr(player, ActivityGroup, sid);
            if (finished.Remove(slot.Val)) continue;
            var replacement = finished.First();
            finished.Remove(replacement);
            Set(player, sync, slot, replacement);
        }
        return true;
    }

    private static uint ExtraProgress(PlayerInstance player, uint id)
    {
        var current = OfflineActivityQuests.ReadProgress(player, id) & ~1u;
        var saved = player.Data.Attrs.FirstOrDefault(a => a.Gid == ExtraHistoryGroup && a.Sid == id)?.Val ?? 0;
        return Math.Max(current, saved);
    }

    public static bool IsExtraFinished(PlayerInstance player, uint id) =>
        OfflineActivityQuests.MeetsTarget(id, ExtraProgress(player, id));

    public static void SyncPage(PlayerInstance player, NtfSyncPlayer sync, bool extra)
    {
        foreach (var id in Shared)
        {
            var value = extra ? ExtraProgress(player, id) : OfflineActivityQuests.ReadProgress(player, id);
            RewardGrant.SyncAttr(player, sync, new PlayerAttr { Gid = QuestGroup, Sid = id, Val = value });
        }
    }

    internal static void Set(PlayerInstance player, NtfSyncPlayer? sync, PlayerAttr attr, uint value)
    {
        attr.Val = value;
        if (sync != null)
            RewardGrant.SyncAttr(player, sync, attr);
    }
}
