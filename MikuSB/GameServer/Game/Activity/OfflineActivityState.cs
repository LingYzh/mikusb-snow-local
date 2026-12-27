using System.Text.Json;
using MikuSB.Data;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.House;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Festival;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using MikuSB.Util;
using System.Globalization;

namespace MikuSB.GameServer.Game.Activity;

public static class OfflineActivityState
{
    // Resolve relative paths from the same working directory as ResourceManager.
    internal static string ResourceRoot => Path.GetFullPath(ConfigManager.Config.Path.ResourcePath);
    public const uint GroupId = 50;
    public const uint StartUnix = 1_735_675_200; // 2025-01-01 04:00 UTC+8
    private const uint LastSignDayGroupId = 10009;
    private static readonly DateOnly SignEpoch = new(1970, 1, 1);

    private static readonly uint[] PublishedIds = LoadPublishedIds();
    private static readonly HashSet<uint> PublishedIdSet = [.. PublishedIds];

    public static bool IsPublished(uint id) => PublishedIdSet.Contains(id);

    internal static DateTime? ParseTime(string raw) =>
        DateTime.TryParseExact(raw.Trim().Trim('[', ']'), "yyyyMMddHHmm", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var time) ? time : null;

    internal static long Timestamp(string raw) =>
        ParseTime(raw) is { } time ? new DateTimeOffset(time).ToUnixTimeSeconds() : 0;

    public static void ApplyOnLogin(PlayerInstance player)
    {
        var existing = player.Data.Attrs
            .Where(x => x.Gid == GroupId && x.Sid % 10 == 0)
            .ToDictionary(x => x.Sid);

        foreach (var id in PublishedIds)
        {
            var sid = id * 10;
            if (existing.TryGetValue(sid, out var attr))
                attr.Val = StartUnix;
            else
                player.Data.Attrs.Add(new PlayerAttr { Gid = GroupId, Sid = sid, Val = StartUnix });
        }

        foreach (var activity in GameData.ActivityData.Values.Where(x => x.Class == "extra_mission" && IsPublished(x.Id)))
        {
            for (uint index = 1; index <= 7; index++)
                RewardGrant.GetOrCreateAttr(player, GroupId, activity.Id * 10 + index + 2).Val =
                    OfflineActivityQuests.GetExtraQuestId(activity, index);
        }
        OfflineMultDrop.Refresh(player);
        player.SessionDay = SignDayNow();
        var signChanged = RefreshSigns(player, null, player.SessionDay);
        var eventChanged = OfflineCalendarEvents.Refresh(player, null, player.SessionDay);
        var dailyChanged = OfflineDailyMissions.RefreshDay(player, null, player.SessionDay);
        var passChanged = OfflineBattlePass.Refresh(player, null, player.SessionDay);
        var house = new OfflineHouse(player, null);
        house.RepairRooms();
        house.RestoreWarmth();
        house.RestoreMiniGameProgress();
        house.RecordProgress();
        house.RefreshPuzzle(player.SessionDay);
        house.RefreshEvent(player.SessionDay);
        var chapterChanged = OfflineActivityQuests.RecordChapterProgress(player);
        var levelChanged = OfflineActivityQuests.RecordPlayerLevel(player);
        var roleChanged = OfflineRoleStory.Refresh(player);
        var supplyChanged = OfflineDailySupply.Refresh(player, dayOverride: player.SessionDay);
        var explorationChanged = ExplorationLogin.Initialize(player);
        var festivalChanged = FestivalLogin.Initialize(player);
        var achievements = new OfflineAchievements(player, null);
        var restored = achievements.RecordCollection();
        restored |= achievements.RecordContacts();
        restored |= achievements.RestoreWeeklyPoints(player.SessionDay);
        restored |= OfflineTrainingQuests.RestoreHistory(player, achievements);
        var onlineChanged = OnlineLogin.Initialize(player);
        var loginChanged = OfflineActivityQuests.RecordLogin(player, null, player.SessionDay);
        if (OfflineSevenDay.Refresh(player) || loginChanged || signChanged || restored || eventChanged || dailyChanged || passChanged || house.Changed || chapterChanged ||
            levelChanged || roleChanged || supplyChanged || explorationChanged || festivalChanged || onlineChanged)
            RewardGrant.Save(player);
    }

    private static bool RefreshSigns(PlayerInstance player, NtfSyncPlayer? sync, uint today)
    {
        var changed = false;
        foreach (var activity in GameData.ActivityData.Values)
        {
            var id = activity.Id;
            if (activity.Class != "signin_monthly" || !IsPublished(id) ||
                !OfflineSignRewards.Activities.TryGetValue(id, out var isShort)) continue;
            var state = RefreshSign(player, id, isShort, today);
            if (!state.Changed) continue;
            changed = true;
            if (sync == null) continue;
            RewardGrant.SyncAttr(player, sync, state.Day);
            RewardGrant.SyncAttr(player, sync, state.Status);
        }
        return changed;
    }

