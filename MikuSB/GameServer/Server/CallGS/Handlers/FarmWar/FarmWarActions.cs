using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Exploration.ExplorationTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.FarmWar;

[CallGSApi("FarmWarLogic_CheckActOpen")]
[CallGSApi("FarmWarLogic_EnterLevel")]
[CallGSApi("FarmWarLogic_LevelFail")]
[CallGSApi("FarmWarLogic_LevelSettlement", Settlement = true)]
[CallGSApi("FarmWarLogic_UpdateFormation")]
[CallGSApi("FarmWarLogic_GetQuestAward")]
[CallGSApi("FarmWarLogic_ActiveGrowNode")]
[CallGSApi("FarmWarLogic_ActiveLimitGrowNode")]
[CallGSApi("FarmWarLogic_ResetGrow")]
[CallGSApi("FarmWarLogic_ResetGrowNode")]
[CallGSApi("FarmWarLogic_ResetLimitGrow")]
[CallGSApi("FarmWarLogic_ResetLimitGrowNode")]
[CallGSApi("FarmWarLogic_SwitchLimitGrowNode")]
internal sealed class FarmWarActions : ExplorationAction
{
    private const uint Slot = 223, Skills = 165, Points = 54;
    private const string File = "farmwar/farmwarout";
    private static readonly ExplorationCache<Dictionary<uint, Dictionary<uint, JsonObject>>> SkillSets = new(() =>
        Rows(File + "_skill").GroupBy(x => x.U("Schedule")).ToDictionary(g => g.Key, g => g.ToDictionary(x => x.U("ID"))));
    private sealed class Schools
    {
        public uint Season { get; set; }
        public HashSet<uint> Ids { get; set; } = [];
    }
    private static bool IsSchool(uint id) => Find("farmwar/Level/FarmWarBuffFaction", id, "FactionId") != null;
    private static IEnumerable<uint> Nodes(JsonObject row, bool limit) =>
        limit ? row["SkillID"].Numbers() : row["Node"].Values().SelectMany(v => v is JsonArray ? v.Numbers() : [v.U()]);
    private static bool Unlocked(Expedition e, JsonObject row)
    {
        var condition = row["UnlockCondition"];
        var level = condition.U("1");
        var skill = condition.U("2");
        return (level == 0 || e.Passed(level)) && (skill == 0 || e.Get(Skills, skill) == 1);
    }

    internal override async Task<JsonNode> Run(Expedition e, string api, JsonObject p, JsonNode? raw)
    {
        e.Index();
        var act = Find(File, e.Get(164, 1)) ?? Latest(File);
        if (act == null) return Bad("ui.TxtNotOpen");
        var season = act.U("ID");
        var tasks = act["TaskID"].Numbers();
        if (api == "FarmWarLogic_CheckActOpen") return e.Open(act, 164, 1, "ID");
        if (api == "FarmWarLogic_GetQuestAward")
            return new JsonObject { ["tbAwardList"] = await e.ClaimQuests(tasks, p["tbIdList"].Numbers()) };
        if (api.Contains("Grow", StringComparison.Ordinal)) return Grow(e, api, p, season, tasks);
        var id = p.U(api == "FarmWarLogic_UpdateFormation" ? "nLevelId" : "nID");
        var level = Find(File + "_level", id);
        var chapter = Rows(File + "_chapter").FirstOrDefault(x => x.U("Schedule") == season &&
            (x["Level"].Numbers().Contains(id) || x["EndlessLevel"].Numbers().Contains(id)));
        if (level == null || chapter == null) return Bad();
        if (api == "FarmWarLogic_UpdateFormation")
        {
            if (p["tbTeam"] is not JsonArray { Count: 2 } team || team[0] is not (JsonArray or JsonObject) ||
                team[1] is not (JsonArray or JsonObject)) return Bad();
            var items = team[0].Numbers();
            var vegetables = team[1].Numbers();
            var slots = act.U("InitialVegSlot");
            if (act["VegSlotSkill"] is JsonObject extra)
                foreach (var kv in extra)
                    if (uint.TryParse(kv.Key, out var slot) && Find(File + "_skill", kv.Value.U()) is { } gate && Unlocked(e, gate))
                        slots = Math.Max(slots, slot);
            if (items.Length > 1 || vegetables.Length > Math.Min(6, slots) || vegetables.Distinct().Count() != vegetables.Length ||
                items.Any(n => Find(File + "_item", n).U("Schedule") != season) ||
                vegetables.Any(n => Find(File + "_plant", n) is not { } plant || plant.U("Schedule") != season ||
                    !Unlocked(e, plant) || level["ForbiddenVeg"].Numbers().Contains(n))) return Bad();
            e.Str(104, id, team);
            return new JsonObject { ["nLevelId"] = id };
        }
        if (api == "FarmWarLogic_EnterLevel")
        {
            if (p.U("nTeamID") == 0 || level["Condition"].U("1") is > 0 and var prior && !e.Passed(prior))
                return Bad("error.condition_limit");
            var item = e.Str(104, id).At(0).At(0).U();
            return e.Begin(Slot, new ExploreRun { Level = id, Team = p.U("nTeamID"), Chapter = season,
                Options = new JsonObject { ["Item"] = item } });
        }
        var fail = api == "FarmWarLogic_LevelFail";
        var run = e.Match(Slot, id, fail ? null : p.U("nSeed"));
        if (run == null || run.Chapter != 0 && run.Chapter != season) return Bad();
        var endless = chapter["EndlessLevel"].Numbers().Contains(id);
        uint school = 0;
        if (!fail && endless && (!uint.TryParse(p["S"]?.ToString(), out school) ||
            !uint.TryParse(p["W"]?.ToString(), out _) || school != 0 && !IsSchool(school))) return Bad();
        OfflineState.Clear(e.Player, Slot);
        foreach (var a in p["F"].Values())
        {
            var key = a.At(0).U();
            if (a.At(1).U() is 1 or 2 && Find(File + "_benefit", key).U("Schedule") == season)
                e.Max(169, key, a.At(1).U());
        }
        var wave = Math.Min(511, p.U("W"));
        var itemId = run.Options?.U("Item") ?? e.Str(104, id).At(0).At(0).U();
        foreach (var q in tasks)
        {
            var row = Find("achievement/activity_quest", q);
            var type = row.U("Type");
            var args = (row?["Param"]).Numbers();
            var value = type switch
            {
                333 => p.U("K"), 329 => p.U("P"), 330 => p.U("U"), 332 => p.U("B"),
                2 when !fail && args.Contains(id) && (!endless || wave >= 3) => 1u,
                383 when !fail && endless && wave >= args.FirstOrDefault() => 1u,
                385 when !fail && args.Contains(itemId) && p.U("I") == itemId => 1u,
                386 when !fail && endless && wave >= args.FirstOrDefault() && school != 0 =>
                    RecordSchool(e, season, school),
                _ => 0u
            };
            if (value > 0) OfflineActivityQuests.RecordGameResult(e.Player, e.Sync, q, value, type != 386);
        }
        if (fail) return new JsonObject();
        var old = e.Get(21, id);
        var first = e.Get(22, id) == 0;
        var best = Math.Max(old & 4095, Math.Min(100, p.U("H")));
        var waves = Math.Max((old >> 12) & 511, wave);
        e.Set(21, id, (old & 0xffe00000) | best | (waves << 12));
        e.RecordClear(id);
        return new JsonObject
        {
            ["tbNewPlant"] = first && level["UnlockPlant"] is JsonArray plants ? plants.DeepClone() : new JsonArray(),
            ["tbAward"] = first ? await e.Grant(level["Rewards"].Items()) : new JsonArray()
        };
    }

