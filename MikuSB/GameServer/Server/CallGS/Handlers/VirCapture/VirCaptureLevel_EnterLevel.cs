using MikuSB.GameServer.Game.Exploration;
using MikuSB.Data;
using MikuSB.Proto;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Nodes;
using static MikuSB.GameServer.Game.Exploration.ExplorationTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.VirCapture;

[CallGSApi("VirCaptureLevel_EnterLevel")]
public class VirCaptureLevel_EnterLevel : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var req = JsonSerializer.Deserialize<VirCaptureEnterLevelParam>(param);
        if (req == null || req.LevelId == 0 || req.TeamId <= 0)
        {
            await CallGSRouter.SendScript(connection, "VirCaptureLevel_EnterLevel", "{\"sErr\":\"error.BadParam\"}");
            return;
        }

        var now = DateTime.Now;
        var act = VirCapture_CheckOpenAct.ResolveCurrent(GameData.VirCaptureTimeData.Values, now);
        if (act == null || !act.CaptureRegionId.Contains((uint)req.LevelId))
        {
            await CallGSRouter.SendScript(connection, "VirCaptureLevel_EnterLevel", "{\"sErr\":\"ui.TxtNotOpen\"}");
            return;
        }

        if (!GameData.VirCaptureCaptureRegionData.TryGetValue((uint)req.LevelId, out var region))
        {
            await CallGSRouter.SendScript(connection, "VirCaptureLevel_EnterLevel", "{\"sErr\":\"error.BadParam\"}");
            return;
        }

        var regionStart = VirCapture_CheckOpenAct.ParseConfigTime(region.StartTime);
        var regionEnd = VirCapture_CheckOpenAct.ParseConfigTime(region.EndTime);
        if (!regionStart.HasValue || !regionEnd.HasValue || now < regionStart.Value || now >= regionEnd.Value)
        {
            await CallGSRouter.SendScript(connection, "VirCaptureLevel_EnterLevel", "{\"sErr\":\"ui.TxtNotOpen\"}");
            return;
        }

        var player = connection.Player!;
        if (!Unlocked(new Expedition(player), region.Id) ||
            VirCaptureStateHelper.FindOrAllocateMapSlot(player, region.Id) == 0)
        {
            await CallGSRouter.SendScript(connection, "VirCaptureLevel_EnterLevel", "{\"sErr\":\"tip.LevelLocked\"}");
            return;
        }
        var sync = new NtfSyncPlayer();
        VirCaptureStateHelper.EnsureBaseMapState(player, (uint)req.LevelId, sync);

        var session = new Expedition(player, sync);
        VirCaptureCaptureRewardResolver.PrepareBosses(session, region);
        var rsp = session.Begin(201, new ExploreRun { Level = (uint)req.LevelId, Team = (uint)req.TeamId }).ToJsonString();
        await CallGSRouter.SendScript(connection, "VirCaptureLevel_EnterLevel", rsp, sync);
    }

    private static bool Unlocked(Expedition e, uint level)
    {
        var limit = Find("dlc/vircapture/captureregion", level, "Id")?["Condition"];
        if (limit is JsonObject obj) return e.Get(128, 3) >= obj.U("20");
        foreach (var condition in limit.Values())
        {
            if (condition.At(0).U() == 20 && e.Get(128, 3) < condition.At(1).U()) return false;
            if (condition.At(0).U() != 23) continue;
            // Condition.VIRCAPTURE_MISSION reads only the map and the first point.
            var map = condition.At(1).U();
            var point = condition.At(2).U();
            var slot = VirCaptureStateHelper.FindOrAllocateMapSlot(e.Player, map);
            if (slot == 0 || e.Get(128, slot + 1) != map || point is <= VirCaptureStateHelper.MaxPatrolPoint or > VirCaptureStateHelper.MaxOtherPoint)
                return false;
            var index = point - VirCaptureStateHelper.MaxPatrolPoint;
            var value = e.Get(128, slot + VirCaptureStateHelper.OffOtherStart + index / 30);
            if ((value & (1u << (int)(index % 30))) == 0) return false;
        }
        return true;
    }

}

internal sealed class VirCaptureEnterLevelParam
{
    [JsonPropertyName("nLevelID")]
    public int LevelId { get; set; }

    [JsonPropertyName("nTeamID")]
    public int TeamId { get; set; }
}
