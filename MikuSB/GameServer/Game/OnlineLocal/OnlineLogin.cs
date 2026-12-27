using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using System.Text.Json.Nodes;
using static MikuSB.GameServer.Game.Activity.LocalTables;
using static MikuSB.GameServer.Game.OnlineLocal.OnlineTables;

namespace MikuSB.GameServer.Game.OnlineLocal;

internal static class OnlineLogin
{
    internal const string NormalPass = "online/online_battlepass";
    internal const string CombinedPass = "online/online_combine_battlepass";
    internal const string AssaultPass = "online/AssaultOps/assaultops_battlepass";
    internal const string Seasons = "online/AssaultOps/assaultops_season";
    internal static readonly Dictionary<uint, uint> PassOffsets = new()
    {
        [6] = 0, [5] = 20, [8] = 40, [7] = 60, [9] = 80, [10] = 100
    };

    internal static bool Initialize(PlayerInstance player)
    {
        var p = new OnlineState(player, null);
        var world = Rows(WorldList).MaxBy(Start);
        if (world != null)
        {
            p.Fill(179, 0, world.Number("Id"));
            p.Fill(179, 1, world.Number("ActID"));
        }
        p.Fill(120, 1, Rows("dlc/onlineboss/timelist").MaxBy(Start).Number("Id"));
        RefreshPasses(p);
        if (Rows("online/online").Length > 0)
        {
            p.Fill(171, 3, 1);
            p.Fill(176, 2, 1);
            p.Fill(183, 2, 1);
            OnlineItems.Initialize(p);
            RefreshDay(player, null, OfflineActivityState.SignDayNow());
            // A returning save may already own the required equipment. Rebuild only milestones
            // that can be measured from the save so the client can enable the claim button.
            OnlineItems.CheckProgress(p);
            OnlineItems.WeaponProgress(p);
        }
        return p.Changed;
    }

    internal static void RefreshModes(OnlineState p)
    {
        p.Index(23);
        foreach (var mode in Rows("online/online"))
        {
            var id = mode.Number("Id");
            if (id is > 0 and <= 300)
                p.Set(23, Sid(id, 1), Start(mode), force: true);
        }
    }

    internal static void RefreshPasses(OnlineState p)
    {
        p.Fill(125, 1, Rows(NormalPass).MaxBy(Start).Number("Id"));
        foreach (var (type, offset) in PassOffsets)
        {
            var active = Rows(CombinedPass).Where(r => r.Number("Type") == type).MaxBy(Start);
            p.Fill(138, offset + 1, active.Number("Id"));
        }
        // Only seasons referenced by an actual AssaultOps map participate. A future
        // season in the table alone does not make its passes or chips available.
        var seasons = Rows("online/online").Where(r => r.Number("Type") == 13)
            .Select(r => Row(Seasons, r["CustomData"].At(0))).OfType<JsonObject>()
            .ToArray();
        var season = seasons.FirstOrDefault(r => r.Number("Id") == p.Get(183, 3))
            ?? seasons.MaxBy(r => r.Number("Id"));
        if (season == null) return;
        p.Set(183, 3, season.Number("Id"));
        var available = season.Number("BattlepassNum");
        // Keep historical XP and receipt masks intact even if a stale selection is no longer available.
        var selected = p.Get(184, 1);
        uint first = 0, last = 0;
        foreach (var pass in Rows(AssaultPass))
        {
            var id = pass.Number("Id");
            if (id == 0 || id > available) continue;
            if (first == 0 || id < first) first = id;
            last = Math.Max(last, id);
            var sid = 12 + (id - 1) * 2;
            p.Set(184, sid, p.Get(184, sid) | 1);
        }
        p.Set(184, 2, last);
        if (selected > last || Row(AssaultPass, selected) == null) p.Set(184, 1, first);
    }

    private sealed class Calendar
    {
        public uint Day { get; set; }
    }

