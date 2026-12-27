using MikuSB.Configuration;
using MikuSB.Data;
using MikuSB.Database;
using MikuSB.Enums.Player;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.House;
using MikuSB.Internationalization;
using MikuSB.Proto;
using Meals = MikuSB.GameServer.Server.CallGS.Handlers.Daily.VigourSupply_CheckRefresh;

namespace MikuSB.GameServer.Command.Commands;

/// <summary>Alternative entry for the two menus hidden in this desktop release.</summary>
[CommandInfo("reward", "Game.Command.Reward.Desc", "Game.Command.Reward.Usage", [], [PermEnum.Admin, PermEnum.Support])]
public sealed class CommandReward : ICommands
{
    [CommandDefault]
    public async ValueTask Run(CommandArg arg) => await Execute(arg, null);

    internal static async Task Execute(CommandArg arg, DateTimeOffset? instant)
    {
        if (arg.Sender.GetSender() != (int)ServerEnum.Console)
        {
            await arg.SendMsg("请在本机启动器的「本地领奖」中操作。");
            return;
        }
        if (arg.RawArg.Count(c => c == '@') > 1)
        {
            await arg.SendMsg("本地领奖一次只能选择一位在线玩家。");
            return;
        }
        if (arg.Target is not { } connection || arg.TargetUid <= 0)
        {
            await arg.SendMsg("请先选择在线玩家。");
            return;
        }
        var method = arg.Args.FirstOrDefault();
        var options = method == "meal" ? LocalRewardOptions.Meals : LocalRewardOptions.Areas;
        var choice = options.FirstOrDefault(x => x.Id == arg.GetInt(1));
        if (!(arg.Args is ["status"] || arg.Args is ["meal" or "house", _] && choice.Id != 0))
        {
            await arg.SendMsg(I18NManager.Translate("Game.Command.Reward.Usage"));
            return;
        }
        if (!await connection.PlayerActions.WaitAsync(TimeSpan.FromSeconds(3)))
        {
            await arg.SendMsg("玩家正在处理其他操作，请稍后重试。");
            return;
        }
        string result;
        try
        {
            var player = CommunityLogin.Active(connection);
            var now = instant ?? DateTimeOffset.UtcNow;
            if (player == null || player.Uid != arg.TargetUid)
                result = "玩家连接已变化，请重新选择在线玩家。";
            else if (method == "status")
                result = Status(player, now);
            else
            {
                var sync = new NtfSyncPlayer();
                result = method == "meal" ? Meal(player, sync, choice, now)
                    : await House(player, sync, choice);
                // The launcher owns the feedback. Never invoke an unrelated in-game dialog.
                if (sync.CalculateSize() > 0 && CommunityLogin.Active(connection) == player)
                    await connection.SendPacket(CmdIds.NtfSyncAttr, sync);
            }
        }
        finally { connection.PlayerActions.Release(); }
        await arg.SendMsg(result);
    }

    private static string Status(PlayerInstance player, DateTimeOffset now)
    {
        var lines = new List<string> { "体力补给  ·  北京时间" };
        foreach (var (id, label) in LocalRewardOptions.Meals)
        {
            if (!GameData.VigourMeals.TryGetValue(id, out var meal)) continue;
            lines.Add($"{label}  {meal.Start:HH:mm}–{meal.End:HH:mm}  {MealLabel(Meals.Inspect(player, id, now))}");
        }
        lines.Add("\n基地总览");
        foreach (var group in LocalRewardOptions.Areas.Chunk(3))
            lines.Add(string.Join("     ", group.Select(x => $"{x.Label}  {HouseLabel(player, x.Id)}")));
        return string.Join('\n', lines);
    }

    internal static string MealLabel(Meals.MealState value) => value switch
    {
        Meals.MealState.Available => "可领取",
        Meals.MealState.Claimed => "已领取",
        Meals.MealState.Early => "未到时间",
        Meals.MealState.Closed => "已截止",
        Meals.MealState.Full => "体力空间不足",
        _ => "暂无配置"
    };

    internal static string Meal(PlayerInstance player, NtfSyncPlayer sync, (uint Id, string Label) choice, DateTimeOffset now)
    {
        var state = Meals.Inspect(player, choice.Id, now);
        if (state != Meals.MealState.Available) return $"{choice.Label}  {MealLabel(state)}";
        var time = (uint)now.ToUnixTimeSeconds();
        player.RefreshVigor(time);
        var rewards = Meals.Refresh(player, sync, choice.Id, now, out var changed);
        player.RefreshVigor(time);
        player.SyncVigor(sync);
        if (changed) DatabaseHelper.SaveDatabaseType(player.Data);
        return rewards is [4, var amount] ? $"{choice.Label}领取成功，体力 +{amount}。"
            : $"{choice.Label}  {MealLabel(Meals.Inspect(player, choice.Id, now))}";
    }

    internal static string HouseLabel(PlayerInstance player, uint area) =>
        HouseQuestRewards.Overview(player, area, out _) switch
        {
            HouseQuestRewards.OverviewState.Claimed => "已领取",
            HouseQuestRewards.OverviewState.Locked => "未完成",
            HouseQuestRewards.OverviewState.Ready => "可领取",
            HouseQuestRewards.OverviewState.Full => "余额空间不足",
            _ => "暂无配置"
        };

    internal static async Task<string> House(PlayerInstance player, NtfSyncPlayer sync, (uint Id, string Label) choice)
    {
        if (HouseQuestRewards.Overview(player, choice.Id, out var quest) != HouseQuestRewards.OverviewState.Ready ||
            await OfflineActivityQuests.ClaimQuest(player, sync, quest) is not { Count: > 0 } rewards)
            return $"{choice.Label}  {HouseLabel(player, choice.Id)}";
        RewardGrant.Save(player);
        return $"{choice.Label}奖励已领取，合计 {rewards.Sum(row => row.Length < 5 ? 1L : Math.Max(1L, row[4]))} 件。";
    }
}
