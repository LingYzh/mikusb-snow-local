using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Activity;

internal static class OfflineSeasonProgress
{
    // Activity quest type 5 matches all four GDPL fields. Matching a single component
    // here would count any material from the same genre as the season currency.
    private static class Costs
    {
        internal static readonly ILookup<ulong, uint> ByTemplate = OfflineBattlePass.TaskIds
            .Where(id => OfflineActivityQuests.QuestType(id) == 5 && OfflineActivityQuests.Parameters(id).Length == 4)
            .ToLookup(id => GameResourceTemplateId.FromGdpl(OfflineActivityQuests.Parameters(id)));
    }

    internal static void RecordItemSpent(PlayerInstance player, NtfSyncPlayer sync, ulong template, uint count)
    {
        if (count == 0 || GameData.BattlePassTimeData.Count == 0 || !Costs.ByTemplate.Contains(template)) return;
        OfflineBattlePass.Refresh(player, sync, OfflineActivityState.SignDayNow());
        foreach (var id in Costs.ByTemplate[template])
            OfflineActivityQuests.RecordGameResult(player, sync, id, count, add: true);
    }

    internal static void RecordDlcClear(PlayerInstance player, NtfSyncPlayer sync, uint chapter, uint count)
    {
        // Param 12 describes a repeatable DLC stage. The jump target identifies
        // which chapter counts: a season can contain more than one repeat chapter.
        if (chapter == 0 || count == 0 || GameData.BattlePassTimeData.Count == 0 ||
            OfflineBattlePass.Current is not { } pass) return;
        OfflineBattlePass.Refresh(player, sync, OfflineActivityState.SignDayNow());
        foreach (var task in pass.Normal)
        {
            if (OfflineActivityQuests.QuestType(task) != 60 || OfflineActivityQuests.Parameters(task) is not [12] ||
                LocalTables.Numbers(ExplorationTables.Find("achievement/activity_quest", task)?["tbParam"])
                    is not [var target] || target != chapter) continue;
            OfflineActivityQuests.RecordGameResult(player, sync, task, count, add: true);
        }
    }

    internal static void RecordDefendWave(PlayerInstance player, NtfSyncPlayer sync, uint activity, uint wave)
    {
        if (wave == 0 || GameData.BattlePassTimeData.Count == 0 || OfflineBattlePass.Current is not { } pass ||
            ExplorationTables.Find("challenge/defend/defend_act", activity) is not { } defense) return;
        OfflineBattlePass.Refresh(player, sync, OfflineActivityState.SignDayNow());
        // Match the original windows even on offline replay. Defend 51 and 52
        // share the same DLC, but only 52 overlaps the three pass objectives.
        var start = Time(defense["StartTime"]);
        var end = Time(defense["EndTime"]);
        foreach (var task in pass.Normal)
        {
            if (OfflineActivityQuests.QuestType(task) != 73 ||
                ExplorationTables.Find("achievement/activity_quest", task) is not { } rule ||
                !(Time(rule["StartTime"]) < end && Time(rule["EndTime"]) > start)) continue;
            // The client already subtracts the unfinished wave from a loss.
            OfflineActivityQuests.RecordGameResult(player, sync, task, wave);
        }

        static DateTime? Time(JsonNode? value) => OfflineActivityState.ParseTime(ExplorationTables.TimeText(value));
    }

    internal static JsonObject BuyLevels(PlayerInstance player, NtfSyncPlayer sync, uint levels, DateTimeOffset instant)
    {
        var pass = OfflineBattlePass.Current;
        if (pass == null || pass.ExpStep == 0 || levels == 0 || !GameData.BattlePassLevels.TryGetValue(pass.Id, out var tiers) ||
            tiers.Count == 0 || Read(1) != pass.Id || Read(2) is not (1 or 2))
            return LocalTables.Error("tip.BattlePass_NotGet_BP");
        var xp = Read(3);
        if ((ulong)(xp / pass.ExpStep) + levels > tiers.Last().Key || (ulong)xp + (ulong)levels * pass.ExpStep > uint.MaxValue)
            return LocalTables.Error("tip.BattlePass_Level_Max");
        if (LevelPrice(instant) is not [var cash, var price] || cash == 0 || price == 0 ||
            (ulong)price * levels > uint.MaxValue) return LocalTables.Error("tip.BattlePass_Level_Error");
        if (!RewardGrant.TryConsumeCash(player, sync, cash, price * levels)) return LocalTables.Error("tip.cash_not_enough");
        var exp = RewardGrant.GetOrCreateAttr(player, 25, 3);
        exp.Val = xp + levels * pass.ExpStep;
        RewardGrant.SyncAttr(player, sync, exp);
        return new JsonObject { ["nLevel"] = levels, ["nExp"] = exp.Val };

        uint Read(uint sid) => player.Data.Attrs.FirstOrDefault(a => a.Gid == 25 && a.Sid == sid)?.Val ?? 0;
    }

    internal static uint[] LevelPrice(DateTimeOffset instant)
    {
        if (OfflineBattlePass.Current is not { } pass) return [];
        var now = instant.ToOffset(TimeSpan.FromHours(8)).DateTime;
        var period = LocalTables.Rows("battlepass/timelist").FirstOrDefault(r =>
            LocalTables.Value(r, "ID") == pass.Id && ScriptRequest.Text(r["StartTime"]) == pass.StartTime &&
            OfflineActivityState.ParseTime(ScriptRequest.Text(r["BuyStartTime"]) ?? "") <= now &&
            OfflineActivityState.ParseTime(ScriptRequest.Text(r["BuyEndTime"]) ?? "") > now);
        return LocalTables.Numbers(period?["Money"]);
    }
}
