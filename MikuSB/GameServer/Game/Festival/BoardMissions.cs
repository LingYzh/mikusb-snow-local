using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.Proto;
using System.Text.Json.Nodes;
using static MikuSB.GameServer.Game.Festival.FestivalData;
using ExplorationTables = MikuSB.GameServer.Game.Exploration.ExplorationTables;

namespace MikuSB.GameServer.Game.Festival;

// Match original event dates, not extended display dates. Returning boards
// reuse objective types but have different DLC task IDs and reward ledgers.
internal static class BoardMissions
{
    private static readonly Exploration.ExplorationCache<ILookup<uint, JsonObject>> Quests = new(() => (
        from task in ExplorationTables.Rows("dlc/dlc_mission")
        where ScriptRequest.Text(task["ConditionGoto"]) is "RichmanLogic.CheckOpenAct()" or "RichManLoveLogic.CheckOpenAct()"
        from period in ExplorationTables.Rows("challenge/chess/chess")
        where ScriptRequest.Text(task["StartTime"]) == ScriptRequest.Text(period["BeginTime"])
            && ScriptRequest.Text(task["EndTime"]) == ScriptRequest.Text(period["EndTime"])
        select (Act: period.U("ID"), Task: task)).ToLookup(x => x.Act, x => x.Task));

    private static readonly Exploration.ExplorationCache<HashSet<uint>> BoardIds = new(() =>
        Quests.Value.Where(g => g.Key is 2 or 3 or 4).SelectMany(g => g).Select(r => r.U("MissionID")).ToHashSet());

    internal static bool IsBoardTask(uint id) => BoardIds.Value.Contains(id);

    internal static void Record(FestivalPlayer p, uint act, uint kind, uint amount, uint key = 0)
    {
        if (amount == 0) return;
        foreach (var task in Quests.Value[act])
        {
            if (task.U("Type") != kind || task["Param"].At(0) is > 0 and var required && required != key ||
                kind == 147 && task["Param"].At(1) != act) continue;
            var id = task.U("MissionID");
            var progress = p.Get(14, id);
            if ((progress & 1) != 0 || task.U("PreID") is > 0 and var parent && (p.Get(14, parent) & 1) == 0) continue;
            // A building target is a single game's best, not a sum across games.
            var current = progress >> 1;
            var next = Math.Min(task.U("CheckValue"), kind == 154 ? amount : (ulong)current + amount);
            if (next > current) p.Set(14, id, (uint)next << 1);
        }
    }

    internal sealed record Batch(uint Mask, uint[] Ids);

    // These three boards ship only DLC missions. Use the same date-matched set as
    // Record and the same group-14 receipt as AchievementDLC, never a group-7 ID.
    internal static Batch? LocalBatch(PlayerInstance player, uint act, uint[]? requested = null)
    {
        if (act is not (2 or 3 or 4) || Row("challenge/chess/chess", act) is not { } period ||
            new[] { "Daily", "Weekly", "Normal" }.Any(k => period[k].Ids().Length > 0)) return null;
        var rows = Quests.Value[act].ToArray();
        if (rows.Length is 0 or > 32 || requested != null &&
            (requested.Length is 0 or > 64 || requested.Except(rows.Select(r => r.U("MissionID"))).Any())) return null;
        var state = new OnlineState(player, null);
        state.Index(14);
        var space = new OnlineRewards.ClaimSpace(state);
        var ids = new List<uint>();
        var mask = 0u;
        for (var i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            var id = row.U("MissionID");
            if (requested != null && !requested.Contains(id)) continue;
            var progress = state.Get(14, id);
            if ((progress & 1) != 0 || row.U("CheckValue") == 0 || progress >> 1 < row.U("CheckValue") ||
                row.U("PreID") is > 0 and var predecessor && (state.Get(14, predecessor) & 1) == 0) continue;
            var rewards = row["Rewards"].Awards();
            if (rewards.Length == 0 || rewards.Length != (row["Rewards"] as JsonArray)?.Count ||
                !space.TryReserve(rewards.Where(item => !space.OwnsProfile(item)).ToArray())) continue;
            ids.Add(id);
            mask |= 1u << i;
        }
        return new Batch(mask, ids.ToArray());
    }

    internal static async Task<JsonArray> ClaimLocal(PlayerInstance player, NtfSyncPlayer sync, uint[] ids)
    {
        var result = await Exploration.ExplorationMissions.ClaimBoard(new Exploration.Expedition(player, sync),
            true, ids, exact: true);
        var awards = new JsonArray();
        foreach (var group in result["tbRewards"].Arrays())
            foreach (var item in group) awards.Add(item?.DeepClone());
        return awards;
    }

    internal static void Complete(FestivalPlayer p, uint act, uint map, uint reward, JsonObject report)
    {
        if (act == 3) Record(p, act, 217, 1);
        else
        {
            // The controller increments this slot only on positive currency changes.
            // tbLog[5] includes real estate and is not the earned amount.
            Record(p, act, 156, p.Get(121, 10 * map + 1), map);
            if (Row("challenge/chess/chess", act).U("Award") is > 0 and var cash) Record(p, act, 12, reward, cash);
            var buildings = report["tbLevelNum"];
            for (uint level = 2; level <= 3; level++)
                Record(p, act, 154, buildings is JsonArray ? buildings.At((int)level - 1) : buildings.U(level.ToString()), level);
            // RichmanLogic.MapSettlement distinguishes total-death / round-limit wins (1, 3)
            // from losses (2, 4). A losing rank still earns its configured participation prize.
            var outcome = report["tbLog"].At(3);
            if (outcome == 0 ? report.U("nRank") != 1 : outcome is not (1 or 3)) return;
            Record(p, act, 147, 1, map);
        }
        foreach (var id in OfflineBattlePass.TaskIds)
        {
            var type = OfflineActivityQuests.QuestType(id);
            if (type == 217 && act == 3 || type == 147 && OfflineActivityQuests.Parameters(id).LastOrDefault() == act)
                OfflineActivityQuests.RecordGameResult(p.Player, p.Sync, id, 1, add: true);
        }
    }
}
