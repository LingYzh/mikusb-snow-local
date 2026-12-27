using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Exploration.ExplorationTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.AlienDefense;

[CallGSApi("AlienDefense_CheckOpenAct")]
[CallGSApi("AlienDefense_EnterLevel")]
[CallGSApi("AlienDefense_LevelFail")]
[CallGSApi("AlienDefense_LevelSettlement", Settlement = true)]
[CallGSApi("AlienDefense_GetQuestAward")]
[CallGSApi("AlienDefense_GetScoreAward")]
[CallGSApi("AlienDefense_SaveFightGirl")]
[CallGSApi("AlienDefense_SaveFightPal")]
[CallGSApi("AlienDefense_SetPalFlag")]
[CallGSApi("AlienDefense_UpgradeSkill")]
internal sealed class AlienDefenseActions : ExplorationAction
{
    private const uint G = 143, Slot = 220;
    private const string Dir = "dlc/AlienDefense/";
    private static readonly string[] PaidSkills = ["ExtraPassive02", "ExtraPassive03", "ExtraPassive04"];
    private static uint[] Quests(JsonObject config) => new[] { "DailyMission", "WeeklyMission", "NormalMission" }
        .SelectMany(k => config[k].Numbers()).ToArray();
    private static uint[] Levels(JsonObject act) => act["LevelList"].Values().SelectMany(a => a.Numbers()).ToArray();

    internal static JsonObject Open(Expedition e)
    {
        var act = Find(Dir + "alienlist", e.Get(G, 1), "Id") ?? Latest(Dir + "alienlist");
        var result = e.Open(act, G, 1);
        if (act != null) Unlock(e, act, null);
        return result;
    }

