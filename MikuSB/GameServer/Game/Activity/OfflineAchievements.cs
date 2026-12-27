using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Activity;

// Group 2 on the wire is separate from activity quests (group 7), even for identical IDs.
internal sealed partial class OfflineAchievements(PlayerInstance player, NtfSyncPlayer? sync)
{
    internal const uint Group = 2;
    private const uint WeeklyScores = 10013;
    private const uint Weekly = 2, Milestone = 3, Branch = 4, ChapterAward = 5;
    private static readonly ILookup<uint, DailyAchievementExcel> ByType =
        GameData.AchievementTasks.Values.ToLookup(t => t.Type ?? 0);
    private static readonly ILookup<uint, DailyAchievementExcel> Branches =
        GameData.AchievementTasks.Values.Where(t => t.Group == Branch).ToLookup(t => t.ChapterGroup ?? 0);
    private static readonly DailyAchievementExcel[] Chapters = GameData.AchievementTasks.Values
        .Where(t => t.Group == ChapterAward).OrderBy(t => t.ChapterGroup).ToArray();
    private readonly Dictionary<uint, PlayerAttr> flags = player.Data.Attrs
        .Where(a => a.Gid == Group).ToDictionary(a => a.Sid);
    private readonly DateTime now = DateTime.Now;
    private uint Read(uint id) => flags.GetValueOrDefault(id)?.Val ?? 0;
    private bool Paid(uint id) => (Read(id) & 1) != 0;

    private bool Open(DailyAchievementExcel row) =>
        (string.IsNullOrEmpty(row.StartTime) || OfflineActivityState.ParseTime(row.StartTime) <= now) &&
        (string.IsNullOrEmpty(row.EndTime) || now < OfflineActivityState.ParseTime(row.EndTime));

    private void Set(uint id, uint value)
    {
        if (!flags.TryGetValue(id, out var attr))
        {
            flags[id] = attr = new PlayerAttr { Gid = Group, Sid = id };
            player.Data.Attrs.Add(attr);
        }
        OfflineDailyMissions.Set(player, sync, attr, value);
    }

    public static bool Record(PlayerInstance player, NtfSyncPlayer sync, uint type, uint key, uint count)
    {
        if (!ByType.Contains(type) || count == 0)
            return false;
        var tasks = new OfflineAchievements(player, sync);
        return tasks.Update(type, row => row.Keys.Count == 0 || row.Keys.Contains(key) ? count : 0, add: true);
    }

    public bool Update(uint type, Func<DailyAchievementExcel, uint> measure, bool add = false)
    {
        var changed = false;
        foreach (var row in ByType[type])
        {
            var previous = Read(row.ID) >> 1;
            if (previous >= row.Target || Paid(row.ID) || !Open(row))
                continue;
            var value = measure(row);
            var next = (uint)Math.Min(row.Target, (ulong)value + (add ? previous : 0));
            if (next <= previous)
                continue;
            // The achievement list displays the first completion date, stored in the progress bits.
            if (row.Group == Milestone && next == row.Target)
                next = (uint)Math.Min(int.MaxValue, new DateTimeOffset(now).ToUnixTimeSeconds());
            Set(row.ID, next << 1);
            changed = true;
        }
        return changed;
    }

    public static void Reset(PlayerInstance player, NtfSyncPlayer? sync, bool tower)
    {
        foreach (var attr in player.Data.Attrs)
        {
            if (!tower && attr.Gid == WeeklyScores)
                attr.Val = 0;
            else if (attr.Gid == Group && attr.Val != 0 &&
                GameData.AchievementTasks.TryGetValue(attr.Sid, out var row) &&
                row.Group == Weekly && row.FollowsTowerCycle == tower)
                OfflineDailyMissions.Set(player, sync, attr, 0);
        }
    }

    public void RecordBoss(uint id, uint difficulty, int score, bool noRetreat)
    {
        Update(40, _ => 1, add: true);
        Update(18, _ => 1, add: true);
        if (noRetreat && GameData.BossPvpBossData.TryGetValue(id, out var boss))
            Update(127, row => row.Keys is [var diff, var target] &&
                diff == difficulty && target == boss.BossID ? 1u : 0u);
        // Offline boss records outlive the weekly cycle. Count each boss's best score this week.
        var best = RewardGrant.GetOrCreateAttr(player, WeeklyScores, id);
        if (score <= best.Val)
            return;
        best.Val = (uint)score;
        var total = (uint)Math.Min(uint.MaxValue, player.Data.Attrs
            .Where(a => a.Gid == WeeklyScores).Sum(a => (long)a.Val));
        Update(65, _ => total);
    }

    public async Task<List<IReadOnlyList<uint[]>>> Claim(IEnumerable<uint> ids, uint requestedGroup,
        AchievementPayout? payout = null)
    {
        var granted = new List<IReadOnlyList<uint[]>>();
        if (sync == null || requestedGroup is not (0 or Weekly or Milestone or Branch))
            return granted;
        var chapter = Chapters.FirstOrDefault(c => !Paid(c.ID))?.ChapterGroup;
        // In this table every prerequisite has a lower ID. Pay the chapter extra after its objectives.
        var rows = ids.Distinct().Select(id => GameData.AchievementTasks.GetValueOrDefault(id))
            .OfType<DailyAchievementExcel>().OrderBy(row => row.Group == ChapterAward).ThenBy(row => row.ID);
        foreach (var row in rows)
        {
            if (requestedGroup != 0 && requestedGroup != row.Group &&
                !(requestedGroup == Branch && row.Group == ChapterAward))
                continue;
            if (!Open(row) || Paid(row.ID) || row.Awards.Count == 0 ||
                row.PreID is > 0 && !Paid(row.PreID.Value))
                continue;
            if (row.Group is Branch or ChapterAward && (chapter == null || row.ChapterGroup != chapter))
                continue;
            if (row.Group == ChapterAward)
            {
                var branch = Branches[row.ChapterGroup!.Value];
                if (!branch.Any() || !branch.All(task => Paid(task.ID)))
                    continue;
            }
            else if (Read(row.ID) >> 1 < row.Target)
                continue;
            var items = row.Awards.Select(award => award.ToArray()).ToArray();
            if (payout != null && !payout.Fits(items)) continue;
            await RewardGrant.GrantManyAsync(player, sync, items);
            Set(row.ID, Read(row.ID) | 1);
            granted.Add(items);
        }
        if (granted.Count > 0)
            Update(42, _ => (uint)granted.Count, add: true);
        return granted;
    }
}
