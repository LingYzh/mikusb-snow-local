using MikuSB.Data;
using MikuSB.Database;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.GameServer.Server.CallGS.Handlers.OnlineLocal;
using MikuSB.Proto;
using System.Text.Json;
using System.Text.Json.Nodes;
using static MikuSB.GameServer.Game.OnlineLocal.OnlineTables;

namespace MikuSB.GameServer.Game.Activity;

// The local board shares the original personal quest receipts. Do not use the
// mail period, rank rewards, or group 181 as substitutes for verified results.
public static class LocalBossRewards
{
    internal static bool InWindow(JsonObject period, DateTimeOffset now) =>
        now.ToUnixTimeSeconds() >= Start(period) && now.ToUnixTimeSeconds() < LocalEnd;

    internal static string? Blocked(OnlineState p, JsonObject period, DateTimeOffset now)
    {
        if (!InWindow(period, now)) return "当前不在本地挑战期。";
        var level = WorldLevel(period["LevelList"].At(0));
        if (level == null || Row("map/map", level.Number("MapID"), "ID") == null) return "缺少本地关卡配置。";
        var required = Math.Max(period["Condition"].Number("1"), level["Condition"].Number("1"));
        if (p.Player.Data.Level < required) return $"需要达到 {required} 级。";
        if (p.Get(23, 3) != 0 || p.Get(23, 4) != 0) return "请先退出联机房间。";
        if (p.Get(179, 2) == 0) return "今天的挑战次数已用完。";
        if (WorldBoss.Occupied(p, period.Number("ActID")) >= 100) return "本期已记录 100 次挑战。";
        return null;
    }

    internal static string Challenge(JsonObject period) => JsonSerializer.Serialize(new
    {
        tbLocalBoss = new
        {
            nID = period.Number("Id"), nActID = period.Number("ActID"),
            nLevelID = period["LevelList"].At(0), nEndTime = LocalEnd
        }
    });

    public static IEnumerable<(uint Id, string Label, string Detail, string Key)> Options(
        PlayerInstance player, string action, DateTimeOffset now)
    {
        if (action != "boss") yield break;
        var p = new OnlineState(player, null);
        p.Index(179);
        var activity = p.Get(179, 0);
        var phase = p.Get(179, 1);
        if (World(activity, phase) is not { } period || !InWindow(period, now)) yield break;
        var tasks = WorldBoss.Milestones(p, period).Where(m => m.Task.Number("Type") is 381 or 382).ToArray();
        var best = tasks.FirstOrDefault(m => m.Task.Number("Type") == 381).Amount;
        var count = tasks.FirstOrDefault(m => m.Task.Number("Type") == 382).Amount;
        var summary = $"已确认 {count} 次，最高伤害 {best:N0}";
        var day = OfflineActivityState.SignDay(now.ToUnixTimeSeconds());
        var prefix = $"B{player.Uid}_{activity}_{phase}_{day}_{count}_{best}";
        if (LocalPractice.Supports(player, boss: true))
        {
            var level = period["LevelList"].At(0);
            var attempts = p.Get(179, 2);
            var state = Blocked(p, period, now) ?? $"剩余 {attempts} 次，进游戏确认后编队";
            yield return (level, $"第 {phase} 期本地挑战", $"{summary}。{state}", $"{prefix}_{level}_{attempts}");
        }
        p.Index(7);
        foreach (var (task, amount) in tasks)
        {
            var id = task.Number("ID");
            var target = task.Number("CheckValue");
            if (target == 0) continue;
            var label = task.Number("Type") == 381 ? $"伤害达 {target:N0}" : $"记录 {target} 次挑战";
            var paid = p.Get(7, id) & 1;
            var state = paid != 0 ? "已领取" : amount >= target ? "可领取" : "未完成";
            var rewards = Rewards(task["Rewards"]);
            var prize = rewards is [[5, 29, 18, 1, var quantity]] ? $"树叶书签 × {quantity}" : $"任务 {id}";
            yield return (id, label, $"{summary}。{prize}，{state}", $"{prefix}_{id}_{paid}");
        }
    }