    internal override async Task<JsonNode> Run(Expedition e, string api, JsonObject p, JsonNode? raw)
    {
        e.Index();
        if (api == "AlienDefense_CheckOpenAct") return Open(e);
        var season = e.Get(G, 1);
        var act = Find(Dir + "alienlist", season, "Id");
        if (act == null) return Bad("ui.TxtNotOpen");
        var level = p.U("nID");
        var id = p.U("nPalIdx");
        var girl = p.U("nGirlId");
        var pals = Rows(Dir + "aliendefense_pal_main").Where(x => x.U("SeasonID") == season && x.U("Id") <= 20).ToArray();
        JsonObject result = new();
        switch (api)
        {
            case "AlienDefense_SaveFightPal":
                var list = p["tbPalIdx"];
                if (list is not (JsonArray { Count: <= 2 } or JsonObject { Count: 0 }) ||
                    list.Values().Any(x => !ValidCount(x))) return Bad();
                var team = list.Numbers();
                var slots = new[] { act.U("Blank1"), act.U("Blank2") }.Where(n => n > 0).ToArray();
                if (team.Where(n => n > 0).Distinct().Count() != team.Count(n => n > 0) ||
                    slots.Length > 0 && team.Count(n => n > 0) > slots.Count(e.Passed) ||
                    team.Any(n => n != 0 && (!pals.Any(x => x.U("Id") == n && x.U("Pal_Type") == 1) ||
                        (e.Get(G, 251 + n) & 1) == 0))) return Bad();
                e.Set(G, 5, team.ElementAtOrDefault(0) | (team.ElementAtOrDefault(1) << 16));
                break;
            case "AlienDefense_SaveFightGirl":
                if (!ValidCount(p["nGirlId"]) || girl > 10 || girl != 0 && (e.Get(G, 551 + girl) & 1) == 0) return Bad();
                e.Set(G, 7, girl);
                break;
            case "AlienDefense_SetPalFlag":
                if (raw is not JsonArray { Count: > 0 } flags || flags.Any(f => f.U("nIdx") is 0 or > 20 || f.U("nType") is 0 or > 3))
                    return Bad();
                foreach (var f in flags.OfType<JsonObject>())
                {
                    var sid = (f["bGirl"].Yes() ? 551u : 251u) + f.U("nIdx");
                    e.Set(G, sid, e.Get(G, sid) & ~(1u << ((int)f.U("nType") * 2 - 1)));
                }
                break;
            case "AlienDefense_UpgradeSkill":
                var skill = p.U("nSkillIdx");
                var pal = pals.FirstOrDefault(x => x.U("Id") == id);
                if (pal == null || skill is 0 or > 3 || (e.Get(G, 251 + id) & 1) == 0) return Bad();
                var key = PaidSkills[skill - 1];
                var shift = (int)(skill - 1) * 4;
                var rank = e.Get(G, 301 + id) >> shift & 15;
                var prices = MilestonesForSkill(pal[key + "Cost"]);
                if (rank >= pal[key].Numbers().Length) return Bad();
                var (cash, amount) = rank < prices.Length ? prices[rank]
                    : rank == 1 && prices.Length == 1 ? (prices[0].Item1, SecondRank.Value.GetValueOrDefault(season))
                    : (0u, 0u);
                if (cash == 0 || amount == 0 || !RewardGrant.TryConsumeCash(e.Player, e.Sync, cash, amount)) return Bad("tip.not_material");
                e.Add(G, 301 + id, 1u << shift);
                RefreshQuests(e, act, pals);
                result["nPalIdx"] = id;
                result["nSkillIdx"] = skill;
                break;
            case "AlienDefense_GetScoreAward":
                var index = p.U("nIdx");
                if (index == 0 && p["nIdx"]?.ToString() != "-1") return Bad();
                List<uint[]> rewards = [];
                foreach (var row in Rows(Dir + "alienaward").Where(x => x.U("SeasonID") == season))
                {
                    uint n = row.U("Index"), sid = n <= 30 ? 3u : 4u;
                    if (n is 0 or > 60 || index != 0 && index != n || row.U("NeedScore") > e.Get(G, 2)) continue;
                    var mask = 1u << (int)((n - 1) % 30 + 1);
                    if ((e.Get(G, sid) & mask) != 0) continue;
                    e.Set(G, sid, e.Get(G, sid) | mask);
                    rewards.AddRange(row["ScoreAward"].Items());
                }
                result["tbAward"] = await e.Grant(rewards);
                break;
            case "AlienDefense_GetQuestAward":
                result["tbAwardList"] = await e.ClaimQuests(Quests(act), p["tbIdList"].Numbers());
                break;
            case "AlienDefense_LevelFail":
                return e.Fail(Slot, OfflineState.Read<ExploreRun>(e.Player, Slot).Level);
            default:
                var cfg = Find(Dir + "aliendefense_level", level);
                var levels = Levels(act);
                var idx = Array.IndexOf(levels, level);
                if (idx < 0 || cfg == null) return Bad();
                if (api == "AlienDefense_EnterLevel")
                {
                    if (!e.Unlocked(cfg)) return Bad("error.condition_limit");
                    return e.Begin(Slot, new ExploreRun { Level = level, Team = e.Get(G, 5), Chapter = e.Get(G, 7) });
                }
                var run = e.Match(Slot, level, p.U("nSeed"));
                if (run == null) return Bad();
                OfflineState.Clear(e.Player, Slot);
                var type = cfg.U("LevelType");
                var score = Math.Min(p.U("nScore"), cfg.U("Scorelimit"));
                var wave = Math.Min(65535, p.U("nWave"));
                e.Pass(level);
                if (type == 3)
                {
                    var best = e.Get(G, 6);
                    e.Add(G, 2, score);
                    e.Set(G, 6, Math.Max(score, best & 65535) | Math.Max(wave, best >> 16) << 16);
                }
                // EndlessTDMgr.AddSkill stores the pal index, not the ability template, in CurSkillList.
                // GetSettlementSkillInfo includes zero kills and can include pals picked up during play.
                var kills = p["tbKillInfo"];
                foreach (var unit in pals)
                {
                    var n = unit.U("Id");
                    if (unit.U("Pal_Type") == 2 || (e.Get(G, 251 + n) & 1) == 0) continue;
                    var count = KillEntry(kills, n);
                    if (n != (run.Team & 65535) && n != (run.Team >> 16) && !ValidCount(count)) continue;
                    Increment(e, idx, n, false);
                    // Older offline callers keyed startup pals by their ability template.
                    e.Add(G, 10 + n + (type - 1) * 20, (count ?? KillEntry(kills, unit.U("Skill"))).U());
                }
                if (run.Chapter is > 0 and <= 10)
                {
                    Increment(e, idx, run.Chapter, true);
                    e.Add(G, 351 + run.Chapter + (type - 1) * 10, p.U("nGirlKillNum"));
                    e.Add(G, 600 + run.Chapter, p.U("nGirlSkillNum"));
                }
                // EndlessTDMgr.CheckCombineSkill requires the full roster before the battle.
                // A clear that unlocks the final pal cannot retroactively summon an escort.
                var chainUnlocked = pals.Where(x => x.U("Pal_Type") == 1).All(x => (e.Get(G, 251 + x.U("Id")) & 1) != 0);
                Unlock(e, act, result);
                foreach (var q in Quests(act))
                {
                    var task = Find("achievement/activity_quest", q);
                    var param = task?["Param"].At(0).U() ?? 0;
                    var progress = task.U("Type") switch
                    {
                        2 when param == level => 1u,
                        296 when param == type => 1u,
                        _ => 0u
                    };
                    if (progress > 0) OfflineActivityQuests.RecordGameResult(e.Player, e.Sync, q, progress, true);
                }
                RefreshQuests(e, act, pals, chainUnlocked ? kills : null);
                result["nScore"] = score;
                result["nWave"] = wave;
                break;
        }
        return result;
    }

