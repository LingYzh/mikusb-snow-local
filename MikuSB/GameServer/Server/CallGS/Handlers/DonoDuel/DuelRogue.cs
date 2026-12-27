using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Festival;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using static MikuSB.GameServer.Game.Festival.FestivalData;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.DonoDuel;

internal sealed partial class Duel
{
    private const uint RogueSlot = 323;
    private const string Rooms = "dlc/DonoDuel/DonoRogue/donorogue_level";
    private static readonly Dictionary<uint, JsonObject> CatchStages = Rows(Root + "catch_battle")
        .Where(row => row.U("Phase") is >= 1 and <= 4).ToDictionary(row => row.U("CatchID"));
    private sealed class Exploration
    {
        public uint Seed { get; set; }
        public uint Level { get; set; }
        public uint LastRoom { get; set; }
        public uint LastCatch { get; set; }
        public List<uint> Cards { get; set; } = [];
        public List<uint> Formation { get; set; } = [];
        public HashSet<uint>? LoopTemplates { get; set; }
        public bool Unfinished { get; set; }
        public bool Failed { get; set; }
        public uint EndRoom { get; set; }
        public uint EndCatch { get; set; }
        public JsonObject? RoomResult { get; set; }
        public JsonObject? Result { get; set; }
    }

    private static uint Pick(IEnumerable<(uint Id, uint Weight)> options)
    {
        uint chosen = 0;
        long total = 0;
        foreach (var (id, weight) in options)
            if (weight > 0 && Random.Shared.NextInt64(total += weight) < weight) chosen = id;
        return chosen;
    }

    private static uint Roll(JsonNode? weights) => Pick(weights.Ids().Select((weight, i) => ((uint)i + 1, weight)));

    private static uint PickHero(JsonObject pool, JsonObject? option, JsonObject[] heroes)
    {
        var bonds = heroes.SelectMany(h => h["BondID"].Ids()).Distinct();
        var bond = Pick(bonds.Select(id => (id, pool["BondWeight"].U(id.ToString()) +
            (id == option.U("Bond") ? option.U("Weight") : 0))));
        var valid = heroes.Where(h => h["BondID"].Ids().Contains(bond)).ToArray();
        return valid.Length == 0 ? 0 : valid[Random.Shared.Next(valid.Length)].U("ID");
    }

    private static readonly (uint Id, uint Bonus)[] CashSkills = (
        from skill in Rows(Root + "skilltree")
        let effect = Row(Root + "buff", skill.U("BuffID"), "BuffID")
        where effect.U("Effect") == 1
        select (skill.U("ID"), effect!["EffectValue"].At(0))).ToArray();

    private bool StartLoop(Exploration run, JsonNode? list)
    {
        // GetFightBagTmpIdList sends template IDs, unlike the formation and drops.
        // Freeze this pool at the entrance. Later rooms cannot add new templates.
        var carried = run.Formation.Concat(run.Cards).Select(Template).Where(id => id != 0).ToHashSet();
        if (list != null)
        {
            if (list is not JsonArray { Count: > 0 and <= 350 }) return false;
            var sent = list.Ids();
            if (sent.Distinct().Count() != sent.Length || !carried.SetEquals(sent)) return false;
        }
        // Older callers did not always submit a formation or a template list.
        run.LoopTemplates = carried.Count > 0 ? carried : Cards.Select(Template).ToHashSet();
        return run.LoopTemplates.Count > 0;
    }

    private void ForgetUsedCards(uint[] ids)
    {
        // Recycled card slots are reused. They must not reappear in the fight bag as new templates.
        var run = OfflineState.Read<Exploration>(p.Player, RogueSlot);
        if (run.Seed == 0 || run.Result != null) return;
        var removed = ids.ToHashSet();
        var count = run.Cards.RemoveAll(removed.Contains) + run.Formation.RemoveAll(removed.Contains);
        if (count == 0) return;
        Set(505, (uint)run.Cards.Count);
        OfflineState.Write(p.Player, RogueSlot, run);
    }

