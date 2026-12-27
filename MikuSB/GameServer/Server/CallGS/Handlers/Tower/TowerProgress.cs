using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Tower;

internal static class TowerProgress
{
    public const uint Group = 3;
    public const uint PassGroup = 22;
    public const uint RewardBase = 100;
    public const uint LevelStateBase = 10000;
    private const uint AttemptGroup = 10012;
    private const uint Completed = 1u << 31;
    internal enum AttemptStatus { Invalid, Running, Finished }

    public static ClimbTowerTimeExcel? CurrentCycle =>
        ResolveCycle(GameData.ClimbTowerTimeData.Values, DateTime.UtcNow.AddHours(8));

    // Offline resources can predate the current day. Keep the last started cycle available.
    internal static ClimbTowerTimeExcel? ResolveCycle(IEnumerable<ClimbTowerTimeExcel> rows, DateTime now)
    {
        ClimbTowerTimeExcel? first = null, latest = null, active = null;
        foreach (var row in rows)
        {
            if (row.Start is not { } start || row.End is not { } end)
                continue;
            if (first == null || start < first.Start)
                first = row;
            if (start > now)
                continue;
            if (latest == null || start >= latest.Start)
                latest = row;
            if (now < end && (active == null || start < active.Start))
                active = row;
        }
        return active ?? latest ?? first;
    }

    public static int Section(ClimbTowerTimeExcel? cycle, uint towerId)
    {
        if (cycle == null || towerId == 0)
            return 0;
        if (cycle.GetLevelGroups(1).Any(group => group.Contains(towerId)))
            return 1;
        return cycle.GetLevelGroups(2).Any(group => group.Contains(towerId)) ? 2 : 0;
    }

    public static uint CheckpointSid(int section) => section == 1 ? 2u : 3u;
    public static uint FirstSlot(int section) => section == 1 ? 1u : 4u;

    private static uint Read(PlayerInstance player, uint group, uint sid) =>
        player.Data.Attrs.FirstOrDefault(a => a.Gid == group && a.Sid == sid)?.Val ?? 0;

    // Reconnect can replay a settlement on a fresh connection. Persist the run, including its terminal state.
    public static void Begin(PlayerInstance player, int level, int seed)
    {
        RewardGrant.GetOrCreateAttr(player, AttemptGroup, 1).Val = (uint)level;
        RewardGrant.GetOrCreateAttr(player, AttemptGroup, 2).Val = (uint)seed;
    }

    public static void Finish(PlayerInstance player) =>
        RewardGrant.GetOrCreateAttr(player, AttemptGroup, 2).Val |= Completed;

    public static AttemptStatus CheckAttempt(PlayerInstance player, int towerId, int levelId, int? seed)
    {
        if (towerId <= 0 || levelId <= 0 || seed is not > 0 ||
            !GameData.ClimbTowerLevelOrderData.TryGetValue((uint)towerId, out var order) || order.LevelID != levelId ||
            Read(player, AttemptGroup, 1) != order.LevelID)
            return AttemptStatus.Invalid;
        var saved = Read(player, AttemptGroup, 2);
        if ((saved & ~Completed) != seed)
            return AttemptStatus.Invalid;
        return (saved & Completed) == 0 ? AttemptStatus.Running : AttemptStatus.Finished;
    }

    public static bool Playing(PlayerInstance player, uint towerId) =>
        GameData.ClimbTowerLevelOrderData.TryGetValue(towerId, out var order) &&
        Read(player, AttemptGroup, 1) == order.LevelID && Read(player, AttemptGroup, 2) is > 0 and < Completed;

    internal static bool MatchesSeed(PlayerInstance player, uint seed) =>
        seed is > 0 and < Completed && Read(player, AttemptGroup, 2) == seed;

    public static bool SelectDifficulty(PlayerInstance player, NtfSyncPlayer sync, uint diff)
    {
        var current = Read(player, Group, 4);
        if (!GameData.ClimbTowerDiffData.ContainsKey(diff) || diff == 0 ||
            (current != 0 && current != diff) || diff - 1 > Read(player, Group, 5))
            return false;
        var attr = RewardGrant.GetOrCreateAttr(player, Group, 4);
        attr.Val = diff;
        RewardGrant.SyncAttr(player, sync, attr);
        return true;
    }

