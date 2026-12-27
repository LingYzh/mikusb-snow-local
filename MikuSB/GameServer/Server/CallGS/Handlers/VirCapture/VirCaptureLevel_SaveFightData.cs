using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Exploration.ExplorationTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.VirCapture;

[CallGSApi("VirCaptureLevel_SaveFightData")]
internal sealed class VirCaptureLevel_SaveFightData : ExplorationAction
{
    internal override async Task<JsonNode> Run(Expedition e, string api, JsonObject p, JsonNode? raw)
    {
        var map = p.U("nLevelID");
        var point = p.U("nRegionId");
        var slot = VirCaptureStateHelper.FindOrAllocateMapSlot(e.Player, map);
        if (point == 0 || slot == 0 || e.Match(201, map, p.U("nSeed")) == null ||
            !GameData.VirCaptureCaptureRegionData.TryGetValue(map, out var region)) return Bad();
        var row = Find($"dlc/vircapture/{region.LevelRegionName}/region_info", point, "Id");
        if (row == null || !CaptureTasks.CanSavePoint(e, map, point)) return Bad();
        var awards = new JsonArray();
        if (point is > VirCaptureStateHelper.MaxPatrolPoint and <= VirCaptureStateHelper.MaxOtherPoint)
        {
            var relative = point - VirCaptureStateHelper.MaxPatrolPoint;
            var flags = e.Get(128, slot + VirCaptureStateHelper.OffOtherStart + relative / 30);
            if ((flags & (1u << (int)(relative % 30))) == 0)
            {
                ExplorationMissions.Record(e, 219, 1, row.U("RegionType"));
                if (row["Rewards2"].Items() is { Length: > 0 } items) awards.Add(await e.Grant(items));
            }
        }
        CaptureTasks.Point(e, map, point);
        VirCaptureStateHelper.SetPointState(e.Player, map, point, 2, e.Sync);
        return new JsonObject { ["nLevelID"] = map, ["nRegionId"] = point, ["tbRewards"] = awards };
    }
}
