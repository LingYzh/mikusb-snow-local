using MikuSB.Configuration;
using MikuSB.Enums.Player;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Diagnostics;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server;
using MikuSB.GameServer.Server.CallGS.Handlers.DarkZone;
using MikuSB.Internationalization;
using MikuSB.Proto;

namespace MikuSB.GameServer.Command.Commands;

// Only the local launcher can confirm a purchase through a console command.
public interface ISoloSender : ICommandSender
{
    bool Confirmed { get; }
}

[CommandInfo("solo", "Game.Command.Solo.Desc", "Game.Command.Solo.Usage", [], [PermEnum.Admin, PermEnum.Support])]
public sealed class CommandSolo : ICommands
{
    public static Task<LocalReply> QueryAsync(string method, int uid) =>
        Process(Listener.GetActiveConnection(uid), uid, method);

    [CommandDefault]
    public async ValueTask Run(CommandArg arg)
    {
        if (arg.Sender.GetSender() != (int)ServerEnum.Console)
        {
            await arg.SendMsg("请在本地启动器的「单机玩法」中操作。");
            return;
        }
        if (arg.RawArg.Count(c => c == '@') != 1 || arg.TargetUid <= 0)
        {
            await arg.SendMsg("请先选择一位在线玩家。");
            return;
        }
        LocalReply reply;
        if (arg.Args is [var topic])
            reply = await Process(arg.Target, arg.TargetUid, topic);
        else if (arg.Args is [var action, var n, var key] && uint.TryParse(n, out var id) && ValidKey(key))
            reply = await Process(arg.Target, arg.TargetUid, action, id, key, arg.Sender is ISoloSender { Confirmed: true });
        else
        {
            await arg.SendMsg(I18NManager.Translate("Game.Command.Solo.Usage"));
            return;
        }
        var message = reply.Text;
        if (reply.Choices is { Length: > 0 } entries)
            message += "\n" + string.Join("\n", entries.Select(c => $"{c.Label}  ·  {c.Detail}"));
        await arg.SendMsg(message.Trim());
    }

    private static bool ValidKey(string key) => key.Length is > 0 and <= 80 &&
        key.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    internal static async Task<LocalReply> Process(Connection? connection, int uid, string method, uint? id = null,
        string key = "", bool confirmed = false, DateTimeOffset? instant = null)
    {
        if (uid <= 0 || connection == null) return new(false, "玩家已离线，请重新选择。");
        if (method is not ("pass" or "resign" or "wish" or "board" or "welcome" or "records" or "boss" or "dark" or "survey" or "inbox"))
            return new(false, I18NManager.Translate("Game.Command.Solo.Usage"));
        if (method == "pass" && id is 1 or 5 or 10 && !confirmed)
            return new(false, "请在单机玩法中确认购买等级和实际消耗。");
        if (!await connection.PlayerActions.WaitAsync(TimeSpan.FromSeconds(3)))
            return new(false, "玩家正在处理其他操作，请稍后再试。");
        try
        {
            if (CommunityLogin.Active(connection) is not { } player || player.Uid != uid)
                return new(false, "连接已变化，请重新选择玩家。");
            var sync = new NtfSyncPlayer();
            var reply = await InPlayerQueue(player, method, instant ?? DateTimeOffset.UtcNow, sync, id, key, confirmed);
            if (sync.CalculateSize() > 0 && CommunityLogin.Active(connection) == player)
                await connection.SendPacket(CmdIds.NtfSyncAttr, sync);
            return reply;
        }
        finally { connection.PlayerActions.Release(); }
    }

    // Connection.HandlePacket and the launcher already take PlayerActions. Do not take it twice.
    internal static async Task<LocalReply> InPlayerQueue(PlayerInstance player, string method,
        DateTimeOffset now, NtfSyncPlayer sync, uint? id = null, string key = "", bool confirmed = false)
    {
        if (method == "pass" && id is 1 or 5 or 10 && !confirmed)
            return new(false, "请在单机玩法中确认购买等级和实际消耗。");
        var owner = $"{player.Uid:X}_";
        if (id is not { } selected)
        {
            var options = Choices(player, method, now).Select(c => new LocalSoloChoice(c.Id, c.Label, c.Detail, owner + c.Key)).ToArray();
            var summary = method switch
            {
                "pass" => LocalPassRewards.Summary(player, now),
                "dark" => DarkZoneActions.Summary(player),
                "records" => LocalRecordRewards.Summary(player, now),
                "survey" or "inbox" => OfflineFeedback.Summary(player, method, now),
                "boss" => "只记录本地挑战和个人任务。请在游戏内确认发起挑战。",
                "resign" => "每期每天可免费补签一次。按两次实际签到之间的漏签天数计算。",
                "wish" => "满足日常条件后可推进一次星愿，剧情奖励仍在游戏内领取。",
                "board" => "按当前棋盘任务进度领取，与游戏内任务共用记录。",
                _ => "本地欢迎礼每个角色可领取一次。"
            };
            if (options.Length == 0) summary += "\n暂无可操作的项目。";
            return new(true, summary, Choices: options);
        }

        // Rebuild from live data in the same player queue as game packets. Each provider
        // compares the key before consuming money, setting a flag or granting anything.
        if (!ValidKey(key) || !key.StartsWith(owner, StringComparison.Ordinal) || key.Length == owner.Length)
            return new(false, "项目与玩家不匹配，请重新选择。");
        key = key[owner.Length..];
        var text = method switch
        {
            "pass" => await LocalPassRewards.Claim(player, sync, method, selected, key, now),
            "boss" => await LocalBossRewards.Claim(player, sync, method, selected, key, now),
            "records" when selected == 1 => await LocalEventRewards.Claim(player, sync, "welcome", selected, key, now),
            "records" => await LocalRecordRewards.Claim(player, sync, method, selected, key, now),
            "dark" => await DarkZoneActions.ClaimLocal(player, sync, selected, key),
            "survey" or "inbox" => OfflineFeedback.Apply(player, method, selected, key, now),
            _ => await LocalEventRewards.Claim(player, sync, method, selected, key, now)
        };
        return new(true, text);
    }

    private static IEnumerable<(uint Id, string Label, string Detail, string Key)> Choices(
        PlayerInstance player, string method, DateTimeOffset now) => method switch
    {
        "pass" => LocalPassRewards.Options(player, method, now),
        "boss" => LocalBossRewards.Options(player, method, now),
        "dark" => DarkZoneActions.LocalOptions(player),
        "records" => LocalEventRewards.Options(player, "welcome", now).Concat(LocalRecordRewards.Options(player, method, now)),
        "survey" or "inbox" => OfflineFeedback.Options(player, method, now),
        _ => LocalEventRewards.Options(player, method, now)
    };
}
