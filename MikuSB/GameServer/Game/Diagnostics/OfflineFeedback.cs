using System.Text.Json;
using System.Text.Json.Serialization;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server.CallGS.Handlers.Community;

namespace MikuSB.GameServer.Game.Diagnostics;

// Independent of third-party surveys. Persist only counters and the local calendar day.
// A read mark refers to the count shown in the picker. New reports remain unread.
internal static class OfflineFeedback
{
    internal const uint Slot = 405;
    private static readonly string[] Answers = ["运行流畅", "卡顿或闪退", "结算或领奖异常", "界面或操作不便"];
    // Both profile and chat use ui.TxtChat.Report01..04 in the client.
    private static readonly string[] Reasons = ["发广告", "政治敏感", "低俗色情", "恶意辱骂"];

    private sealed class Ledger
    {
        [JsonRequired] public uint Day { get; set; }
        [JsonRequired] public uint Last { get; set; }
        [JsonRequired] public uint[] Totals { get; set; } = new uint[4];
        [JsonRequired] public uint[] Seen { get; set; } = new uint[8];
    }

    private sealed record State(Ledger Book, uint Today, uint[] Counts)
    {
        public uint Unread(int i) => Counts[i] - Math.Min(Counts[i], Book.Seen[i]);
    }

    private static State? Read(PlayerInstance player, DateTimeOffset now, bool reports)
    {
        try
        {
            var ledger = OfflineState.ReadLedger<Ledger>(player, Slot);
            var today = OfflineActivityState.SignDay(now.ToUnixTimeSeconds());
            if (today == 0 || ledger.Last > 4 || (ledger.Last == 0) != (ledger.Day == 0) ||
                ledger.Totals is not { Length: 4 } || ledger.Seen is not { Length: 8 }) return null;
            if (!reports) return new(ledger, today, []);
            var counts = OfflineState.ReadLedger<CommunityActions.LocalCounts>(player, CommunityActions.Slot);
            if (counts.ReportReasons is not { Length: 4 } || counts.ProfileReasons is not { Length: 4 }) return null;
            return new(ledger, today, [..counts.ProfileReasons, ..counts.ReportReasons]);
        }
        catch (JsonException) { return null; }
    }

    private const string Invalid = "本地记录无法读取，已保留原数据。";
    internal static string Summary(PlayerInstance player, string method, DateTimeOffset now)
    {
        if (Read(player, now, method == "inbox") is not { } s) return Invalid;
        if (method == "survey")
        {
            var status = s.Book.Day > s.Today ? "请核对本机日期。" : s.Book.Day == s.Today
                ? $"今日已记录「{Answers[s.Book.Last - 1]}」。" : "今天的单机体验怎么样？每天可选一项。";
            return status + "\n" + string.Join("  ·  ", Answers.Select((name, i) => $"{name} {s.Book.Totals[i]}"))
                + "\n只在本机汇总，不提交官方问卷，不影响奖励。";
        }
        return $"资料与聊天反馈共 {s.Counts.Sum(x => (long)x)} 次，未读 {Enumerable.Range(0, 8).Sum(i => (long)s.Unread(i))} 次。"
            + "选择一个类别可标记已读。只保留本机计数，不提交平台审核。";
    }

    private static string Key(State state, string method, uint id) => method == "survey"
        ? $"Q-{state.Today}-{id}" : $"R-{id}-{state.Counts[id - 1]}-{state.Book.Seen[id - 1]}";

    internal static IEnumerable<(uint Id, string Label, string Detail, string Key)> Options(
        PlayerInstance player, string method, DateTimeOffset now)
    {
        if (Read(player, now, method == "inbox") is not { } s) yield break;
        if (method == "survey" && s.Today > s.Book.Day)
        {
            for (uint id = 1; id <= Answers.Length; id++)
                yield return (id, Answers[id - 1], $"今天的单机体验怎么样？此选项累计 {s.Book.Totals[id - 1]} 次。每天只能记录一次。",
                    Key(s, method, id));
        }
        if (method != "inbox") yield break;
        for (var i = 0; i < s.Counts.Length; i++)
        {
            if (s.Counts[i] == 0) continue;
            var id = (uint)i + 1;
            var status = s.Unread(i) > 0 ? $"未读 {s.Unread(i)} 次，执行后标记为已读" : "已全部读过";
            yield return (id, $"{(i < 4 ? "资料" : "聊天")} · {Reasons[i % 4]}", $"共 {s.Counts[i]} 次。{status}。", Key(s, method, id));
        }
    }

    internal static string Apply(PlayerInstance player, string method, uint id, string key, DateTimeOffset now)
    {
        const string stale = "记录已变化，请刷新后重新选择。";
        if (Read(player, now, method == "inbox") is not { } s) return Invalid;
        if (id == 0 || id > (method == "survey" ? 4 : s.Counts.Length) || key != Key(s, method, id)) return stale;
        var i = (int)id - 1;
        string result;
        if (method == "survey")
        {
            if (s.Today <= s.Book.Day) return "当天已经记录过体验，请下次再来。";
            if (s.Book.Totals[i] == uint.MaxValue) return "该项计数已满。";
            s.Book.Day = s.Today;
            s.Book.Last = id;
            s.Book.Totals[i]++;
            result = $"已在本机记录「{Answers[i]}」。";
        }
        else
        {
            if (s.Unread(i) == 0) return "此类别已全部读过。";
            result = $"已将 {s.Unread(i)} 条本地反馈标记为已读。";
            s.Book.Seen[i] = s.Counts[i];
        }

        return CommunityStore.Write(player, Slot, s.Book) ? result : "未能保存本地记录，请稍后重试。";
    }
}
