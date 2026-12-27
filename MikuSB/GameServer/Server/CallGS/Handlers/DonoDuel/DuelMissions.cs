using MikuSB.GameServer.Game.Festival;
using MikuSB.GameServer.Game.Player;
using static MikuSB.GameServer.Game.Festival.FestivalData;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.DonoDuel;

internal sealed partial class Duel
{
    private static readonly ILookup<uint, JsonObject> Objectives = Rows(Root + "story_task").ToLookup(r => r.U("Objectives"));
    private uint State(uint id) => tasks.GetValueOrDefault(id);
    private bool Received(uint id) => (State(id) & 2) != 0;
    private bool Active(JsonObject task) => !Received(task.U("ID")) &&
        (task.U("Type") == 3 || (State(task.U("ID")) & 1) != 0);
    private void TaskState(uint id, uint value)
    {
        if (State(id) == value) return;
        tasks[id] = value;
        p.Set(186, id, value);
    }

    private void Progress(uint kind, uint key = 0, uint stage = 0, uint count = 1)
    {
        foreach (var task in Objectives[kind])
        {
            if (!Active(task)) continue;
            var parameters = task["Param"];
            if (parameters.At(0) is > 0 and var param && param != key ||
                (kind == 4 ? parameters.At(1) != stage : parameters.At(1) > stage)) continue;
            var id = task.U("ID");
            var next = Math.Min(task.U("CheckValue"), (long)(State(id) >> 2) + count);
            TaskState(id, (State(id) & 3) | (uint)next << 2);
        }
    }

    private void CheckCards()
    {
        var owned = Cards.ToArray();
        foreach (var task in Objectives[3].Concat(Objectives[6]))
        {
            if (!Active(task)) continue;
            var cond = task["Param"];
            var count = owned.Count(id => (cond.At(0) == 0 || Template(id) == cond.At(0)) &&
                Star(id) >= cond.At(1) && Quality(id) >= cond.At(2));
            var key = task.U("ID");
            var best = Math.Max(State(key) >> 2, Math.Min(task.U("CheckValue"), (uint)count));
            TaskState(key, (State(key) & 3) | (best << 2));
        }
    }

    private async Task<JsonObject> Mission(string api, JsonObject req)
    {
        var id = req.U(api == "DonoDuelTask_DoSomething" ? "nCheckTaskId" : "nId");
        if (api == "DonoDuelTask_QuickGetReward")
        {
            var ids = req["tbIdList"].Ids();
            if (ids.Length is 0 or > 57) return Bad();
            var rewards = new JsonArray();
            foreach (var key in ids.Distinct())
            {
                var cfg = Row(Root + "story_task", key);
                if (cfg == null || cfg.U("Type") != 3 || !Active(cfg) || State(key) >> 2 < cfg.U("CheckValue") ||
                    cfg["Reward1"].Awards() is not { Length: > 0 } rows) continue;
                TaskState(key, State(key) | 2);
                rewards.Add(await p.Give(rows));
            }
            return new JsonObject { ["tbRewards"] = rewards };
        }
        var task = Row(Root + "story_task", id);
        if (task == null || Received(id) || task.U("PreID") is > 0 and var previous && !Received(previous)) return Bad();
        var result = new JsonObject { ["nId"] = id };
        var kind = task.U("Objectives");
        if (api == "DonoDuelTask_Accept")
        {
            TaskState(id, State(id) | 1);
            if (kind is 3 or 6) CheckCards();
            if (kind == 1 && p.Get(22, task["Param"].At(0)) > 0) Progress(1, task["Param"].At(0));
            if (kind == 5 && Read(4) > 0) Progress(5);
            if (kind == 8 && Read(91) > 0) Progress(8);
            return result;
        }
        if (!Active(task)) return Bad();
        if (api == "DonoDuelTask_DoSomething")
        {
            if (kind != 10) return Bad();
            Progress(10);
            return result;
        }
        if (State(id) >> 2 < task.U("CheckValue")) return Bad();
        var cards = task["Reward3"].Arrays().Select(c => c.Ids()).ToArray();
        if (cards.Length + Read(3) > 350 || cards.Any(c => c is not [_, >= 1 and <= 5, >= 1 and <= 6] || Hero(c[0]) == null)) return Bad();
        var awarded = new JsonArray();
        foreach (var template in task["Reward2"].Ids()) Unlock(41, template);
        foreach (var card in cards) awarded.Add(Add(card[0], card[1], card[2]));
        TaskState(id, State(id) | 2);
        if (cards.Length != 0) CheckCards();
        result["tbRewards"] = new JsonObject { ["tbItems"] = await p.Give(task["Reward1"].Awards()), ["tbCardId"] = awarded };
        return result;
    }

    private async Task<JsonObject> Arena(string api, JsonObject req)
    {
        const uint slot = 322;
        var id = req.U("nID");
        var cfg = Row(Root + "arena_battle", id, "LevelID");
        if (cfg == null) return Error();
        if (api == "DonoDuelArena_EnterLevel")
        {
            if (req.U("nTeamID") is 0 or > int.MaxValue) return Error();
            return new JsonObject { ["nSeed"] = p.Begin(slot, id) };
        }
        var fail = api == "DonoDuelArena_LevelFail";
        var run = p.Run(slot, id, req.U("nSeed"), !fail || req.ContainsKey("nSeed"));
        if (run == null) return Error();
        if (run.Result != null) return run.Won == fail ? Error() : run.Result;
        run.Won = !fail;
        var items = new JsonArray();
        if (!fail)
        {
            if (p.Get(22, id) == 0) items = await p.Give(cfg["Reward"].Awards());
            p.Inc(22, id);
            p.Set(21, id, p.Get(21, id) | 256 | (req.U("nStar") & 255));
            Progress(1, id);
        }
        if (cfg.U("ArenaType") == 3)
        {
            // DonoDuelMgr:GetKillsData reports {unique card id, kills}. Zero identifies the leader.
            var roster = new HashSet<uint> { 0 };
            for (uint i = 18; i <= 23; i++)
            {
                roster.Add(Read(i) >> 16);
                roster.Add(Read(i) & 65535);
            }
            long kills = 0;
            foreach (var pair in req["tbKill"].Arrays())
            {
                if (pair.Ids() is not [var unique, var count] || !roster.Remove(unique)) continue;
                kills += count;
                if (Template(unique) is > 0 and var template) Progress(9, template, id, count);
            }
            Set(6, Math.Max((uint)Math.Min(int.MaxValue, kills), Read(6)));
        }
        run.Result = new JsonObject { ["tbAward"] = items };
        OfflineState.Write(p.Player, slot, run);
        return run.Result;
    }
}
