using System.Text.Json.Nodes;
using System.Runtime.CompilerServices;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Game.Activity;

internal sealed partial class OfflineCalendarEvents
{
    private static readonly ConditionalWeakTable<JsonObject, uint[][]> Plans = new();
    private static readonly ConditionalWeakTable<JsonObject[], HashSet<uint>> ReturnLogins = new();

    private static uint[][] Plan(JsonObject row) => Plans.GetValue(row, static r =>
        r["AchieveId"] is JsonArray stages ? stages.Select(Numbers).ToArray() : []);

    internal static bool IsReturnLoginQuest(uint id) =>
        ReturnLogins.GetValue(Rows("activity/player_return/return_reward"), static rewards =>
            rewards.SelectMany(Plan).SelectMany(stage => stage).Where(OfflineActivityQuests.IsLoginQuest).ToHashSet())
            .Contains(id);

    private static JsonObject? ReturnRow(string table, uint id) =>
        Rows("activity/player_return/" + table).FirstOrDefault(r => Value(r, "ActId") == id);

    private static IEnumerable<uint> Missions(uint id, int opened = int.MaxValue) =>
        ReturnRow("return_reward", id) is { } row
            ? Plan(row).Take(opened).SelectMany(stage => stage) : [];

    private bool ActiveReturn(uint id, long now)
    {
        if (id == 0 || id != Read(0, 15) || ReturnRow("return", id) is not { } rule) return false;
        var first = Read(Activity, id * 10 + 3);
        var duration = (long)Value(rule, "ActiveDay") + Read(Activity, id * 10 + 7);
        return first > 0 && now >= first && now - first < duration * 86400;
    }

    private void RefreshReturn(uint today, uint previous, long now)
    {
        var id = Read(0, 15);
        if (!ActiveReturn(id, now))
        {
            if (previous == 0 || previous >= today || now is <= 0 or > uint.MaxValue) return;
            var latest = Rows("activity/activities").Where(r => ScriptRequest.Text(r["Class"]) == "player_return" &&
                OfflineActivityState.Timestamp(ScriptRequest.Text(r["StartTime"]) ?? "") is > 0 and var start && start <= now)
                .MaxBy(r => Value(r, "Id"));
            var next = Value(latest, "Id");
            if (next == 0 || next <= id || ReturnRow("return", next) is not { } rule ||
                ReturnRow("return_reward", next) == null) return;
            var lastActivation = Read(0, 16);
            var days = Value(rule, lastActivation == 0 && id == 0 ? "FirstOfflineDay" : "OfflineDay");
            if (days == 0 || today - previous < days ||
                lastActivation > 0 && now - lastActivation < Value(rule, "IntervalDay") * 86400L ||
                latest?["Condition"] is not JsonArray conditions || !conditions.OfType<JsonArray>().Any(group =>
                    group.Count > 0 && group.All(c => Numbers(c) is [1, var level] && player.Data.Level >= level))) return;
            // Never reuse a season with claim markers even if the global pointer is missing.
            if (Read(Activity, next * 10 + 3) != 0 || Read(Activity, next * 10 + 6) != 0 ||
                Missions(next).Any(q => (OfflineActivityQuests.ReadProgress(player, q) & 1) != 0)) return;
            id = next;
            Set(0, 15, id);
            Set(0, 16, (uint)now);
            Set(Activity, id * 10 + 3, (uint)now);
            Set(Activity, id * 10 + 5, player.Data.Level);
            // The legacy login tracker updated all type-11 rows before a campaign began.
            foreach (var quest in Missions(id).Where(OfflineActivityQuests.IsLoginQuest))
                Set(OfflineActivityQuests.QuestGroup, quest, 0);
        }
        var sign = Read(Activity, id * 10 + 4);
        var limit = Rows("activity/player_return/return_sign").Count(r => Value(r, "ActId") == id);
        if ((sign & 255) < limit && previous < today)
        {
            sign++;
            Set(Activity, id * 10 + 4, sign);
            foreach (var quest in Missions(id).Where(OfflineActivityQuests.IsLoginQuest))
                OfflineActivityQuests.RecordGameResult(player, sync, quest, sign & 255);
            UpdateReturnGoals(id);
        }
    }