    public static async Task<string> Claim(PlayerInstance player, NtfSyncPlayer sync, string action,
        uint id, string key, DateTimeOffset now)
    {
        var pending = new NtfSyncPlayer();
        var p = new OnlineState(player, pending);
        var activity = p.Get(179, 0);
        var phase = p.Get(179, 1);
        if (World(activity, phase) is not { } period || !InWindow(period, now)) return "当前不在本地挑战期。";
        var choice = Options(player, action, now).FirstOrDefault(row => row.Id == id);
        if (choice.Id == 0 || choice.Key != key) return "世界首领记录已变化，请刷新后重选。";
        if (id == period["LevelList"].At(0))
        {
            if (Blocked(p, period, now) is { } reason) return reason;
            if (player.Connection is not { } peer || !ReferenceEquals(CommunityLogin.Active(peer), player))
                return "请重新选择在线玩家。";
            await CallGSRouter.SendScript(peer, "WorldBossLogic_CheckOpen", Challenge(period));
            return "已发送本地挑战邀请。请在游戏主界面确认，只有保存战报才扣次数。";
        }

        if ((p.Get(7, id) & 1) != 0) return $"{choice.Label}已领取。";
        var task = OnlineRewards.Quest(id);
        var target = task.Number("CheckValue");
        if (task == null || target is 0 or > int.MaxValue || !WorldBoss.Milestones(p, period).Any(m =>
            m.Task.Number("ID") == id && m.Amount >= target))
            return "本人已确认的成绩尚未达到任务要求。";
        var prerequisite = task.Number("PreID");
        if (prerequisite != 0 && (p.Get(7, prerequisite) & 1) == 0) return "请先领取前置任务。";
        var rewards = Rewards(task["Rewards"]);
        if (task["Rewards"] is not JsonArray { Count: 1 } || rewards is not [[5, 29, 18, 1, var quantity]] ||
            !OnlineRewards.CanGrant(rewards[0])) return "未找到可核对的树叶书签奖励。";
        if (!new OnlineRewards.ClaimSpace(p).TryReserve(rewards)) return "背包空间不足，奖励已保留。";
        if (!await CommitBookmark(p, id, target, rewards[0])) return "奖励未保存，请稍后重新领取。";
        sync.MergeFrom(pending);
        return $"{choice.Label}已领取，树叶书签 +{quantity}。";
    }

    // The two personal task lists pay a single stack of bookmarks. OnlineState.Grant
    // saves each table separately, so the launcher stages only this stack and receipt.
    private static async Task<bool> CommitBookmark(OnlineState p, uint id, uint target, uint[] reward)
    {
        var player = p.Player;
        var bag = player.InventoryManager.InventoryData;
        var template = GameResourceTemplateId.FromGdpl(reward);
        var stack = bag.Items.Values.FirstOrDefault(item => item.TemplateId == template);
        var next = bag.NextUniqueUid;
        if (stack == null && (next is 0 or uint.MaxValue || InventoryFlags.Find(bag, next) != null ||
            player.CharacterManager.GetCharacterByGUID(next) != null)) return false;
        if (stack != null && (stack.UniqueId == 0 || bag.Items.GetValueOrDefault(stack.UniqueId) != stack)) return false;
        var count = stack?.ItemCount ?? 0;
        var receipt = player.Data.Attrs.FirstOrDefault(a => a.Gid == 7 && a.Sid == id);
        var previous = receipt?.Val ?? 0;
        var saved = false;
        try
        {
            await RewardGrant.GrantAsync(player, p.Sync, reward);
            if (p.Sync.Items is not [var item] || item.Template != template ||
                item.Id != (stack?.UniqueId ?? next) || item.Count != (ulong)count + reward[4]) return false;
            p.Set(7, id, Math.Max(previous, target << 1) | 1u);
            saved = CommunityStore.Transaction(() => DatabaseHelper.TrySaveDatabaseType(player.Data) &&
                DatabaseHelper.TrySaveDatabaseType(bag));
            return saved;
        }
        finally
        {
            if (!saved)
            {
                if (receipt == null) player.Data.Attrs.RemoveAll(a => a.Gid == 7 && a.Sid == id);
                else receipt.Val = previous;
                if (stack == null) { bag.Items.Remove(next); bag.NextUniqueUid = next; }
                else stack.ItemCount = count;
            }
        }
    }
}
