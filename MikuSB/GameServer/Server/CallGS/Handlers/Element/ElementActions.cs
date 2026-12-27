using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Exploration.ExplorationTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Element;

[CallGSApi("ElementLogic_CheckOpenAct")]
[CallGSApi("ElementLogic_EnterLevel")]
[CallGSApi("ElementLogic_LevelFail")]
[CallGSApi("ElementLogic_LevelSettlement", Settlement = true)]
[CallGSApi("ElementLogic_BuyGoods")]
[CallGSApi("ElementLogic_Harvest")]
[CallGSApi("ElementLogic_LotteryDraw")]
internal sealed class ElementActions : ExplorationAction
{
    private const uint G = 33, Strings = 53, Slot = 221, ResetSlot = 222;
    private const string Dir = "dlc/element/";
    private sealed class Reset { public uint Day { get; set; } }
    private static JsonObject Error(string code = "error.BadParam") => new() { ["sError"] = code, ["sErr"] = code };

    internal static JsonObject Open(Expedition e)
    {
        var act = Latest(Dir + "activities");
        var result = e.Open(act, G, 1, "ID");
        if (act == null) return result;
        result["nID"] = act.U("ID");
        var day = OfflineActivityState.SignDayNow();
        var state = OfflineState.Read<Reset>(e.Player, ResetSlot);
        if (state.Day >= day) return result;
        var days = state.Day == 0 ? 1 : day - state.Day;
        foreach (var (name, sid, cash) in new[] { ("Ticket", 2u, 23u), ("Draw", 4u, 24u) })
        {
            var have = e.Get(1, cash * 2 + 1);
            var add = (uint)Math.Min(Math.Max(0L, (long)act.U(name + "Max") - have), (long)act.U(name + "Daily") * days);
            if (state.Day != 0 || have == 0) RewardGrant.GrantCash(e.Player, e.Sync, cash, add);
            e.Set(G, sid, e.Get(1, cash * 2 + 1));
        }
        e.Set(G, 3, act.U("HarvestDaily"));
        OfflineState.Write(e.Player, ResetSlot, new Reset { Day = day });
        return result;
    }

    internal override async Task<JsonNode> Run(Expedition e, string api, JsonObject p, JsonNode? raw)
    {
        var response = Open(e);
        if (api == "ElementLogic_CheckOpenAct") return response;
        var act = Find(Dir + "activities", e.Get(G, 1));
        if (act == null) return Error("ui.TxtNotOpen");
        var id = p.U("nID");
        var levels = act["Level"].Values().SelectMany(x => x.Numbers());
        switch (api)
        {
            case "ElementLogic_LevelFail": return e.Fail(Slot, id);
            case "ElementLogic_EnterLevel":
                if (!levels.Contains(id) || p.U("nTeamID") == 0 || Find(Dir + "level", id) is not { } stage) return Error();
                if (!e.Unlocked(stage)) return Error("error.condition_limit");
                if (e.Get(1, 47) == 0) return Error("ui.ElementWithoutCoin");
                return e.Begin(Slot, new ExploreRun { Level = id, Team = p.U("nTeamID") });
            case "ElementLogic_LevelSettlement":
                if (e.Match(Slot, id, p.U("nSeed")) == null || Find(Dir + "level", id) is not { } level)
                    return new JsonArray();
                OfflineState.Clear(e.Player, Slot);
                if (p.ContainsKey("bWin") && !p["bWin"].Yes() || !RewardGrant.TryConsumeCash(e.Player, e.Sync, 23, 1))
                    return new JsonArray();
                e.Set(G, 2, e.Get(1, 47));
                return await ExplorationStages.Clear(e, level, p.U("nStar"));
            case "ElementLogic_Harvest":
                if (e.Get(G, 3) == 0) return Error("ui.ElementWithoutHarvest");
                e.Index();
                var items = act["HarvestReward"].Items().Concat(levels.Where(e.Passed)
                    .SelectMany(n => (Find(Dir + "level", n)?["PearlReward"]).Items())).ToArray();
                if (items.Length == 0) return Error();
                e.Set(G, 3, e.Get(G, 3) - 1);
                return new JsonObject { ["tbRewards"] = await e.Grant(items) };
            case "ElementLogic_LotteryDraw":
                var drawn = e.Str(Strings, 1) as JsonArray ?? new();
                var pool = drawn.Numbers().ToHashSet();
                var key = Weighted(Rows(Dir + "draw").Where(x => !pool.Contains(x.U("ID")))
                    .Select(x => (x.U("ID"), x.U("Probability"))));
                if (key == 0 || !RewardGrant.TryConsumeCash(e.Player, e.Sync, 24, 1)) return Error("ui.ElementWithoutDraw");
                e.Set(G, 4, e.Get(1, 49));
                drawn.Add(key);
                e.Str(Strings, 1, drawn);
                return new JsonObject { ["nDrawID"] = key };
            default:
                var goods = p.U("nGoodsID");
                var cfg = Find(Dir + "goods", goods);
                var bought = e.Str(Strings, 2) as JsonArray ?? new();
                var owned = bought.Numbers().ToHashSet();
                if (cfg == null || owned.Contains(goods) || cfg.U("Origin") != 1 && !cfg["LinkNode"].Numbers().Any(owned.Contains) ||
                    cfg["Goods"].Numbers() is not { Length: 5 } reward || cfg["NeedCash"] is not JsonObject costs) return Error();
                var prices = costs.Select(kv => (Id: uint.TryParse(kv.Key, out var n) ? n : 0, Amount: kv.Value.U())).ToArray();
                if (prices.Length == 0 || prices.Any(x => x.Id == 0 || x.Amount == 0 || e.Get(1, x.Id * 2 + 1) < x.Amount))
                    return Error("ui.ElementWithoutCoin");
                foreach (var x in prices) RewardGrant.TryConsumeCash(e.Player, e.Sync, x.Id, x.Amount);
                bought.Add(goods);
                e.Str(Strings, 2, bought);
                await e.Grant([reward]);
                return new JsonObject { ["nGoodsID"] = goods };
        }
    }
}
