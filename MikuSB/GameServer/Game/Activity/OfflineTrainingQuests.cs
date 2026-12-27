using System.Globalization;
using System.Text.Json;
using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Activity;

// These are local training goals. Group 23, online reward masks and online pass XP
// remain the exclusive record of actual cooperative play.
internal static class OfflineTrainingQuests
{
    internal const uint Slot = 640;
    internal const uint Season = 24;
    internal const uint TrainingCap = 10;

    internal sealed class Ledger
    {
        public uint TowerClears { get; set; }
        public uint AssaultClears { get; set; }
        public uint Week { get; set; }
        public uint Weekly { get; set; }
        public uint PassId { get; set; }
        public uint SeasonClears { get; set; }
        public uint AlternativeClaims { get; set; }
    }

    internal static Ledger? Read(PlayerInstance player)
    {
        try
        {
            var log = OfflineState.ReadLedger<Ledger>(player, Slot);
            return log.Weekly <= TrainingCap && log.SeasonClears <= TrainingCap ? log : null;
        }
        catch (JsonException) { return null; }
    }

    // Only called after SoloStages has validated the active mode, seed and success,
    // incremented the saved level counter and rejected already receipted attempts.
    internal static void RecordClear(PlayerInstance player, NtfSyncPlayer sync, uint activity, uint level) =>
        RecordClear(player, sync, activity, level, OfflineActivityState.SignDayNow());

    internal static void RecordClear(PlayerInstance player, NtfSyncPlayer sync, uint activity, uint level, uint today)
    {
        if (today == 0 || OnlineTables.Mode(activity) is not { } mode) return;
        var eligible = level switch
        {
            9502 => LocalTables.Value(mode, "Type") == 9 && LocalTables.Numbers(mode["Training"]).Contains(level),
            60208 => activity == 106 && LocalTables.Value(mode, "Type") == 13,
            _ => false
        };
        if (!eligible || Read(player) is not { } log) return;
        var clears = new OnlineState(player, null).Get(24, level);
        var watermark = level == 9502 ? log.TowerClears : log.AssaultClears;
        var week = (today + 3) / 7;
        if (clears == uint.MaxValue || clears <= watermark || log.Week > week) return;
        if (level == 9502) log.TowerClears = clears;
        else log.AssaultClears = clears;
        if (week != log.Week)
        {
            log.Week = week;
            log.Weekly = 0;
        }
        log.Weekly = Math.Min(TrainingCap, log.Weekly + 1);
        OfflineDailyMissions.RefreshDay(player, sync, today);
        OfflineBattlePass.Refresh(player, sync, today);
        var goals = new OfflineAchievements(player, sync);
        goals.Update(52, row => row.ID switch { 201 => log.Weekly, 10307 => 1u, _ => 0u });
        // One training clear counts as 100 local points. The original quests take
        // the better of the two sources, never the sum of training and online points.
        var points = log.Weekly * 100;
        goals.Update(66, row => row.ID == 202 ? points : 0);
        if (OfflineBattlePass.Current is { Id: Season } pass)
        {
            if (log.PassId != Season)
            {
                log.PassId = Season;
                log.SeasonClears = log.AlternativeClaims = 0;
            }
            log.SeasonClears = Math.Min(TrainingCap, log.SeasonClears + 1);
            if (pass.Weekly.Contains(6007u) && OfflineActivityQuests.QuestType(6007) == 66)
                OfflineActivityQuests.RecordGameResult(player, sync, 6007, points);
        }
        OfflineState.Write(player, Slot, log);
    }

    // Lifetime level counters have no dates. They can establish a first clear,
    // never a fresh weekly training run or any of the four local milestones.
    internal static bool RestoreHistory(PlayerInstance player, OfflineAchievements goals)
    {
        var p = new OnlineState(player, null);
        p.Index(24);
        var changed = (p.Get(24, 9502) is > 0 and < uint.MaxValue || p.Get(24, 60208) is > 0 and < uint.MaxValue) &&
            goals.Update(52, row => row.ID == 10307 ? 1u : 0u);
        if (OfflineBattlePass.Current is not { Id: Season } pass || p.Get(25, 1) != Season) return changed;
        p.Index(7);
        // SeasonBossLogic.GetLevelPassTimes uses SGID 26 and 100 + 10 * id + 6.
        // The adjacent +7 counter records attempts, including losses.
        var won = player.Data.StrAttrs.FirstOrDefault(a => a.Gid == 26 && a.Sid == 35126)?.Val;
        var played = player.Data.StrAttrs.FirstOrDefault(a => a.Gid == 26 && a.Sid == 35127)?.Val;
        if (uint.TryParse(won, NumberStyles.None, CultureInfo.InvariantCulture, out var wins) && wins is > 0 and < uint.MaxValue &&
            (played == null || uint.TryParse(played, NumberStyles.None, CultureInfo.InvariantCulture, out var attempts) && attempts >= wins) &&
            OfflineActivityQuests.Parameters(7435) is [3502])
            Restore(7435, 1);
        // All five tiers measure the SAME 25th voyage event. Do not sum them or
        // use the previous event's 20810..20814. Task 17012 was reused by two
        // hide-and-seek seasons and cannot establish the season of a skill use.
        if (p.Get(138, 101) == 25)
        {
            uint badges = 0;
            for (uint id = 21210; id <= 21214; id++)
            {
                var progress = p.Get(7, id) >> 1;
                if (progress > 0 && OfflineActivityQuests.QuestType(id) == 344 &&
                    progress <= LocalTables.Value(OnlineRewards.Quest(id), "CheckValue"))
                    badges = Math.Max(badges, progress);
            }
            if (badges > 0 && OfflineActivityQuests.QuestType(7436) == 344) Restore(7436, badges);
        }
        // OnlineLevel.GetPassTime reads group 24. Only 113 maps to 9913;
        // adjacent difficulty 114 uses 9914 and belongs to a different objective.
        if (p.Get(24, 9913) is > 0 and < uint.MaxValue and var raids && OfflineActivityQuests.Parameters(7437) is [113])
            Restore(7437, raids);
        return changed;

        void Restore(uint id, uint progress)
        {
            if (pass.Normal.Contains(id) && (p.Get(7, id) & 1) == 0)
                changed |= OfflineActivityQuests.RecordGameResult(player, null, id, progress);
        }
    }
}