    private sealed class Support { public uint Summoned { get; set; } }
    private static bool ValidCount(JsonNode? value) => value is JsonValue && uint.TryParse(value.ToString(), out _);
    private static JsonNode? KillEntry(JsonNode? kills, uint id) =>
        kills is JsonObject map ? map[id.ToString()] : kills.At((int)id - 1);

    private static void RefreshQuests(Expedition e, JsonObject act, JsonObject[] pals, JsonNode? kills = null)
    {
        var season = act.U("Id");
        var girls = Rows(Dir + "aliendefense_girl").Where(x => x.U("SeasonID") == season)
            .Select(x => e.Get(G, 551 + x.U("Id"))).ToArray();
        var normal = pals.Where(x => x.U("Pal_Type") == 1).ToArray();
        uint SkillLevel(uint id)
        {
            var ranks = e.Get(G, 301 + id);
            return (ranks & 15) + ((ranks >> 4) & 15) + ((ranks >> 8) & 15);
        }
        uint PaidSlots(uint id)
        {
            var ranks = e.Get(G, 301 + id);
            uint count = 0;
            for (int shift = 0; shift < 12; shift += 4)
                if (((ranks >> shift) & 15) != 0) count++;
            return count;
        }
        // GetPalPassiveSkill includes bought skills. The team widget counts an unlocked
        // paid slot once, irrespective of its upgrade rank, plus each listed extra skill.
        uint strongCount = 0, passiveCount = 0, allCount = 0;
        foreach (var unit in normal)
        {
            var id = unit.U("Id");
            var state = e.Get(G, 251 + id);
            if ((state & 1) == 0) continue;
            var strong = unit["ExtraUpgrade01"] is JsonArray { Count: > 0 };
            var passive = unit["ExtraPassive01"] is JsonArray { Count: > 0 };
            var paid = PaidSlots(id);
            if (strong && (state & 4) != 0) strongCount++;
            if (passive && (state & 16) != 0 || paid > 0) passiveCount++;
            if ((strong || passive || paid > 0) && (!strong || (state & 4) != 0) &&
                (!passive || (state & 16) != 0) && paid == PaidSkills.Count(key => unit[key] is JsonArray { Count: > 0 }))
                allCount++;
        }
        uint girlLevel(uint state) => (state & 21) == 21 ? 3u : (state & 5) == 5 ? 2u : state & 1;
        var combined = Rows(Dir + "aliendefense_pal_main")
            .Where(x => x.U("SeasonID") == season && x.U("Pal_Type") == 3).ToArray();
        var previous = OfflineState.Read<Support>(e.Player, 227).Summoned;
        var summoned = previous;
        foreach (var unit in combined)
        {
            var id = unit.U("Id");
            if (id is < 51 or > 55 || !ValidCount(KillEntry(kills, id))) continue;
            var pair = normal.Where(x => x.U("CombineID") == id).ToArray();
            if (pair.Length >= 2 && pair.All(x => (e.Get(G, 251 + x.U("Id")) & 1) != 0))
                summoned |= 1u << (int)(id - 51);
        }
        if (summoned != previous) OfflineState.Write(e.Player, 227, new Support { Summoned = summoned });
        foreach (var q in Quests(act))
        {
            var task = Find("achievement/activity_quest", q);
            var param = task?["Param"].At(0).U() ?? 0;
            uint progress = task.U("Type") switch
            {
                258 => (uint)normal.Count(x => x["Condition"] is JsonArray { Count: > 0 } && (e.Get(G, 251 + x.U("Id")) & 1) != 0),
                259 when param == 1 => strongCount,
                259 when param == 2 => passiveCount,
                260 => allCount,
                340 => PaidSlots(param),
                341 => (uint)girls.Count(state => girlLevel(state) >= param),
                397 => (uint)System.Numerics.BitOperations.PopCount(summoned),
                398 => (uint)normal.Where(x => x.U("CombineID") != 0).GroupBy(x => x.U("CombineID"))
                    .Count(pair => pair.Count() >= 2 && pair.All(x => SkillLevel(x.U("Id")) >= param)),
                _ => 0
            };
            if (progress > (e.Get(7, q) >> 1)) OfflineActivityQuests.RecordGameResult(e.Player, e.Sync, q, progress);
        }
    }