    internal static bool RecordReturnEvent(PlayerInstance player, NtfSyncPlayer? sync, uint type, uint key, uint count)
    {
        var id = player.Data.Attrs.FirstOrDefault(a => a.Gid == 0 && a.Sid == 15)?.Val ?? 0;
        if (id == 0 || type is 11 or 62 || count == 0) return false;
        var calendar = new OfflineCalendarEvents(player, sync);
        if (!calendar.ActiveReturn(id, DateTimeOffset.UtcNow.ToUnixTimeSeconds())) return false;
        var result = false;
        foreach (var quest in Missions(id))
        {
            if (OfflineActivityQuests.QuestType(quest) != type) continue;
            var keys = OfflineActivityQuests.Parameters(quest);
            // 146 counts full-attendance days (the parameter is a threshold). Purge section
            // 3 counts new objectives in both sections. Spine nodes are an absolute snapshot.
            if (keys.Length == 0 || keys.Contains(key) || type == 146 || type == 113 && keys.Contains(3u))
                result |= OfflineActivityQuests.RecordGameResult(player, sync, quest, count, add: type != 50);
        }
        if (result) calendar.UpdateReturnGoals(id);
        return result;
    }

    private void UpdateReturnGoals(uint id)
    {
        // The first group is a total of the seven chapter goals. Resolve leaves first.
        foreach (var quest in Missions(id).Reverse())
        {
            if (OfflineActivityQuests.QuestType(quest) != 62) continue;
            var completed = OfflineActivityQuests.Parameters(quest).Count(child => OfflineActivityQuests.IsFinished(player, child));
            OfflineActivityQuests.RecordGameResult(player, sync, quest, (uint)completed);
        }
    }

    internal async Task<JsonObject?> ClaimReturn(JsonObject request, long now, ActivityReceipt? receipt = null)
    {
        var id = Value(request, "nId");
        if (sync == null || !ActiveReturn(id, now) || ReturnRow("return_reward", id) is not { } rule) return null;
        var type = Value(request, "nType");
        var rewards = new List<uint[]>();
        switch (type)
        {
            case 1:
                if (Read(Activity, id * 10 + 6) != 0 || rule["FirstReward"] is not JsonArray { Count: > 0 } first)
                    return null;
                rewards.AddRange(first.Select(Numbers));
                Set(Activity, id * 10 + 6, 1);
                break;
            case 2:
                var sign = Read(Activity, id * 10 + 4);
                var day = ((sign >> 8) & 255) + 1;
                if (day > (sign & 255)) return null;
                var entry = Rows("activity/player_return/return_sign").FirstOrDefault(r =>
                    Value(r, "ActId") == id && Value(r, "DayId") == day);
                if (entry?["SignReward"] is not JsonArray { Count: > 0 } daily) return null;
                rewards.AddRange(daily.Select(Numbers));
                Set(Activity, id * 10 + 4, sign + 256);
                break;
            case 3:
                var quick = request["bQuick"] is JsonValue value && value.TryGetValue<bool>(out var all) && all;
                var target = Value(request, "missionId");
                var stage = 1 + (int)((now - Read(Activity, id * 10 + 3) + 86399) / 86400);
                UpdateReturnGoals(id);
                rewards.AddRange(OfflineActivityQuests.PrepareQuests(player, sync,
                    Missions(id, stage).Where(quest => quick || quest == target)));
                if (rewards.Count == 0) return null;
                break;
            default:
                return null;
        }
        if (receipt == null)
            await RewardGrant.GrantManyAsync(player, sync, rewards);
        else if (!await receipt.Commit(id, type, rewards))
            return null;
        return new JsonObject
        {
            ["nId"] = id, ["nType"] = type, ["bShowReward"] = true, ["tbRewards"] = RewardGrant.ToAwardArray(rewards)
        };
    }
}
