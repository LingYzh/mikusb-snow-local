using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Activity;

internal static class OfflineDailyAchievements
{
    private const uint TaskGroup = 2;
    private const uint PointGroup = 8;
    private const uint PointSid = 1;
    private const uint TierStart = 10;
    private static readonly Dictionary<uint, DailyAchievementExcel[]> ByType =
        GameData.DailyAchievements.Values.GroupBy(row => row.Type!.Value).ToDictionary(g => g.Key, g => g.ToArray());

    public static bool IsDailyAttribute(PlayerAttr attr) =>
        attr.Gid == TaskGroup && GameData.DailyAchievements.ContainsKey(attr.Sid) ||
        attr.Gid == PointGroup && (attr.Sid == PointSid || attr.Sid is >= TierStart and <= 19);

    public static bool Record(PlayerInstance player, NtfSyncPlayer sync, uint type, uint key, uint count)
    {
        if (!ByType.TryGetValue(type, out var rows) || count == 0)
            return false;
        var changed = OfflineDailyMissions.Refresh(player, sync);
        foreach (var row in rows)
        {
            if (row.Keys.Count != 0 && !row.Keys.Contains(key))
                continue;
            var attr = RewardGrant.GetOrCreateAttr(player, TaskGroup, row.ID);
            var progress = attr.Val >> 1;
            if (progress >= row.Target)
                continue;
            var next = (uint)Math.Min(row.Target, (ulong)progress + count);
            OfflineDailyMissions.Set(player, sync, attr, (next << 1) | (attr.Val & 1));
            changed = true;
        }
        return changed;
    }

    public static async Task<List<IReadOnlyList<uint[]>>> Claim(PlayerInstance player, NtfSyncPlayer sync,
        IEnumerable<uint> tasks, IEnumerable<uint> tiers, AchievementPayout? payout = null)
    {
        OfflineDailyMissions.Refresh(player, sync);
        var groups = new List<IReadOnlyList<uint[]>>();
        foreach (var id in tasks.Distinct())
        {
            if (!GameData.DailyAchievements.TryGetValue(id, out var task))
                continue;
            var attr = player.Data.Attrs.FirstOrDefault(a => a.Gid == TaskGroup && a.Sid == id);
            if (attr == null || (attr.Val & 1) != 0 || (attr.Val >> 1) < task.Target)
                continue;

            var items = task.Awards.Select(item => item.ToArray()).ToList();
            if (task.Points > 0 && (ulong)task.Points +
                (player.Data.Attrs.FirstOrDefault(a => a.Gid == PointGroup && a.Sid == PointSid)?.Val ?? 0) > uint.MaxValue)
                continue;
            if (payout != null && !payout.Fits(items)) continue;
            await RewardGrant.GrantManyAsync(player, sync, items);
            if (task.Points > 0)
            {
                var points = RewardGrant.GetOrCreateAttr(player, PointGroup, PointSid);
                OfflineDailyMissions.Set(player, sync, points, points.Val + task.Points);
                OfflineActivityQuests.RecordEvent(player, sync, 109, 0, task.Points);
                items.Add([4, 1, 3, 1, task.Points]);
            }
            OfflineDailyMissions.Set(player, sync, attr, attr.Val | 1);
            groups.Add(items);
        }

        if (groups.Count > 0)
            new OfflineAchievements(player, sync).Update(42, _ => (uint)groups.Count, add: true);

        // The quick-claim request includes locked tiers. Recheck after crediting this batch of tasks.
        var total = player.Data.Attrs.FirstOrDefault(a => a.Gid == PointGroup && a.Sid == PointSid)?.Val ?? 0;
        var rewards = GameData.DailyPointRewards;
        var granted = false;
        foreach (var index in tiers.Distinct())
        {
            if (index is < 1 or > 10 || index > rewards.Count)
                continue;
            var tier = rewards[(int)index - 1];
            if (total < tier.AchievementPoint)
                continue;
            var flag = RewardGrant.GetOrCreateAttr(player, PointGroup, TierStart + index - 1);
            if (flag.Val != 0)
                continue;
            var items = tier.Rewards.Select(item => item.ToArray()).ToArray();
            if (payout != null && !payout.Fits(items)) continue;
            await RewardGrant.GrantManyAsync(player, sync, items);
            OfflineDailyMissions.Set(player, sync, flag, 1);
            groups.Add(items);
            granted = true;
        }
        if (granted && Enumerable.Range(0, rewards.Count).All(i => player.Data.Attrs.Any(a =>
                a.Gid == PointGroup && a.Sid == TierStart + i && a.Val != 0)))
            OfflineActivityQuests.RecordEvent(player, sync, 146, 1, 1);
        return groups;
    }
}