    private static (uint, uint)[] MilestonesForSkill(JsonNode? node) => node is JsonObject map
        ? map.Select(x => (uint.TryParse(x.Key, out var id) ? id : 0, x.Value.U())).ToArray()
        : node.Values().Select(x => (x.At(0).U(), x.At(1).U())).ToArray();

    // The export kept one cash entry per slot, including both two-rank slots.
    // Keep the existing first purchase. Use the single-rank price for each missing
    // upgrade only where spending the whole season's medal budget balances exactly.
    private static readonly ExplorationCache<Dictionary<uint, uint>> SecondRank = new(() =>
        Rows(Dir + "alienlist").ToDictionary(a => a.U("Id"), LocalSecondPrice));

    private static uint LocalSecondPrice(JsonObject act)
    {
        var season = act.U("Id");
        var cash = act.U("CashID");
        var pals = Rows(Dir + "aliendefense_pal_main").Where(x => x.U("SeasonID") == season &&
            x.U("Id") is > 0 and <= 20).ToArray();
        if (cash == 0 || pals.Length == 0 || pals.Select(x => x.U("Id")).Distinct().Count() != pals.Length) return 0;
        var currency = cash.ToString();
        var single = pals[0]["ExtraPassive02Cost"].U(currency);
        var first = pals[0]["ExtraPassive03Cost"].U(currency);
        if (single == 0 || first == 0) return 0;
        foreach (var pal in pals)
        foreach (var key in PaidSkills)
        {
            var one = key == "ExtraPassive02";
            if (pal[key] is not JsonArray skills || skills.Count != (one ? 1 : 2) ||
                skills.Any(id => id.U() == 0) || pal[key + "Cost"] is not JsonObject { Count: 1 } cost ||
                cost.U(currency) != (one ? single : first)) return 0;
        }
        bool Medal(uint[] item) => RewardGrant.CashId(GameResourceTemplateId.FromGdpl(item)) == cash;
        if (Quests(act).Any(q => Find("achievement/activity_quest", q)?["Rewards"].Items().Any(Medal) == true)) return 0;
        var awards = Rows(Dir + "alienaward").Where(x => x.U("SeasonID") == season).ToArray();
        if (awards.Any(a => a.U("Index") is 0 or > 60) || awards.Select(a => a.U("Index")).Distinct().Count() != awards.Length)
            return 0;
        var budget = awards.SelectMany(a => a["ScoreAward"].Items()).Where(Medal)
            .Sum(item => item.Length == 4 ? 1L : item[4]);
        return budget == pals.Length * (3L * single + 2L * first) ? single : 0;
    }

