using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Festival;
using MikuSB.GameServer.Game.Player;
using static MikuSB.GameServer.Game.Festival.FestivalData;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Boss;

// The legacy activity remains the current one. Archived terms use their original,
// non-overlapping level keys in group 26, without replacing the current unlocks.
internal sealed class SeasonHistory
{
    private const uint Slot = 525;
    private const string Root = "challenge/seasonboss/";
    internal sealed class Selection
    {
        public uint Dlc { get; init; }
        public uint Act { get; init; }
        public uint Term { get; init; }
        public uint Visit { get; init; }
        internal bool Current => Act == 11 && Term == 2;
    }

    private static readonly Lazy<Dictionary<(uint, uint), JsonObject[]>> Catalog = new(Load);
    private static Dictionary<(uint, uint), JsonObject[]> Load()
    {
        var result = new Dictionary<(uint, uint), JsonObject[]>();
        // 24-26 route to DungeonsSeasonBoss in FunConfigID.Online in their main widgets.
        // Later DLCs must explicitly define Teamboss in DlcFuncConfId.
        uint[] dlcs = [24, 25, 26, 27, 28, 30, 31, 32, 33, 35, 36];
        for (uint act = 1; act <= dlcs.Length; act++)
        {
            var dlc = dlcs[act - 1];
            var source = Row("dlc/dlc_activities", dlc);
            if (source?["MainUI"]?.ToString() != $"Dlc{dlc}Main") continue;
            if (dlc >= 27 && !(source["DlcFuncConfId"]?.ToString() ?? "").Trim('{','}')
                .Split(',', StringSplitOptions.TrimEntries).Contains($"Teamboss={act}")) continue;
            for (uint term = 1; term <= 2; term++)
            {
                var zones = Rows(Root + "seasonlist").Where(row =>
                    row.U("ActID") == act && row.U("TermID") == term).OrderBy(row => row.U("ZoneID")).ToArray();
                if (zones.Length != 2 || zones[0].U("ZoneID") != 1 || zones[1].U("ZoneID") != 2 ||
                    zones.Any(z => z["LevelList"].Ids().Length != 5) ||
                    zones.SelectMany(z => z["LevelList"].Ids()).Distinct().Count(ValidLevel) != 10) continue;
                result[(dlc, term)] = zones;
            }
        }
        return result;
    }

    private static bool ValidLevel(uint id)
    {
        var desc = Row(Root+"seasonleveldes", id);
        var stage = Row(Root+"seasonlevel", desc.U("LevelID"), "LevelID");
        var map = Row("map/map", stage.U("MapID"));
        return map?["Type"]?.ToString() == "0" &&
            stage?["TaskPath"]?.ToString().StartsWith("SeasonBoss/", StringComparison.Ordinal) == true &&
            map?["LuaClass"]?.ToString() == "FightMap" &&
            map["MapPath"]?.ToString().StartsWith("SeasonBoss/", StringComparison.Ordinal) == true;
    }

    private static JsonObject[]? Resolve(FestivalPlayer p, JsonObject req)
    {
        var dlc = req.U("nLocalDlc");
        if (req.U("nLocalSeason") != 1 || p.Get(15,1) != dlc || !Catalog.Value.TryGetValue((dlc,req.U("nLocalTerm")),out var zones)
            || zones[0].U("ActID") != req.U("nLocalAct")) return null;
        return zones;
    }

    internal static bool Tagged(JsonObject req) => req.ContainsKey("nLocalSeason") || req.ContainsKey("nLocalDlc") ||
        req.ContainsKey("nLocalTerm") || req.ContainsKey("nLocalAct") || req.ContainsKey("nLocalVisit");

    internal static void UseDefault(FestivalPlayer p)
    {
        if (p.Str(OfflineState.ServerGroup, Slot) != null) OfflineState.Clear(p.Player, Slot);
    }

