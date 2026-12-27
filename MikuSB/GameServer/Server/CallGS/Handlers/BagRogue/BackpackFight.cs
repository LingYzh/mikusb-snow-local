using System.Numerics;
using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Rogue;
using static MikuSB.GameServer.Game.Rogue.RogueData;

namespace MikuSB.GameServer.Server.CallGS.Handlers.BagRogue;

internal sealed partial class Backpack
{
    private async Task<JsonObject> Fight(string api, JsonObject req)
    {
        var cfg = CurrentConfig!;
        var node = Current!;
        var level = req.U("nID");
        var type = node.U("T");
        var data = node["D"].List();
        bool sweep = api.EndsWith("MoppingUp");
        if (type is not (1 or 5 or 6) || level == 0 || level != (type switch
        {
            5 => Config("story", data.At(0).Num(), "Id").U("BossLevel"),
            6 => data.At(1).Num(),
            _ => data.At(0).Num()
        })) return Error();
        if (api.EndsWith("LevelSettlement"))
        {
            if (route.Level != level || route.Seed == 0 || route.Seed != req.U("nSeed") ||
                route.FightNode is { } target && target != Get(6)) return Error();
            if (route.Result != null) return route.Result;
        }
        if (type != 6 && (node.U("P") != 0 || node.U("C") != 0)) return Error();
        if (api.EndsWith("EnterLevel"))
        {
            route.Seed = Seed();
            route.Level = level;
            route.FightNode = Get(6);
            route.Result = null;
            OfflineState.Write(Player, Slot, route);
            return new JsonObject { ["nSeed"] = route.Seed };
        }
        if (!RogueCombat.TryRead(req, out var report)) return Error();
        List<uint[]> awards = [];
        if (type == 6)
        {
            if (sweep || req["tbRoleFormation"] is not (JsonArray { Count: <= 3 } or JsonObject { Count: 0 })) return Error();
            var formation = req["tbRoleFormation"].List();
            if (formation.Any(member => member is not JsonArray { Count: 2 } || member.At(0).Num() == 0 ||
                member.At(1) is not JsonValue flag || !flag.TryGetValue<bool>(out _))) return Error();
            var record = Read(5) as JsonObject ?? [];
            var score = req.U("nScore", uint.MaxValue);
            if (score == uint.MaxValue || req["nTime"] is not JsonValue timeValue ||
                !double.TryParse(timeValue.ToString(), out var seconds) || !double.IsFinite(seconds) || seconds < 0)
                return Error();
            var time = req["nTime"]?.DeepClone();
            record["CurScore"] = score;
            record["CurTime"] = time;
            if (score > record.U("BestScore"))
            {
                record["BestScore"] = score;
                record["BestTime"] = time?.DeepClone();
            }
            if (score > record.U("TotalBestScore"))
            {
                record["TotalBestScore"] = score;
                record["TotalBestTime"] = time?.DeepClone();
                record["roleformation"] = formation.DeepClone();
            }
            Save(5, record);
            Progress(Activity, (t, _) => t == 291 ? score : 0, false);
        }
        else
        {
            var tiers = cfg["BattleCoin"].List();
            // GetStarTaskResultCache returns a three-bit task mask (also decoded by TowerLogic.lua).
            var mask = sweep || !req.ContainsKey("nStar") ? 1u : req.U("nStar", uint.MaxValue);
            if (mask > 7) return Error();
            var star = Math.Max(1u, (uint)BitOperations.PopCount(mask));
            if (tiers.Count > 0) awards.AddRange(tiers[Math.Min((int)star, tiers.Count) - 1].List().Select(r => r.Ids()));
            if (sweep && (cfg.U("JumpLevelConsume") == 0 || !Spend(Key, cfg.U("JumpLevelConsume")))) return Error();
            node["P"] = 1;
            node["Star"] = star;
            Put(14, 0);
            if (!RollReward(node, cfg)) node["C"] = 1;
            await Grant(awards);
            Progress(Activity, (t, p) => t == 60 && p.FirstOrDefault() == 34 ? 1u : 0);
        }
        if (!sweep)
        {
            report.Record(Player, Sync);
            OfflineAchievements.RecordDestructibles(Player, Sync, req);
        }
        Save(1, nodes);
        if (sweep) route.Seed = 0;
        route.Result = new JsonObject { ["tbAward"] = AwardRows(awards) };
        OfflineState.Write(Player, Slot, route);
        return route.Result;
    }

    private bool RollReward(JsonObject node, JsonObject cfg)
    {
        var data = node["D"].List();
        JsonArray items = [], relics = [];
        var rule = cfg["BattleJigsawReward"].List();
        var times = rule.At(2).At((int)node.U("Star") - 1).Num(1);
        if (rule.Count > 0 && Get(14) < times) Choices(node, items, rule.At(0).Num(), rule.At(1).Ids());
        if (cfg.U("BattleRelicReward") > 0 && Empty(Relic, 3) != 0)
        {
            var allowed = Activity["RelicUnlock"].List().SelectMany(group => group.Ids()).ToHashSet();
            for (uint i = 1; i <= 3; i++) allowed.Remove(Item(Relic, i));
            for (var n = 0; n < cfg.U("BattleRelicReward"); n++)
            {
                var r = Pick(Rows(Root + "relic").Where(r => allowed.Contains(r.U("ID"))), r => r.U("Weight"));
                if (r == null) break;
                relics.Add(r.U("ID"));
                allowed.Remove(r.U("ID"));
            }
        }
        while (data.Count < 3) data.Add(null);
        data[1] = items;
        data[2] = relics;
        return items.Count + relics.Count > 0;
    }

    private JsonObject SelectReward(uint index, bool refresh)
    {
        var node = Current!;
        var cfg = CurrentConfig!;
        if (node.U("P") != 1 || node.U("C") != 0 || node.U("T") is not (1 or 5)) return Error();
        var data = node["D"].List();
        if (refresh)
        {
            if (Get(13) == 0 || !RollReward(node, cfg)) return Error();
            Put(13, Get(13) - 1);
        }
        else
        {
            if (index is 0 or > 100) return Error();
            if (data.At(1).List().Count != 0)
            {
                if (AddItem(data.At(1).At((int)index - 1).Num(), GetOffer(node, index)) == 0) return Error();
                Add(14);
                if (!RollReward(node, cfg)) node["C"] = 1;
            }
            else
            {
                var uid = Empty(Relic, 3);
                var relic = data.At(2).At((int)index - 1).Num();
                if (uid == 0 || Config("relic", relic) is not { } template) return Error();
                WriteItem(Relic, uid, relic, []);
                var id = template.U("RikiId");
                Flag(550 + id / 30, id % 30);
                data[2] = new JsonArray();
                node["C"] = 1;
            }
        }
        Save(1, nodes);
        return new JsonObject { ["nSelectIdx"] = index };
    }
}