    private async Task<JsonObject> Rogue(string api, JsonObject req)
    {
        if (api == "DonoDuelRogue_EnterLevel")
        {
            var level = req.U("nID");
            if (level != Param(8).At(1) || Row(Rooms, level, "LevelID") == null || req.U("nTeamID") is 0 or > int.MaxValue ||
                Read(3) >= Param(19).At(0)) return Error();
            var start = new Exploration { Level = level, Seed = NewSeed() };
            for (uint i = 10; i <= 13; i++)
            {
                var pair = Read(i);
                if (Template(pair >> 16) != 0) start.Formation.Add(pair >> 16);
                if (Template(pair & 65535) != 0) start.Formation.Add(pair & 65535);
            }
            OfflineState.Write(p.Player, RogueSlot, start);
            Set(502, 1);
            Set(503, 0);
            Set(504, 0);
            Set(505, 0);
            for (uint i = 521; i <= 529; i++) Set(i, 0);
            return new JsonObject { ["nSeed"] = start.Seed };
        }
        var run = OfflineState.Read<Exploration>(p.Player, RogueSlot);
        if (run.Seed == 0) return Error();
        if (api == "DonoDuelRogue_SelectBondTag")
        {
            var tag = req.U("nBondTag");
            if (run.Result != null || run.LastRoom != 0 || Row(Root + "initial_option", tag) is not { } choice ||
                choice.U("SkillTree") > Rows(Root + "skilltree").Count(r => Has(91, r.U("ID")))) return Error();
            Set(503, tag);
            return new JsonObject { ["nBondTag"] = tag };
        }
        if (req.U("nSeed") != run.Seed) return Error();
        var roomId = req.U("nRoomId");
        var room = Row(Rooms, roomId, "LevelID");
        if (api == "DonoDuelRogue_MiniGameSettlement")
        {
            if (run.Result != null || run.Unfinished || room.U("RoomType") != 8 || !CanVisit(run, room!)) return Error();
            return await Spin(run);
        }
        if (req.U("nLevelID") != run.Level) return Error();
        var catchId = req.U("nCatchId");
        if (catchId == 0) return Error();
        if (api == "DonoDuelRogue_LevelSettlement")
        {
            if (req["bFail"]?.GetValueKind() is not (null or JsonValueKind.True or JsonValueKind.False)) return Error();
            var failed = req["bFail"]?.GetValueKind() == JsonValueKind.True;
            if (run.Result != null)
            {
                if (run.EndCatch != 0 && (run.Failed != failed || run.EndRoom != roomId || run.EndCatch != catchId))
                    return Error();
                p.Resend((group, sid) => group == 185 && sid is 5 or 502 or 504);
                return run.Result;
            }
            if (run.Unfinished && !failed || roomId != 0 && room == null) return Error();
            if (!failed && (room == null || run.LastRoom == 0 || roomId != run.LastRoom && !CanVisit(run, room))) return Error();
            if (catchId != Read(502) && catchId != run.LastCatch) return Error();
            // The settlement widget adds this delta to the cards and cash shown for each room.
            var summary = new JsonObject { ["tbHeroCard"] = new JsonArray(), ["tbCash"] = new JsonArray(Cash, 0) };
            run.Failed = failed;
            run.EndRoom = roomId;
            run.EndCatch = catchId;
            run.Result = new JsonObject { ["tbAward"] = summary };
            Set(5, Math.Min(uint.MaxValue - 1, Read(5)) + 1);
            Set(502, 0);
            Set(504, 0);
            if (!failed) OfflineAchievements.RecordDestructibles(p.Player, p.Sync, req);
            OfflineState.Write(p.Player, RogueSlot, run);
            return run.Result;
        }
        if (room == null || run.Result != null) return Error();
        if (req["bUnfinished"]?.GetValueKind() is not (null or JsonValueKind.True or JsonValueKind.False)) return Error();
        var unfinished = req["bUnfinished"]?.GetValueKind() == JsonValueKind.True;
        if (run.LastCatch == catchId && run.LastRoom == roomId && run.RoomResult != null)
        {
            if (unfinished != run.Unfinished) return Error();
            var dropped = (run.RoomResult["tbAward"]?["tbHeroCard"]).Ids().ToHashSet();
            var balance = Cash * 2 + 1;
            p.Resend((group, sid) => group switch
            {
                1 => sid == balance,
                185 => sid < 1001 || dropped.Contains(1 + (sid - 1001) / 10),
                186 => true,
                _ => false
            });
            return run.RoomResult;
        }
        if (run.Unfinished || catchId != Read(502) || !CanVisit(run, room)) return Error();
        var type = room.U("RoomType");
        var phase = room.U("Stage");
        var checkpoint = room.U("CatchID") is > 0 and var configured ? configured : catchId;
        var stage = CatchStages.GetValueOrDefault(checkpoint);
        if (room.U("Point") != 1 && stage.U("Phase") != phase) return Error();
        if (!unfinished && room.U("Point") == 2 && !StartLoop(run, req["tbIdList"])) return Error();
        var pool = Rows(Root + "catch_room_heropool").FirstOrDefault(r => r.U("Phase") == phase && r.U("RoomType") == type);
        var result = new JsonObject();
        if (!unfinished && pool != null)
        {
            var guide = roomId == 5501 && Read(5) == 0 && p.Get(4, Param(21).At(0)) == 0
                ? Rows(Root + "catch_battle").FirstOrDefault(r => r.U("CatchID") == 2 && r["Guide_Reward2"] is JsonArray)
                : null;
            var grant = guide?["Guide_Reward2"].Arrays().Select(c => c.Ids()).ToList() ?? [];
            var money = (guide?["Guide_Reward1"] ?? pool["Currency"]).Ids();
            if (guide == null && pool.U("Number") > 0)
            {
                var option = Row(Root + "initial_option", Read(503));
                var heroes = Rows(Root + "herocard").Where(h => Has(41, h.U("ID")) &&
                    (run.LoopTemplates == null || run.LoopTemplates.Contains(h.U("ID")))).ToArray();
                for (var i = 0; i < pool.U("Number"); i++)
                    grant.Add([PickHero(pool, option, heroes), Roll(pool["StarWeight"]), Roll(pool["QualityWeight"])]);
            }
            if (Read(3) + grant.Count > 350 || grant.Any(c => c is not [_, >= 1 and <= 5, >= 1 and <= 6] || Hero(c[0]) == null))
                return Error();
            var cards = new JsonArray();
            foreach (var card in grant)
            {
                var unique = Add(card[0], card[1], card[2]);
                run.Cards.Add(unique);
                cards.Add(unique);
            }
            var award = new JsonObject { ["tbHeroCard"] = cards };
            if (money is [var currency, > 0 and var amount] && currency == Cash)
            {
                if (guide == null)
                {
                    var bonus = CashSkills.Where(s => Has(91, s.Id)).Sum(s => (long)s.Bonus);
                    amount += (uint)(amount * bonus / 10000);
                }
                RewardGrant.GrantCash(p.Player, p.Sync, currency, amount);
                award["tbCash"] = new JsonArray(currency, amount);
            }
            result["tbAward"] = award;
            CheckCards();
        }
        if (!unfinished && room.U("Point") != 1 && stage.U("Stack") is > 0 and var stack)
            Progress(2, phase, stack);
        if (!unfinished && type is >= 1 and <= 9) Set(520 + type, Read(520 + type) + 1);
        Set(505, (uint)run.Cards.Count);
        Set(502, checkpoint + 1);
        run.LastCatch = catchId;
        run.LastRoom = roomId;
        run.Unfinished = unfinished;
        run.RoomResult = result;
        OfflineState.Write(p.Player, RogueSlot, run);
        return result;
    }

