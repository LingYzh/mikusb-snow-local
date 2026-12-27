using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Exploration.ExplorationTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.DarkZone;

internal sealed partial class DarkZoneActions
{
    // The ten legacy rows all use an unattainable placeholder. Only this known table has
    // local milestones. Normal tables and the original client claim keep their own thresholds.
    private const uint LocalMap = 11;
    private sealed record Milestones(History Ledger, uint Points, uint Max, uint Mask, JsonObject[] Rows);
    private static Milestones? ReadMilestones(PlayerInstance player)
    {
        var stage = Find(Dir + "level_common", LocalMap, "LevelID");
        var max = stage.U("PointMax");
        var rewards = Rows(Dir + "gain").Where(row => row.U("LevelID") == LocalMap)
            .OrderBy(row => row.U("ID")).ToArray();
        if (max != 300 || rewards.Length != 10 || rewards.Where((row, i) =>
                row.U("ID") != i + 1 || row.U("Point") != 9_999_999 ||
                row["Reward"] is not JsonArray { Count: 2 } ||
                row["Reward"].Items() is not [[4, 3, 1, 1, 3000], [5, 2, 1, 3, 2]]).Any()) return null;

        History history;
        try
        {
            history = OfflineState.ReadLedger<History>(player, Slot);
        }
        catch (JsonException) { return null; }
        if (history.Maps == null || history.Gains == null || history.Points == null || history.Tasks == null)
            return null;
        var fight = history.Maps.GetValueOrDefault(LocalMap);
        if (fight == null && new Expedition(player).Str(Group, 2) is JsonArray { Count: 11 } legacy &&
            (legacy[0].U() & 65535) == LocalMap) fight = legacy;
        uint points = 0;
        if (fight != null)
        {
            if (fight.Count != 11 || (fight[0].U() & 65535) != LocalMap ||
                !uint.TryParse(fight[7]?.ToString(), out points) ||
                !uint.TryParse(fight[8]?.ToString(), out var current) || current > max || current > points)
                return null;
            var periods = Rows(Dir + "level_time").Where(x => x.U("LevelID") == LocalMap).ToArray();
            if (points > (ulong)max * (uint)periods.Length || !periods.Any(x => x.U("ID") == (fight[0].U() >> 16)))
                return null;
        }
        return new(history, points, max, history.Gains.GetValueOrDefault(LocalMap), rewards);
    }

    internal static string Summary(PlayerInstance player)
    {
        var state = ReadMilestones(player);
        if (state == null) return "暗区进度或配置与本地规则不符，已保留原记录。";
        var claimed = state.Rows.Count(row => (state.Mask & Bit(row.U("ID"))) != 0);
        return $"暗区首图已兑换 {state.Points} 分，已领 {claimed}/10 档。每 30 分一档，满 300 分可领全部。"
            + "只计算实际兑换积分，与原奖励共用领取记录。";
    }

    private static uint Bit(uint id) => 1u << (int)id;

    private static string Key(Milestones state, uint id) => $"D-{LocalMap}-{id}-{state.Points}";

    internal static IEnumerable<(uint Id, string Label, string Detail, string Key)> LocalOptions(PlayerInstance player)
    {
        if (ReadMilestones(player) is not { } state) yield break;
        foreach (var row in state.Rows)
        {
            var id = row.U("ID");
            if ((state.Mask & Bit(id)) != 0) continue;
            var threshold = state.Max * id / (uint)state.Rows.Length;
            var status = state.Points >= threshold ? "可领取" : $"还差 {threshold - state.Points} 分";
            yield return (id, $"第 {id} 档 · {threshold} 分 · {status}",
                $"已兑换 {state.Points} 分。本地奖励为通用银 ×3000、精致强化套件 ×2。", Key(state, id));
        }
    }

    internal static async Task<string> ClaimLocal(PlayerInstance player, NtfSyncPlayer sync, uint id, string key)
    {
        if (id is 0 or > 10 || ReadMilestones(player) is not { } state || key != Key(state, id))
            return "暗区进度已变化，请重新选择。";
        var bit = Bit(id);
        if ((state.Mask & bit) != 0) return "已领取过这一档。";
        if (state.Points < state.Max * id / (uint)state.Rows.Length) return "兑换积分不足。";
        var items = state.Rows[id - 1]["Reward"].Items();
        if (RewardGrant.CashId(GameResourceTemplateId.FromGdpl(items[0])) != 3)
            return "通用银配置有误，已保留奖励。";
        var grant = new Mail();
        foreach (var row in items)
            grant.Attachments.Add(new SimpleItem { G = row[0], D = row[1], P = row[2], L = row[3], Count = row[4] });
        state.Ledger.Gains[LocalMap] = state.Mask | bit;
        var delta = await MailAward.Grant(player, grant, () => OfflineState.Write(player, Slot, state.Ledger), Slot);
        if (delta == null) return "背包空间不足或保存失败，已保留奖励。";
        sync.MergeFrom(delta);
        return $"已领取暗区第 {id} 档，通用银 ×3000、精致强化套件 ×2。";
    }
}