    internal static (PlayerAttr Day, PlayerAttr Status, PlayerAttr LastClaim, bool Changed) RefreshSign(
        PlayerInstance player, uint id, bool isShort, uint today)
    {
        var day = RewardGrant.GetOrCreateAttr(player, GroupId, id * 10 + 3);
        var status = RewardGrant.GetOrCreateAttr(player, GroupId, id * 10 + 4);
        var lastClaim = RewardGrant.GetOrCreateAttr(player, LastSignDayGroupId, id);
        var before = (day.Val, status.Val, lastClaim.Val);
        if (status.Val >= 2 && lastClaim.Val == 0)
            lastClaim.Val = today; // Older saves recorded the claim but not its date.

        var dayLimit = uint.MaxValue;
        if (!isShort)
        {
            var date = SignDate(today);
            dayLimit = (uint)DateTime.DaysInMonth(date.Year, date.Month);
            var firstDayOfMonth = today - (uint)date.Day + 1;
            if (lastClaim.Val != 0 && lastClaim.Val < firstDayOfMonth)
            {
                day.Val = 0;
                status.Val = 0;
            }
        }

        if (day.Val == 0 && OfflineSignRewards.Get(id, 1, isShort).Count > 0)
        {
            day.Val = 1;
            status.Val = 1;
        }
        else if (status.Val >= 2 && lastClaim.Val < today && day.Val < dayLimit &&
                 OfflineSignRewards.Get(id, day.Val + 1, isShort).Count > 0)
        {
            day.Val++;
            status.Val = 1;
        }
        return (day, status, lastClaim, before != (day.Val, status.Val, lastClaim.Val));
    }

    public static uint SignDayNow() => SignDay(DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    internal static uint SignDay(long unixSeconds) => (uint)((unixSeconds + 4 * 3600) / 86400);

    internal static NtfSyncPlayer? RefreshSessionDay(PlayerInstance player, uint today)
    {
        if (player.SessionDay == today || player.SessionDay == 0)
            return null;
        var sync = new NtfSyncPlayer();
        RefreshSigns(player, sync, today);
        OfflineCalendarEvents.Refresh(player, sync, today);
        OfflineDailyMissions.RefreshDay(player, sync, today);
        OfflineBattlePass.Refresh(player, sync, today);
        OfflineDailySupply.Refresh(player, sync, today);
        var house = new OfflineHouse(player, sync);
        house.RefreshPuzzle(today);
        house.RefreshEvent(today);
        ExplorationLogin.RefreshDay(player, sync);
        FestivalLogin.RefreshDay(player, sync, today);
        OnlineLogin.RefreshDay(player, sync, today);
        OfflineActivityQuests.RecordLogin(player, sync, today);
        player.SessionDay = today;
        return sync;
    }

    private static DateOnly SignDate(uint day) => SignEpoch.AddDays((int)day);

    public static bool ApplyRefresh(PlayerInstance player, uint id, NtfSyncPlayer sync)
    {
        if (!PublishedIdSet.Contains(id))
            return false;

        var sid = id * 10;
        var attr = player.Data.Attrs.FirstOrDefault(x => x.Gid == GroupId && x.Sid == sid);
        if (attr == null)
        {
            attr = new PlayerAttr { Gid = GroupId, Sid = sid };
            player.Data.Attrs.Add(attr);
        }

        attr.Val = StartUnix;
        sync.Custom[player.ToPackedAttrKey(GroupId, sid)] = StartUnix;
        sync.Custom[player.ToShiftedAttrKey(GroupId, sid)] = StartUnix;
        var changed = false;
        if (OfflineSignRewards.Activities.TryGetValue(id, out var isShort))
        {
            var (day, status, _, signChanged) = RefreshSign(player, id, isShort, SignDayNow());
            changed |= signChanged;
            RewardGrant.SyncAttr(player, sync, day);
            RewardGrant.SyncAttr(player, sync, status);
        }
        changed |= OfflineRoleStory.Refresh(player, sync);
        if (id == OfflineSevenDay.ActivityId)
            changed |= OfflineSevenDay.Refresh(player, sync);
        if (GameData.ActivityData.TryGetValue(id, out var activity))
        {
            if (activity.Class == "mult_drop")
                OfflineMultDrop.Refresh(player, sync);
            if (activity.Class is "daily_mission" or "extra_mission")
            {
                changed |= OfflineDailyMissions.Refresh(player, sync);
                changed |= OfflineDailySupply.Refresh(player, sync);
                OfflineDailyMissions.SyncPage(player, sync, activity.Class == "extra_mission");
            }
        }
        if (id == OfflinePlayerGrowth.ActivityId)
            changed |= OfflineActivityQuests.RecordPlayerLevel(player, sync);
        if (changed)
            RewardGrant.Save(player);
        return true;
    }

    private static uint[] LoadPublishedIds()
    {
        using var stream = typeof(OfflineActivityState).Assembly.GetManifestResourceStream("OfflineActivityIds")
            ?? throw new InvalidOperationException("Offline activity manifest is missing");
        return JsonSerializer.Deserialize<uint[]>(stream)
            ?? throw new InvalidOperationException("Offline activity manifest is invalid");
    }

}