    private bool CanVisit(Exploration run, JsonObject room)
    {
        if (run.LastRoom == 0) return room.U("LevelID") == run.Level;
        var prev = Row(Rooms, run.LastRoom, "LevelID");
        if (prev == null || room.U("Weight") == 0) return false;
        if (prev.U("Point") == 1) return false;
        // The guide and mission gates lead to the same exit as the final loop.
        if (room.U("Point") == 1)
            return prev.U("Guide_Point") > 0 || prev.U("Task_Point") > 0 || prev.U("EndlessPoint") > 0 ||
                prev.U("Stage") == 4 && !CatchStages.ContainsKey(Read(502));
        if (room.U("Point") == 2 && run.LastRoom == run.Level && Received(Param(27).At(0))) return true;
        if (prev.U("Stage") == 4 && room.U("Stage") == 4)
            return room.U("RoomID") == 2 && CatchStages.GetValueOrDefault(Read(502)).U("Phase") == 4;
        return prev.U("GoToNext") == 1
            ? room.U("Stage") == prev.U("Stage") + 1 && room.U("RoomID") == 1
            : room.U("Stage") == prev.U("Stage") && room.U("RoomID") == prev.U("RoomID") + 1;
    }

    private async Task<JsonObject> Spin(Exploration run)
    {
        if (Param(17).Ids() is not [var limit, var price] || Read(504) >= limit || Read(3) >= 350) return Error();
        var id = Pick(Rows(Root + "catch_room_minigame").Select(r => (r.U("ID"), r.U("Weight"))));
        var prize = Row(Root + "catch_room_minigame", id);
        if (prize == null) return Error();
        var result = new JsonObject { ["nAwardId"] = id };
        if (prize.U("RewardType") == 2 && prize["Reward2"].Ids() is [var template, var star, var quality] && Hero(template) != null)
        {
            if (!Pay(price)) return Error();
            var unique = Add(template, star, quality);
            result["nUniqueId"] = unique;
            run.Cards.Add(unique);
            CheckCards();
        }
        else if (prize.U("RewardType") == 1 && prize["Reward1"].Awards() is { Length: > 0 } items)
        {
            if (!Pay(price)) return Error();
            await p.Give(items);
        }
        else return Error();
        Set(504, Read(504) + 1);
        Set(505, (uint)run.Cards.Count);
        OfflineState.Write(p.Player, RogueSlot, run);
        return result;
    }
}