    private static (uint Sid, int Shift) Position(int index, uint id, bool girl) =>
        ((girl ? 451u : 111u) + (uint)index * (girl ? 3u : 5u) + id / 4, (int)((id - 1) % 4 * 8));
    private static void Increment(Expedition e, int index, uint id, bool girl)
    {
        var (sid, shift) = Position(index, id, girl);
        if (((e.Get(G, sid) >> shift) & 255) < 255) e.Add(G, sid, 1u << shift);
    }
    private static void Unlock(Expedition e, JsonObject act, JsonObject? result)
    {
        var levels = Levels(act);
        var season = act.U("Id");
        foreach (var girl in new[] { false, true })
        {
            var list = new JsonArray();
            var file = Dir + (girl ? "aliendefense_girl" : "aliendefense_pal_main");
            foreach (var cfg in Rows(file).Where(x => x.U("SeasonID") == season && x.U("Id") is > 0 and <= 20))
            {
                var id = cfg.U("Id");
                var sid = (girl ? 551u : 251u) + id;
                uint Pass(uint level)
                {
                    int i = Array.IndexOf(levels, level);
                    if (i < 0) return 0;
                    var pos = Position(i, id, girl);
                    return (e.Get(G, pos.Sid) >> pos.Shift) & 255;
                }
                bool Met(JsonNode? node)
                {
                    var a = node.Numbers();
                    return a switch
                    {
                        [] => true,
                        [1, var level, var count, 1] => Pass(level) >= count,
                        [1, var level, var count, ..] => e.Get(22, level) >= count,
                        [2, var type, var count] => Enumerable.Range(1, 5).Where(t => type == 0 || t == type)
                            .Sum(t => (long)e.Get(G, (girl ? 351u : 10u) + id + (uint)(t - 1) * (girl ? 10u : 20u))) >= count,
                        [3, var type, var count] => act["LevelList"].At((int)type - 1).Numbers().Sum(l => (long)Pass(l)) >= count,
                        [4, var count] => girl && e.Get(G, 600 + id) >= count,
                        _ => false
                    };
                }
                var value = e.Get(G, sid);
                if ((value & 1) == 0 && Met(cfg["Condition"]))
                {
                    value |= 3;
                    list.Add(id);
                }
                if ((value & 1) != 0)
                {
                    var first = cfg[girl ? "SkillCondition1" : "ExtraUpgrade01Condition"];
                    var second = cfg[girl ? "SkillCondition2" : "ExtraPassive01Condition"];
                    if ((value & 4) == 0 && first is JsonArray && Met(first)) value |= 12;
                    if ((value & 16) == 0 && second is JsonArray && Met(second)) value |= 48;
                }
                e.Set(G, sid, value);
            }
            if (result != null) result[girl ? "tbUnlockGirl" : "tbUnlockPal"] = list;
        }
    }
}