    internal static void RefreshDay(PlayerInstance player, NtfSyncPlayer? sync, uint today)
    {
        if (Rows("online/online").Length == 0 || today == 0) return;
        var clock = OfflineState.Read<Calendar>(player, 600);
        if (clock.Day >= today) return;
        var p = new OnlineState(player, sync);
        var weekly = clock.Day != 0 && (clock.Day + 3) / 7 != (today + 3) / 7;
        if (clock.Day != 0)
        {
            p.Set(23, 12, 0);
            p.Set(23, 13, 0);
            p.Set(141, 0, 0);
            if (weekly)
            {
                p.Set(23, 1, 0);
                p.Set(23, 2, 0);
            }
            p.Index(7);
            var passes = Rows(NormalPass).Where(r => r.Number("Id") == p.Get(125, 1))
                .Concat(Rows(CombinedPass).Where(r => PassOffsets.TryGetValue(r.Number("Type"), out var offset)
                    && r.Number("Id") == p.Get(138, offset + 1)))
                .Concat(Rows(Seasons).Where(r => r.Number("Id") == p.Get(183, 3)));
            foreach (var pass in passes)
            {
                foreach (var task in Tasks(pass, "Daily", "DailyQuest")) p.Set(7, task, 0);
                if (weekly)
                    foreach (var task in Tasks(pass, "Weekly", "WeeklyQuest")) p.Set(7, task, 0);
            }
        }
        if (World(p.Get(179, 0), p.Get(179, 1)) != null)
        {
            // The export specifies three participation milestones but no live allocation
            // service. The local quota is replenished once per game day. Abandoning is free.
            if (clock.Day != 0 || p.Get(179, 3) == 0)
                p.Set(179, 2, Math.Max(3u, p.Get(179, 2)));
            p.Set(179, 3, today * 86400 - 14400);
        }
        clock.Day = today;
        OfflineState.Write(player, 600, clock);
    }

    internal static uint? WorldDamage(PlayerInstance player, string name)
    {
        const string prefix = "WorldBoss_Global_";
        if (!name.StartsWith(prefix, StringComparison.Ordinal) ||
            !uint.TryParse(name.AsSpan(prefix.Length), out var level) || name != prefix + level)
            return null;
        var period = Rows(WorldList).FirstOrDefault(r => Numbers(r["LevelList"]).Contains(level));
        if (period == null) return null;
        var p = new OnlineState(player, null);
        return (uint)(Results(p, period, allowLegacyCounter: true).Sum(result => (long)result.Score) / 1_000_000);
    }

    internal sealed record ScoreRow(uint Index, uint Score, uint[] Team, uint Time);

    internal static IEnumerable<ScoreRow> Results(OnlineState p, JsonObject period, bool allowLegacyCounter = false)
    {
        var phase = period.Number("ActID");
        var limit = WorldLevel(period["LevelList"].At(0)).Number("BossMaxDamage");
        if (phase == 0 || (limit == 0 && !allowLegacyCounter)) yield break;
        p.Index(179);
        for (uint i = 1; i <= 100; i++)
        {
            var sid = 1000 * (phase - 1) + i * 10;
            if (p.Get(179, sid + 1) == 0) yield break;
            if (p.Get(179, sid + 6) != period.Number("Id") || p.Get(179, sid + 7) != phase) continue;
            // Keep invalid legacy slots occupied, but do not use them for either
            // the local ranking or recovery of personal quest progress.
            var score = p.Get(179, sid + 2);
            if (limit > 0 && score > limit) continue;
            var team = new[] { p.Get(179, sid + 3), p.Get(179, sid + 4), p.Get(179, sid + 5) }
                .Where(m => m != 0).ToArray();
            // Older counter-only saves have no team snapshot. They cannot qualify for a personal reward.
            if (team.Length == 0 && !allowLegacyCounter) continue;
            if (team.Any(code => code <= 100 || code >= 100_000 || code % 100 == 0)) continue;
            yield return new ScoreRow(i, score, team, p.Get(179, sid + 9));
        }
    }
}