    public static bool UpdateHistory(PlayerInstance player, NtfSyncPlayer sync, ClimbTowerTimeExcel cycle)
    {
        var diff = Read(player, Group, 4);
        if (diff <= Read(player, Group, 5) || !GameData.ClimbTowerDiffData.ContainsKey(diff))
            return false;
        var advanced = cycle.GetLevelGroups(2);
        if (advanced.Count == 0 || advanced.Any(layer => layer.Count == 0 || layer.Any(id =>
                !GameData.ClimbTowerLevelOrderData.TryGetValue(id, out var order) ||
                Read(player, PassGroup, order.LevelID) == 0)))
            return false;
        var history = RewardGrant.GetOrCreateAttr(player, Group, 5);
        history.Val = diff;
        RewardGrant.SyncAttr(player, sync, history);
        return true;
    }

    public static bool UpdateCycle(PlayerInstance player, NtfSyncPlayer sync, ClimbTowerTimeExcel cycle)
    {
        var time = RewardGrant.GetOrCreateAttr(player, Group, 1);
        if (time.Val == cycle.ID)
            return UpdateHistory(player, sync, cycle);
        if (time.Val != 0)
        {
            OfflineAchievements.Reset(player, sync, tower: true);
            var previous = GameData.ClimbTowerTimeData.GetValueOrDefault(time.Val) ?? cycle;
            UpdateHistory(player, sync, previous);
            var reset = GameData.ClimbTowerLevelOrderData.Values.Where(row => row.Reset == 1).ToArray();
            var passes = reset.Select(row => row.LevelID).ToHashSet();
            var state = reset.Select(row => LevelStateBase + row.ID).ToHashSet();
            state.UnionWith([3, 4, 40, 41, 42, 50, 51, 60, 61]);
            AddRotatingRewards(previous);
            AddRotatingRewards(cycle);
            var expired = passes.Contains(Read(player, AttemptGroup, 1));
            foreach (var attr in player.Data.Attrs)
            {
                if (attr.Val == 0)
                    continue;
                if (attr.Gid == AttemptGroup && expired)
                    attr.Val = 0;
                else if (attr.Gid == Group && state.Contains(attr.Sid) ||
                         attr.Gid == PassGroup && passes.Contains(attr.Sid))
                {
                    attr.Val = 0;
                    RewardGrant.SyncAttr(player, sync, attr);
                }
            }

            void AddRotatingRewards(ClimbTowerTimeExcel source)
            {
                var start = RewardBase + (uint)source.GetLevelGroups(1).Count;
                var count = source.GetLevelGroups(2).Count;
                for (uint i = 1; i <= count; i++)
                    state.Add(start + i);
            }
        }
        time.Val = cycle.ID;
        RewardGrant.SyncAttr(player, sync, time);
        return true;
    }

    public static uint MergeStars(uint current, int area, int mask) =>
        current | ((uint)(mask & 7) << ((area - 1) * 3));

    public static bool ClearCheckpoint(PlayerInstance player, NtfSyncPlayer sync, int section, uint towerId)
    {
        if (section is not (1 or 2) || towerId == 0)
            return false;

        var checkpoint = player.Data.Attrs.FirstOrDefault(a => a.Gid == Group && a.Sid == CheckpointSid(section));
        if (checkpoint == null || (checkpoint.Val & 0x00ff_ffff) != towerId)
            return false;

        // Team HP, template IDs and energy belong to this run. Earned stars and rewards survive failure.
        var first = FirstSlot(section) * 10;
        foreach (var attr in player.Data.Attrs)
        {
            if (attr.Gid != Group || attr.Val == 0)
                continue;
            if (attr != checkpoint && (attr.Sid < first || attr.Sid - first is not (0 or 1 or 2 or 10 or 11 or 20 or 21)))
                continue;
            attr.Val = 0;
            RewardGrant.SyncAttr(player, sync, attr);
        }
        return true;
    }
}
