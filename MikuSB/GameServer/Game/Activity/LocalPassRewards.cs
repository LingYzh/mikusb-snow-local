using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Activity;

// Launcher-only actions. A client BuyLevel packet still uses the original clock.
// The launcher serializes actions on the player's queue and confirms each debit.
public static class LocalPassRewards
{
    private const uint Tasks = 10001, Levels = 10002;
    private static readonly uint[] Milestones = [1, 3, 5, 10];

    public static string Summary(PlayerInstance player, DateTimeOffset now)
    {
        var p = new OnlineState(player, null);
        var log = OfflineTrainingQuests.Read(player);
        var week = (OfflineActivityState.SignDay(now.ToUnixTimeSeconds()) + 3) / 7;
        if (log == null) return "训练记录无法读取，已保留原记录。";
        var weekly = log.Week == week ? log.Weekly : 0;
        var season = log.PassId == OfflineTrainingQuests.Season ? log.SeasonClears : 0;
        var status = p.Get(25, 2) is 1 or 2 ? "已有高级凭证资格" : "普通凭证可免费领奖，购买等级需已有高级或特级凭证";
        return $"第 24 期本地回放 · {status}。本周训练 {weekly}/10 场，每场 100 训练分，不计入联机积分。"
            + $"本期训练 {season}/10 场，完成 1、3、5、10 场可分别替代一项限定任务，与原任务共享领取标记。";
    }

    public static IEnumerable<(uint Id, string Label, string Detail, string Key)> Options(
        PlayerInstance player, string action, DateTimeOffset now) =>
        Plans(player, action, now).Select(o => (o.Id, o.Label, o.Detail, o.Key));

    private sealed record Plan(uint Id, string Label, string Detail, string Key, JsonArray? Requests = null,
        uint Amount = 0, DateTimeOffset? PurchaseTime = null);

    // Replay the original UTC+8 period at its original length. The final hour
    // remains closed every cycle. Neither the player's receipts nor XP reset.
    internal static DateTimeOffset? ReplayTime(BattlePassTimeExcel pass, DateTimeOffset instant)
    {
        if (instant.ToUnixTimeSeconds() is < 0 or >= OnlineTables.LocalEnd ||
            OfflineActivityState.ParseTime(pass.StartTime) is not { } from ||
            OfflineActivityState.ParseTime(pass.EndTime) is not { } to || to <= from) return null;
        var start = new DateTimeOffset(from, TimeSpan.FromHours(8));
        return instant < start ? null : start.AddTicks((instant - start).Ticks % (to - from).Ticks);
    }

