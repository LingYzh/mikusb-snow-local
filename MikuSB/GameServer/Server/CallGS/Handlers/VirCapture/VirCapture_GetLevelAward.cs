using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Exploration.ExplorationTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.VirCapture;

[CallGSApi("VirCapture_GetLevelAward")]
internal sealed class VirCapture_GetLevelAward : ExplorationAction
{
    internal override async Task<JsonNode> Run(Expedition e, string api, JsonObject p, JsonNode? raw)
    {
        var awards = new JsonArray();
        if (p.ContainsKey("nId") && p.U("nId") != e.Get(128, 1)) return Bad();
        var max = e.Get(128, 3);
        e.Index();
        foreach (var level in p["tbIdList"].Numbers().Distinct().Order())
        {
            var sid = 101 + level / 30;
            var bit = 1u << (int)(level % 30);
            if (level == 0 || level > max || sid > 120 || (e.Get(128, sid) & bit) != 0) continue;
            var row = Find("dlc/vircapture/levellist", level, "Level");
            if (row == null || row["Rewards"].Items() is not { Length: > 0 } items) continue;
            e.Set(128, sid, e.Get(128, sid) | bit);
            // VirCapture:MergeItems iterates a list of reward bundles, one bundle per level.
            awards.Add(await e.Grant(items));
        }
        return new JsonObject { ["tbAwardList"] = awards };
    }
}
