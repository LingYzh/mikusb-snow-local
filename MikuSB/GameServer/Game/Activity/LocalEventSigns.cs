using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Game.Activity;

public static partial class LocalEventRewards
{
    private sealed class Gap
    {
        public uint Through { get; set; }
        public uint Missed { get; set; }
        public uint Used { get; set; }
    }

    private static uint MonthStart(uint day) =>
        day - (uint)DateTimeOffset.FromUnixTimeSeconds(day * 86400L).Day + 1;

    private static JsonObject? SignRule(uint id) =>
        OfflineActivityState.IsPublished(id) ? Rows("activity/activities").FirstOrDefault(row =>
            Value(row, "Id") == id && ScriptRequest.Text(row["Class"]) == "signin_monthly" &&
            (row["CashID"] == null || row["CashID"] is JsonArray { Count: 0 } || ScriptRequest.Text(row["CashID"]) == ""))
        : null;

    // A recorded gap between two successful ordinary claims is evidence of missed
    // days. Neither the extended activity start date nor an undated old save is.
    internal static void TrackMissedSigns(PlayerInstance player, uint id, uint previous, uint today)
    {
        if (previous == 0 || previous >= today || today - previous <= 1 ||
            !OfflineSignRewards.Activities.TryGetValue(id, out var shortSign) ||
            SignRule(id) == null || ReadLedger(player) is not { } ledger) return;
        var floor = shortSign ? 0 : MonthStart(today);
        if (previous < floor) return;
        var gap = ledger.Signs.GetValueOrDefault(id);
        if (gap == null || gap.Through < floor) ledger.Signs[id] = gap = new Gap();
        if (gap.Through > previous) return;
        gap.Through = today;
        gap.Missed = (uint)Math.Min(31UL, (ulong)gap.Missed + today - previous - 1);
        OfflineState.Write(player, Slot, ledger);
    }

    private static IEnumerable<Offer> Signs(PlayerInstance player, Ledger ledger, uint today, uint? selected)
    {
        foreach (var (id, gap) in ledger.Signs.OrderBy(x => x.Key))
        {
            if (selected != null && selected != id || gap == null || gap.Missed is 0 or > 31 || gap.Through == 0 || gap.Through > today ||
                !OfflineSignRewards.Activities.TryGetValue(id, out var shortSign) ||
                !shortSign && gap.Through < MonthStart(today) || SignRule(id) is not { } rule) continue;
            var tag = player.Data.Attrs.FirstOrDefault(a => a.Gid == OfflineActivityState.GroupId && a.Sid == id * 10 + 3);
            if (tag == null || tag.Val is 0 or >= 31) continue;
            var next = tag.Val + 1;
            if (!shortSign && next > today - MonthStart(today) + 1) continue;
            var rewards = OfflineSignRewards.Get(id, next, shortSign);
            if (rewards.Count == 0) continue;
            var reason = gap.Used >= today ? "今日已补签" :
                Read(player, 10009, id) != today || Read(player, 50, id * 10 + 4) != 2 ? "先领取今日签到" :
                !CanReceive(player, rewards) ? "请检查背包空间和奖励配置" : null;
            var title = ScriptRequest.Text(rule["TitleDes"])?.Split('.').Last();
            var name = Rows("language/activity").FirstOrDefault(r => ScriptRequest.Text(r["Key"]) == title);
            var label = ScriptRequest.Text(name?["zh_CN"]) ?? $"签到 {id}";
            var owned = rewards.Any(row => Owned(player, row)) ? "，已拥有的角色或外观不重复发放" : "";
            var key = $"sign_{today}_{id}_{next}_{gap.Missed}_{(reason == null ? 1 : 0)}{(owned.Length == 0 ? "" : "_owned")}";
            yield return new(id, $"{label} · 第 {next} 天", $"{reason ?? "可补签"} · 已漏 {gap.Missed} 天，每期每天免费一次{owned}",
                key, reason != null ? null : async sync =>
                {
                    tag.Val = next;
                    gap.Missed--;
                    gap.Used = today;
                    var committed = false;
                    try
                    {
                        committed = await Grant(player, sync, ledger, id, next, rewards);
                        if (!committed) return null;
                        RewardGrant.SyncAttr(player, sync, tag);
                        return $"已补签{label}第 {next} 天，未扣除货币{owned}。";
                    }
                    finally
                    {
                        if (!committed) tag.Val = next - 1;
                    }
                });
        }
    }

    private static bool CanReceive(PlayerInstance player, IReadOnlyList<IReadOnlyList<uint>> rewards)
    {
        var space = new OnlineRewards.ClaimSpace(new OnlineState(player, null));
        foreach (var item in rewards)
        {
            if (item is not [var type, var detail, var part, var level, > 0]) return false;
            var valid = type switch
            {
                1 => GameData.CardData.Values.Any(x => x.Genre == type && x.Detail == detail && x.Particular == part &&
                    x.Level == level) && player.CharacterManager.GetCharacter(GameResourceTemplateId.FromGdpl(item)) is not { Expiration: > 0 },
                7 => GameData.CardSkinData.Values.Any(x => x.Genre == type && x.Detail == detail &&
                    x.Particular == part && x.Level == level),
                10 or 15 => GameData.ProfileData.Values.Any(x => x.Genre == type && x.Detail == detail &&
                    x.Particular == part && x.Level == level),
                _ => space.TryReserve(item.ToArray())
            };
            if (!valid) return false;
        }
        return true;
    }
}