    // One research direction per run, shared by both endless maps. Keep old valid IDs on upgrade.
    private static uint RecordSchool(Expedition e, uint season, uint school)
    {
        var schools = OfflineState.Read<Schools>(e.Player, 224);
        if (schools.Season != 0 && schools.Season != season) schools.Ids.Clear();
        var removed = schools.Ids.RemoveWhere(id => !IsSchool(id));
        if (schools.Ids.Add(school) || schools.Season != season || removed != 0)
        {
            schools.Season = season;
            OfflineState.Write(e.Player, 224, schools);
        }
        return (uint)schools.Ids.Count;
    }

    private static JsonObject Grow(Expedition e, string api, JsonObject p, uint season, uint[] tasks)
    {
        var limit = api.Contains("Limit", StringComparison.Ordinal);
        var groups = Rows(File + (limit ? "_extreme" : "_develop")).Where(x => x.U("Schedule") == season).ToArray();
        if (!SkillSets.Value.TryGetValue(season, out var skills)) return Bad();
        var id = p.U("nId");
        var key = p.U("nSkillId");
        var bulk = api is "FarmWarLogic_ResetGrow" or "FarmWarLogic_ResetLimitGrow";
        var selected = groups.Where(row => bulk ? limit || row.U("VegOrNot") == p.U("nType") : row.U("ID") == id)
            .SelectMany(row => Nodes(row, limit)).Where(skills.ContainsKey).Distinct().ToArray();
        if (bulk && id != season || selected.Length == 0) return Bad();
        if (api == "FarmWarLogic_SwitchLimitGrowNode")
        {
            if (selected.Length != 2 || selected.Count(n => e.Get(Skills, n) == 1) != 1) return Bad();
            var current = selected.First(n => e.Get(Skills, n) == 1);
            key = selected.First(n => n != current);
            if (!Unlocked(e, skills[key]) || skills[current].U("ActiveCos") != skills[key].U("ActiveCos")) return Bad();
            e.Set(Skills, current, 0);
            e.Set(Skills, key, 1);
        }
        else if (api.Contains("_Active", StringComparison.Ordinal))
        {
            if (!selected.Contains(key) || e.Get(Skills, key) != 0 || !Unlocked(e, skills[key]) ||
                limit && selected.Any(n => e.Get(Skills, n) == 1) ||
                !RewardGrant.TryConsumeCash(e.Player, e.Sync, Points, skills[key].U("ActiveCos"))) return Bad("error.condition_limit");
            e.Set(Skills, key, 1);
        }
        else
        {
            var remove = selected.Where(n => (bulk || n == key) && e.Get(Skills, n) == 1).ToHashSet();
            if (remove.Count == 0 || skills.Values.Any(x => e.Get(Skills, x.U("ID")) == 1 &&
                !remove.Contains(x.U("ID")) && remove.Contains(x["UnlockCondition"].U("2")))) return Bad();
            var refund = (uint)remove.Sum(n => (long)skills[n].U("ActiveCos"));
            foreach (var n in remove) e.Set(Skills, n, 0);
            RewardGrant.GrantCash(e.Player, e.Sync, Points, refund);
        }
        var active = (uint)groups.SelectMany(row => Nodes(row, limit)).Distinct().Count(n => skills.ContainsKey(n) && e.Get(Skills, n) == 1);
        foreach (var q in tasks)
            if (Find("achievement/activity_quest", q).U("Type") == (limit ? 384 : 331) && e.Get(7, q) >> 1 < active)
                OfflineActivityQuests.RecordGameResult(e.Player, e.Sync, q, active);
        return new JsonObject { ["nId"] = id, ["nSkillId"] = key };
    }
}
