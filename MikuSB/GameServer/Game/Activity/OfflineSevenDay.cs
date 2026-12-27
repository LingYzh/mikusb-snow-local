using System.Text.Json;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Activity;

internal static class OfflineSevenDay
{
    public const uint ActivityId = 5;
    public const uint PointCurrency = 5;
    private const uint DaySid = ActivityId * 10 + 3;
    private const uint RewardSid = ActivityId * 10 + 4;
    private static readonly IReadOnlyDictionary<uint, uint[]> TasksByDay =
        Load<DayConfig>("seven_day_achievements.json").Where(row => row.ActId == ActivityId)
            .ToDictionary(row => row.DayId, row => row.AchieveId);
    private static readonly IReadOnlyDictionary<uint, TierConfig> Tiers =
        Load<TierConfig>("seven_day_awards.json").Where(row => row.ActId == ActivityId).ToDictionary(row => row.AwardId);
    public static readonly uint[] TaskIds = TasksByDay.OrderBy(row => row.Key).SelectMany(row => row.Value).ToArray();

    public static bool Refresh(PlayerInstance player, NtfSyncPlayer? sync = null)
    {
        var day = RewardGrant.GetOrCreateAttr(player, OfflineActivityState.GroupId, DaySid);
        var current = (uint)Math.Clamp((long)OfflineActivityState.SignDayNow() -
            OfflineActivityState.SignDay(player.Data.RegisterTime) + 1, 1, TasksByDay.Count);
        var changed = day.Val != current;
        day.Val = current;
        if (sync != null)
            RewardGrant.SyncAttr(player, sync, day);
        changed |= OfflineActivityQuests.RecordSevenDayInventory(player, sync);
        changed |= OfflineActivityQuests.RecordNerveProgress(player, sync);
        changed |= OfflineActivityQuests.RecordEchoProgress(player, sync);
        changed |= OfflineActivityQuests.RecordCombatTraining(player, sync);
        return changed;
    }

    public static async Task<IReadOnlyList<uint[]>?> ClaimTask(PlayerInstance player, NtfSyncPlayer sync, uint day, uint id)
    {
        var openDay = RewardGrant.GetOrCreateAttr(player, OfflineActivityState.GroupId, DaySid).Val;
        if (day > openDay || !TasksByDay.TryGetValue(day, out var tasks) || !tasks.Contains(id))
            return null;
        return await OfflineActivityQuests.ClaimQuest(player, sync, id);
    }

    public static async Task<uint[]?> ClaimTier(PlayerInstance player, NtfSyncPlayer sync, uint index)
    {
        if (!Tiers.TryGetValue(index, out var tier) || index is 0 or >= 32)
            return null;
        var state = RewardGrant.GetOrCreateAttr(player, OfflineActivityState.GroupId, RewardSid);
        var flag = 1u << (int)index;
        var points = RewardGrant.GetOrCreateAttr(player, RewardGrant.CashGroupId, PointCurrency * 2 + 1);
        if ((state.Val & flag) != 0 || points.Val < tier.NeedPoint)
            return null;

        await RewardGrant.GrantAsync(player, sync, tier.ItemAward);
        state.Val |= flag;
        RewardGrant.SyncAttr(player, sync, state);
        return tier.ItemAward;
    }

    public static async Task<IReadOnlyList<IReadOnlyList<uint[]>>> ClaimAll(PlayerInstance player, NtfSyncPlayer sync)
    {
        var groups = new List<IReadOnlyList<uint[]>>();
        foreach (var (day, tasks) in TasksByDay.OrderBy(row => row.Key))
        {
            foreach (var task in tasks)
            {
                if (await ClaimTask(player, sync, day, task) is { } rewards)
                    groups.Add(rewards);
            }
        }
        foreach (var tier in Tiers.Keys.Order())
        {
            if (await ClaimTier(player, sync, tier) is { } reward)
                groups.Add([reward]);
        }
        return groups;
    }

    private static T[] Load<T>(string name)
    {
        var path = Path.Combine(OfflineActivityState.ResourceRoot, "activity", "seven_day", name);
        return JsonSerializer.Deserialize<T[]>(File.ReadAllBytes(path)) ?? [];
    }

    private sealed record DayConfig(uint ActId, uint DayId, uint[] AchieveId);
    private sealed record TierConfig(uint ActId, uint AwardId, uint NeedPoint, uint[] ItemAward);
}
