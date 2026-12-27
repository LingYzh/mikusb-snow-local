using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Game.Rogue;
using static MikuSB.GameServer.Game.Rogue.RogueData;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Rogue3D;

internal sealed partial class Maze
{
    // language/ui.TxtRoguePhysicalup and rogue3.other_energyRuleDes2 specify minutes per point.
    internal static (uint Energy, uint Last) RecoverEnergy(uint cap, uint minutes, uint energy, uint last, uint now)
    {
        if (last == 0) return (cap, now);
        if (last > now) return (Math.Min(energy, cap), last);
        var seconds = 60UL * minutes;
        var ticks = (now - last) / seconds;
        if (energy + ticks >= cap) return (cap, now);
        return ((uint)(energy + ticks), (uint)(last + ticks * seconds));
    }

    private uint RecoverJourneySan(uint cap, uint minutes)
    {
        var now = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var (energy, last) = RecoverEnergy(cap, minutes, Get(2301), Get(2302), now);
        Put(2301, energy);
        Put(2302, last);
        return energy;
    }

    private uint SpendJourneySan(JsonObject[] completed)
    {
        if (Season?["EnergyRecover"].Ids() is not [> 0 and var cap, > 0 and var minutes]) return 0;
        var cost = (uint)completed.Sum(r => (long)r.U("EnergyCost"));
        if (cost == 0) return 0;
        var energy = RecoverJourneySan(cap, minutes);
        // energyTips1 specifies no further deduction in the lowest band.
        var floor = Rows(Root + "energy").Select(r => r.U("energy")).Where(n => n > 0).Min();
        if (energy < floor) return 0;
        var spent = Math.Min(energy, cost);
        Put(2301, energy - spent);
        return spent;
    }

    private uint JourneyState(uint start, uint id) => Get(start + id / 8) >> (int)(id % 8 * 4) & 15;
    private void JourneyUnlock(uint start, uint id, uint state)
    {
        var slot = start + id / 8;
        var shift = (int)(id % 8 * 4);
        Put(slot, (Get(slot) & ~(15u << shift)) | (state << shift));
    }

    private async Task<JsonObject> Journey(string api, JsonObject req)
    {
        var season = Season;
        if (season == null) return Error();
        if (api.EndsWith("RecoverJourneySan"))
        {
            if (season["EnergyRecover"].Ids() is not [> 0 and var cap, > 0 and var minutes]) return Error();
            return new JsonObject { ["nSan"] = RecoverJourneySan(cap, minutes) };
        }

        var periods = season["PeriodsID"].Ids();
        uint node = req.U("nNodeID"), period = req.U("nPeriodID");
        if (period != 0 && !periods.Contains(period)) return Error();
        var nodes = Rows(Root + "journey_map").Where(r => periods.Contains(r.U("PeriodsID")) &&
            (period == 0 || period == r.U("PeriodsID"))).ToArray();
        bool Accessible(JsonObject n) => n.U("EventType") == 1 || JourneyState(2001, n.U("ID")) == 2;
        bool Unlocked(JsonNode? condition) => condition.Ids().All(id => Get(2201 + id) != 0);
        if (api.EndsWith("UnlockJourneyLine"))
        {
            var id = req.U("nLineID");
            var line = Rows(Root + "journey_line").FirstOrDefault(r => r.U("ID") == id && r.U("PeriodsID") == period);
            if (line?["UnlockCondition"] is not JsonObject costs || JourneyState(2101, id) != 0 ||
                !Unlocked(line["ShowCondition"]) || !nodes.Any(n => n["Line"].Ids().Contains(id) && Accessible(n))) return Error();
            var prices = costs.Select(kv => (Id: uint.Parse(kv.Key), Count: kv.Value.Num())).ToArray();
            if (prices.Any(p => p.Id is < 31 or > 37 || p.Count == 0 || Cash(p.Id) < p.Count)) return Error();
            foreach (var price in prices) Spend(price.Id, price.Count);
            JourneyUnlock(2101, id, 1);
            return new JsonObject { ["nLineID"] = id };
        }
        if (nodes.FirstOrDefault(r => r.U("ID") == node) is not { } row) return Error();
        var type = row.U("EventType");
        if (api.EndsWith("VisitJourneyNode"))
        {
            if (period == 0 || JourneyState(2001, node) >= 2 || !Unlocked(row["UnlockCondition"]) ||
                type != 1 && !row["Line"].Ids().Any(i => JourneyState(2101, i) != 0)) return Error();
            JsonObject result = new() { ["nNodeID"] = node };
            if (row["Reward"].Ids() is { Length: >= 4 } item)
            {
                await Grant([item]);
                result["Award"] = AwardRows([item]);
            }
            if (row["DoorUnlockItem"].Ids() is [var door, var count] && Config("journey_item", door) != null)
            {
                Add(2201 + door, count);
                result["tbDoorUnlockItem"] = row["DoorUnlockItem"]!.DeepClone();
            }
            void Append(uint slot, uint value)
            {
                var list = Read(slot).List();
                if (!list.Ids().Contains(value)) list.Add(value);
                Save(slot, list);
            }
            if (row.U("TrialID") is > 0 and var trial) Append(3, trial);
            if (row.U("BuffID") is > 0 and var buff)
            {
                Append(6, buff);
                result["nBuffID"] = buff;
            }
            JourneyUnlock(2001, node, 2);
            return result;
        }
        var target = req.U("nTargetCashID");
        if (!Accessible(row) || target is < 31 or > 37 || req.U("nNum") != 1) return Error();
        if (api.EndsWith("ExchangeJourneyKey"))
        {
            if (type != 6 || !Spend(40, 1)) return Error();
        }
        else
        {
            var keys = req["tbFromCashID"].Ids();
            if (type != 3 || keys.Length != 3 || keys.Any(k => k is < 31 or > 37) ||
                keys.GroupBy(k => k).Any(g => Cash(g.Key) < g.Count())) return Error();
            foreach (var key in keys) Spend(key, 1);
        }
        Credit(target, 1);
        return new JsonObject { ["nTargetCashID"] = target, ["nNum"] = 1 };
    }
}
