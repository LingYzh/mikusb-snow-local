using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Festival;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Exploration.ExplorationTables;

namespace MikuSB.GameServer.Game.Exploration;

internal static class ExplorationMissions
{
    private static readonly (uint Group, string File)[] Files =
        [(14, "dlc/dlc_mission"), (133, "dlc/vircapture/vircapture_mission")];
    private static readonly ExplorationCache<ILookup<(uint Type, uint Key), (uint Group, JsonObject Row)>> Events = new(() =>
        Files.SelectMany(f => Rows(f.File).SelectMany(row =>
        {
            var ids = row["Param"].Numbers();
            if (ids.Length == 0) ids = [0];
            return ids.Select(id => (Group: f.Group, Row: row, Key: id));
        })).ToLookup(x => (x.Row.U("Type"), x.Key), x => (x.Group, x.Row)));

    private sealed class Calendar
    {
        public uint Day { get; set; }
        public uint Trial { get; set; }
    }
    private static readonly ExplorationCache<(uint Group, JsonObject Row)[]> Periodic = new(() => Files
        .SelectMany(x => Rows(x.File).Where(r => r.U("RefreshRule") != 0).Select(r => (x.Group, r))).ToArray());

    internal static void Refresh(Expedition e)
    {
        var previous = OfflineState.Read<Calendar>(e.Player, 204);
        var today = OfflineActivityState.SignDayNow();
        var trial = e.Get(128, 6);
        if (previous.Day == today && previous.Trial == trial) return;
        bool newDay = previous.Day != 0 && today > previous.Day;
        bool newTrial = previous.Trial != 0 && trial != 0 && previous.Trial != trial;
        if (newDay)
        {
            e.Set(128, 8, 0);
            for (uint i = 13; i <= 15; i++) e.Set(128, i, 0);
            e.Set(161, 1002, 0);
        }
        if (newTrial)
        {
            e.Set(128, 7, 0);
            e.Str(57, 2, new JsonArray());
            OfflineState.Clear(e.Player, 203);
            OfflineState.Clear(e.Player, 203 + SettlementReceipt.Offset);
        }
        foreach (var (group, row) in Periodic.Value)
        {
            var reset = row.U("RefreshRule") switch
            {
                1 => newDay,
                2 => newDay && (previous.Day + 3) / 7 < (today + 3) / 7,
                3 => newTrial,
                4 => newDay && row["ResetDay"].Numbers().Any(d =>
                    d is >= 1 and <= 7 && (today + 4 - d + 7) % 7 < today - previous.Day),
                _ => false
            };
            if (reset) e.Set(group, row.U("MissionID"), 0);
        }
        if (newDay || previous.Day == 0) Record(e, 11, 1, maximum: previous.Day == 0);
        OfflineState.Write(e.Player, 204, new Calendar { Day = today, Trial = trial });
    }

    internal static void Buildings(Expedition e, uint map, JsonObject[] buildings)
    {
        foreach (var (group, row) in Events.Value[(312, map)])
        {
            if (row["Param"].Numbers() is not [var areaMap, var area, var required] || areaMap != map) continue;
            var count = buildings.Count(x => x.U("Area") == area && e.Get(161, 10001 + x.U("ID") * 30) >= required);
            var id = row.U("MissionID");
            if ((e.Get(group, id) & 1) == 0) e.Max(group, id, Math.Min(row.U("CheckValue"), (uint)count) << 1);
        }
    }

    internal static void Record(Expedition e, uint type, uint value, uint key = 0, bool maximum = false)
    {
        if (value == 0) return;
        uint? season = null;
        foreach (var (group, row) in Events.Value[(type, key)])
        {
            if (group == 14 && !OfflineDlcHistory.Matches(season ??= e.Get(15, 1), row.U("GroupID"))) continue;
            var id = row.U("MissionID");
            var current = e.Get(group, id);
            var target = row.U("CheckValue");
            if (id == 0 || target == 0 || (current & 1) != 0 || (current >> 1) >= target) continue;
            if (row.U("PreID") is > 0 and var prior && (e.Get(group, prior) & 1) == 0) continue;
            var next = Math.Min(target, maximum ? value : (ulong)(current >> 1) + value);
            e.Max(group, id, (uint)Math.Min(next, int.MaxValue) << 1);
        }
    }

    internal static Task<JsonObject> Claim(Expedition e, bool capture, bool quick, JsonObject args)
    {
        uint[] ids = quick ? args["tbIdList"].Numbers() : [args.U("nId")];
        return !capture && ids.Any(BoardMissions.IsBoardTask)
            ? ClaimBoard(e, quick, ids, exact: false)
            : ClaimCore(e, capture, quick, ids);
    }

    // A DLC quick claim can mix board and ordinary missions. Stage the entire request,
    // preserving its original order and grouping until the shared group-14 receipt is durable.
    internal static async Task<JsonObject> ClaimBoard(Expedition e, bool quick, uint[] ids, bool exact)
    {
        using var payout = new AchievementPayout(e.Player);
        var staged = new Expedition(e.Player);
        var result = await ClaimCore(staged, false, quick, ids, payout);
        if (result["sErr"] != null || exact && result["tbRewards"]!.AsArray().Count != ids.Length ||
            !payout.Commit(staged.Sync))
            return new JsonObject { ["tbRewards"] = new JsonArray(), ["sErr"] = "tip.reward_not_exist" };
        e.Sync.MergeFrom(staged.Sync);
        return result;
    }

    private static async Task<JsonObject> ClaimCore(Expedition e, bool capture, bool quick, uint[] ids,
        AchievementPayout? payout = null)
    {
        var (group, file) = Files[capture ? 1 : 0];
        var awards = new JsonArray();
        if (ids.Length > 8) e.Index();
        var season = capture ? 0u : e.Get(15, 1);
        foreach (var id in ids.Distinct())
        {
            var row = Find(file, id, "MissionID");
            var state = e.Get(group, id);
            if (row == null || (state & 1) != 0 || row.U("CheckValue") == 0 || (state >> 1) < row.U("CheckValue")) continue;
            if (!capture && !OfflineDlcHistory.Matches(season, row.U("GroupID")) && !BoardMissions.IsBoardTask(id)) continue;
            var items = row["Rewards"].Items();
            if (items.Length == 0) continue;
            if (payout != null && (items.Length != (row["Rewards"] as JsonArray)?.Count || !payout.Fits(items))) continue;
            e.Set(group, id, state | 1);
            var rewards = await e.Grant(items);
            if (quick) awards.Add(rewards);
            else awards = rewards;
        }
        var result = new JsonObject { ["tbRewards"] = awards };
        if (awards.Count == 0) result["sErr"] = "tip.reward_not_exist";
        return result;
    }
}
