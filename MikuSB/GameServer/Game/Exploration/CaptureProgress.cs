using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Exploration.ExplorationTables;

namespace MikuSB.GameServer.Game.Exploration;

internal static class CaptureProgress
{
    private const uint G = 128;
    internal static void AddExperience(Expedition e, uint amount)
    {
        var level = Math.Max(1, e.Get(G, 3));
        var current = Find("dlc/vircapture/levellist", level, "Level");
        if (current == null || amount == 0 || Find("dlc/vircapture/levellist", level + 1, "Level") == null) return;

        var dayLimit = Find("dlc/vircapture/timelist", e.Get(G, 1), "Id").U("MaxExp");
        var remaining = dayLimit == 0 ? uint.MaxValue : Math.Max(0L, (long)dayLimit - e.Get(G, 8));
        var gain = (uint)Math.Min(remaining, Math.Floor(amount * Math.Max(1, current["ExpUp"].Number())));
        if (gain == 0) return;
        ulong exp = (ulong)e.Get(G, 2) + gain;
        while (current.U("Exp") is > 0 and var needed && exp >= needed)
        {
            var next = Find("dlc/vircapture/levellist", level + 1, "Level");
            if (next == null) break;
            exp -= needed;
            level++;
            current = next;
        }
        var maxed = Find("dlc/vircapture/levellist", level + 1, "Level") == null;
        e.Set(G, 2, maxed ? current.U("Exp") : (uint)Math.Min(uint.MaxValue, exp));
        e.Set(G, 3, level);
        e.Add(G, 8, gain);
        ExplorationMissions.Record(e, 204, level, maximum: true);
    }
}
