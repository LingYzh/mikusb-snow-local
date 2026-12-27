using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Activity;
using static MikuSB.GameServer.Game.Activity.LocalTables;
using static MikuSB.GameServer.Server.CallGS.ScriptRequest;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Rmol;

// Read only the published AI session. The separate online level and the test map
// have definitions in the same table, but neither belongs to the solo curriculum.
internal sealed class RmolTables
{
    private const string Root = "_Mod/RMOL/";
    internal readonly JsonObject? Session = Rows(Root + "config/main").SingleOrDefault(x => Value(x,"ID") == 1);
    internal readonly Dictionary<uint,JsonObject> Levels = Index("def/04_levels");
    internal readonly Dictionary<uint,JsonObject> Girls = Index("def/02_npcs");
    internal readonly Dictionary<uint,JsonObject> Skills = Index("def/03_skills");
    internal readonly JsonObject[] Growth = Rows(Root + "config/grow").Where(x => Value(x,"SessionID") == 1)
        .OrderBy(x => Value(x,"Level")).ToArray();
    internal readonly JsonObject[] Missions = Rows("dlc/dlc_mission").Where(x => Value(x,"GroupID") == 126).ToArray();
    internal readonly uint[] Normal, Challenge, Tasks, Weekly;
    internal readonly bool Ready;
    internal readonly uint MaxExp;

    private static Dictionary<uint,JsonObject> Index(string name) => Rows(Root + name).ToDictionary(x => Value(x,"Id"));
    internal RmolTables()
    {
        Normal = Numbers(Session?["NormalLevels"]);
        Challenge = Numbers(Session?["ChallengeLevels"]);
        Weekly = Numbers(Session?["WeeklyTasks"]);
        Tasks = Numbers(Session?["Tasks"]).Concat(Weekly).ToArray();
        if (Session == null || Normal.Length != 9 || Challenge.Length != 8 || Growth.Length != 30 ||
            Tasks.Length != 23 || Weekly.Length != 1 || Tasks.Distinct().Count() != Tasks.Length ||
            !Normal.Concat(Challenge).All(id => Levels.TryGetValue(id, out var row) &&
                Value(row,"OnlineId") == 0 && Value(row,"MapId") > 0 && Girls.ContainsKey(Value(row,"AIId"))) ||
            Normal.Concat(Challenge).Distinct().Count() != Normal.Length + Challenge.Length ||
            !Rows("item/templates/others").Any(x => Value(x,"Genre") == 4 && Value(x,"Detail") == 1 &&
                Value(x,"Particular") == 30 && Value(x,"Level") == 1 && Text(x["LuaType"]) == "rmolexp")) return;
        ulong sum = 0;
        for (var i = 0; i < Growth.Length; ++i)
        {
            if (Value(Growth[i],"Level") != i + 1) return;
            var needed = Value(Growth[i],"NextLevelEXP");
            if ((i == Growth.Length - 1) != (needed == 0)) return;
            sum += needed;
        }
        if (sum > uint.MaxValue) return;
        MaxExp = (uint)sum;
        Ready = true;
    }

    internal uint GrowLevel(uint exp)
    {
        foreach (var row in Growth)
        {
            var step = Value(row,"NextLevelEXP");
            if (step == 0 || exp < step) return Value(row,"Level");
            exp -= step;
        }
        return 0;
    }

    internal static uint Exp(uint[] reward) => reward is [4,1,30,1,var n] ? n : 0;
    internal static JsonArray Reward(uint n) => new(4,1,30,1,n);
}