    internal static JsonObject Open(FestivalPlayer p, JsonObject req)
    {
        var request = req.U("nLocalRequest");
        var result = new JsonObject { ["nLocalSeason"] = 1, ["nLocalRequest"] = request };
        if (request == 0 || Resolve(p,req) is not { } zones)
        {
            result["err"] = "error.BadParam";
            return result;
        }

        var dlc = req.U("nLocalDlc");
        var act = zones[0].U("ActID");
        var term = zones[0].U("TermID");
        var saved = OfflineState.ReadLedger<Selection>(p.Player, Slot);
        if (saved.Dlc != dlc || saved.Act != act || saved.Term != term || saved.Visit == 0)
        {
            saved = new Selection { Dlc = dlc, Act = act, Term = term, Visit = NewSeed() };
            OfflineState.Write(p.Player, Slot, saved);
        }
        result["nLocalVisit"] = saved.Visit;
        result["nLocalDlc"] = dlc;
        result["nLocalAct"] = act;
        result["nLocalTerm"] = term;
        result["bLocalPractice"] = act != 11;
        var entries = new JsonArray();
        foreach (var zone in zones)
        {
            var tasks = new JsonArray();
            for (uint diff = 1; diff <= 5; diff++) tasks.Add(Task(zone, diff));
            entries.Add(new JsonObject { ["nZoneID"] = zone.U("ZoneID"),
                ["tbLevels"] = zone["LevelList"]!.DeepClone(), ["tbTasks"] = tasks });
        }
        result["tbLocalZones"] = entries;
        return result;
    }

    internal static bool Match(FestivalPlayer p, JsonObject req, out Selection? selection, out JsonObject[] zones)
    {
        selection = null;
        zones = [];
        if (!Tagged(req)) return p.Str(OfflineState.ServerGroup,Slot) == null;
        if (Resolve(p,req) is not { } rows) return false;
        var current = OfflineState.ReadLedger<Selection>(p.Player, Slot);
        if (current.Visit == 0 || current.Visit != req.U("nLocalVisit") || current.Dlc != req.U("nLocalDlc") ||
            current.Act != req.U("nLocalAct") || current.Term != req.U("nLocalTerm")) return false;
        selection = current;
        zones = rows;
        return true;
    }

    // Task numbers recur in every old season. Only an exact quest parameter
    // matching the selected zone and difficulty can advance or pay a mission.
    internal static uint Task(JsonObject zone, uint difficulty)
    {
        if (zone.U("ActID") != 11 || difficulty is < 1 or > 5) return 0;
        var index = (int)difficulty - 1;
        var id = zone["TaskID"].At(index);
        var level = zone["LevelList"].At(index);
        return OfflineActivityQuests.Parameters(id) is [var target] && target == level &&
            OfflineActivityQuests.HasReward(id) ? id : 0;
    }

    internal static bool CanClaim(JsonObject[] zones, JsonObject req)
    {
        if (zones[0].U("ActID") != 11 || req["tbTaskID"] is not JsonArray { Count: > 0 } tasks) return false;
        var allowed = zones.SelectMany(z => Enumerable.Range(1,5).Select(diff => Task(z,(uint)diff)))
            .Where(t => t != 0).ToHashSet();
        return tasks.All(id => allowed.Contains(id.Num()));
    }

    internal static bool CanEnter(FestivalPlayer p, Selection selected, JsonObject zone, uint diff, uint team)
    {
        var side = zone.U("ZoneID");
        if (team != 22 + side || diff is < 1 or > 5) return false;
        bool Passed(uint n) => uint.TryParse(p.Str(26, 106 + 10 * zone["LevelList"].At((int)n - 1)),out var wins) && wins > 0;
        if (diff < 5 && Passed(diff)) return false;
        if (diff == 1) return true;
        if (selected.Current)
        {
            var packed = p.Get(18,3);
            var unlocked = side == 1 ? packed / 100 : packed % 100;
            if (unlocked >= diff - 1 || diff < 5 && (p.Get(18,5+side) >> 16) == 5) return true;
        }
        for (var i=diff-1; i<=5; i++) if (Passed(i)) return true;
        return false;
    }
}