    private static IEnumerable<Plan> Plans(PlayerInstance player, string action, DateTimeOffset now)
    {
        if (action != "pass" || OfflineBattlePass.Current is not { Id: OfflineTrainingQuests.Season, ExpStep: > 0 } pass ||
            ReplayTime(pass, now) is not { } replay || !GameData.BattlePassLevels.TryGetValue(pass.Id, out var tiers) ||
            tiers.Count == 0) yield break;
        var p = new OnlineState(player, null);
        p.Index(25);
        var day = OfflineActivityState.SignDay(now.ToUnixTimeSeconds());
        if (p.Get(25, 1) != pass.Id || p.Get(OfflineActivityQuests.LoginDayGroup, 2) != day) yield break;
        p.Index(7);
        var xp = p.Get(25, 3);
        var premium = p.Get(25, 2);
        var level = xp / pass.ExpStep;
        var max = tiers.Last().Key;
        var key = $"{player.Uid:X}-{pass.Id:X}-{day:X}-{xp:X}-{premium:X}";
        var title = $"第 {pass.Id} 期本地回放 · 当前 {level} 级";
        var normal = p.Get(25, 100);
        var advanced = p.Get(25, 200);
        var owned = premium is 1 or 2;
        if (level > normal || owned && level > advanced)
            yield return new(Levels, "领取等级奖励", $"{title}，按已有凭证领取，追加物资每轨每次最多 10 级。",
                $"L-{key}-{normal:X}-{advanced:X}");
        if (xp == uint.MaxValue) yield break;
        var list = new JsonArray();
        var weekly = p.Get(25, 5);
        var allowance = pass.MaxExPerWeek - Math.Min(weekly, pass.MaxExPerWeek);
        var capacity = uint.MaxValue - xp;
        var used = 0;
        ulong mask = 0;
        foreach (var (type, ids) in new[] { (1u, pass.Daily), (2u, pass.Weekly), (3u, pass.Normal) })
        foreach (var id in ids)
        {
            var index = used++;
            var value = p.Get(7, id);
            if (type != 3 && allowance == 0 || (value & 1) != 0 || index >= 64 ||
                !OfflineActivityQuests.MeetsTarget(id, value) ||
                OfflineActivityQuests.Claimable(player, id) is not [[4, 1, 4, var source, > 0 and var award]] || type != source) continue;
            var amount = type == 3 ? award : Math.Min(award, allowance);
            if (amount > capacity) continue;
            capacity -= amount;
            if (type != 3) allowance -= amount;
            list.Add(new JsonArray(type, id));
            mask |= 1ul << index;
        }
        if (list.Count > 0)
            yield return new(Tasks, "领取任务经验", $"{title}，已完成 {list.Count} 项。日常与周常合计每周最多 {pass.MaxExPerWeek} 经验。",
                $"T-{key}-{mask:X}-{weekly:X}", list);

        var log = OfflineTrainingQuests.Read(player);
        if (log?.PassId == pass.Id)
        {
            for (var i = 0; i < Milestones.Length; i++)
            {
                var id = 7435u + (uint)i;
                var progress = p.Get(7, id);
                if (log.SeasonClears < Milestones[i] || (log.AlternativeClaims & (1u << i)) != 0 ||
                    !pass.Normal.Contains(id) || (progress & 1) != 0 || OfflineActivityQuests.MeetsTarget(id, progress) ||
                    OnlineRewards.Quest(id) is not { } rule || LocalTables.Value(rule, "PreID") > 0 ||
                    OnlineTables.Rewards(rule["Rewards"]) is not [[4, 1, 4, 3, var amount]] || amount > uint.MaxValue - xp)
                    continue;
                yield return new(id, $"本地训练 {Milestones[i]} 场 · {amount} 经验",
                    $"{title}。替代限定任务 {id}，二者仅可领取一次。保留原任务进度，不产生联机战绩。",
                    $"A-{key}-{id}-{amount:X}-{progress:X}", Amount: amount);
            }
        }
        if (!owned || level >= max || OfflineSeasonProgress.LevelPrice(replay) is not [2, > 0 and var price]) yield break;
        var balance = p.Get(1, 5);
        foreach (var count in new uint[] { 1, 5, 10 })
        {
            var cost = (ulong)price * count;
            if (cost > balance || count > max - level || (ulong)count * pass.ExpStep > uint.MaxValue - xp) continue;
            yield return new(count, $"购买 {count} 级 · {cost} 数据金",
                $"{title}，确认后扣除 {cost} 本地数据金，余额 {balance}，提升至 {level + count} 级，上限 {max} 级。仅限已有高级或特级凭证。",
                $"B-{key}-{count}-{price:X}-{balance:X}", Amount: (uint)cost, PurchaseTime: replay);
        }
    }

    public static async Task<string> Claim(PlayerInstance player, NtfSyncPlayer sync, string action,
        uint id, string key, DateTimeOffset now)
    {
        var option = Plans(player, action, now).FirstOrDefault(o => o.Id == id && o.Key == key);
        if (option == null) return "该选项已失效或已领取，请刷新后重试。";

        using var change = new OfflineBattlePass.Change(player, id is >= 7435 and <= 7438);
        var delta = new NtfSyncPlayer();
        string result;
        if (id == Tasks)
        {
            var awards = OfflineBattlePass.ClaimTasks(player, delta, option.Requests);
            if (awards.Count == 0) return "没有可领取的任务经验。";
            result = $"已领取 {awards.Sum(row => (long)row![4]!.GetValue<int>())} 通行证经验。";
        }
        else if (id == Levels)
        {
            var awards = await OfflineBattlePass.ClaimLevels(player, delta, change);
            if (awards.Count == 0) return "没有可领取的等级奖励，或背包空间不足。";
            result = $"已领取 {awards.Count} 份等级奖励。";
        }
        else if (option.PurchaseTime is { } time)
        {
            var reply = OfflineSeasonProgress.BuyLevels(player, delta, id, time);
            if (reply["nLevel"] == null) return "当前无法购买等级，请刷新余额和凭证信息。";
            result = $"已扣除 {option.Amount} 本地数据金，通行证提升 {id} 级。";
        }
        else
        {
            var log = OfflineTrainingQuests.Read(player);
            if (log == null) return "训练记录无法读取。";
            log.AlternativeClaims |= 1u << (int)(id - 7435);
            OfflineState.Write(player, OfflineTrainingQuests.Slot, log);
            OfflineActivityQuests.MarkClaimed(player, delta, id);
            var exp = RewardGrant.GetOrCreateAttr(player, 25, 3);
            exp.Val += option.Amount;
            RewardGrant.SyncAttr(player, delta, exp);
            result = $"本地训练已兑换 {option.Amount} 经验。限定任务 {id} 的奖励已领取。";
        }
        if (!change.Save(delta)) return "保存失败，本次未扣款或发奖。";
        sync.MergeFrom(delta);
        return result;
    }
}
