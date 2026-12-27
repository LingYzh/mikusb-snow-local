using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Exploration;
using static MikuSB.GameServer.Game.Exploration.ExplorationTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.VirCapture;

internal static class VirCaptureCaptureRewardResolver
{
    // VirCapture:GetMapBossIndex uses offsets 11..15 inside each map. The
    // spawn, marker and captured card must all refer to the same variant.
    private const uint BossBase = 10;

    internal static void PrepareBosses(Expedition e, VirCaptureCaptureRegionExcel region)
    {
        var slot = VirCaptureStateHelper.FindOrAllocateMapSlot(e.Player, region.Id);
        if (slot == 0 || string.IsNullOrWhiteSpace(region.LevelRegionName)) return;
        foreach (var group in Rows($"dlc/vircapture/{region.LevelRegionName}/boss")
            .Where(x => x.U("Id") is >= 1 and <= 5 && x.U("IndexId") > 0 && x["Boss"].Numbers().Length >= 4)
            .GroupBy(x => x.U("Id")))
        {
            var sid = slot + BossBase + group.Key;
            if (group.Any(x => x.U("IndexId") == e.Get(128, sid))) continue;
            var selected = Weighted(group.Select(x => (x.U("IndexId"), x.U("Weight"))));
            e.Set(128, sid, selected > 0 ? selected : group.First().U("IndexId"));
        }
    }

    internal static List<uint>? ResolveGdpl(Expedition e, VirCaptureCaptureRegionExcel region, uint point)
    {
        if (string.IsNullOrWhiteSpace(region.LevelRegionName)) return null;
        var dir = $"dlc/vircapture/{region.LevelRegionName}/";
        var row = Find(dir + "region_info", point, "Id");
        if (row == null) return null;
        if (row.U("PalType") != 2) return [.. row["Rewards1"].Numbers()];

        var slot = VirCaptureStateHelper.FindOrAllocateMapSlot(e.Player, region.Id);
        if (slot == 0) return null;
        // Old active saves can precede the local allocation of a boss index.
        PrepareBosses(e, region);
        var boss = Rows(dir + "boss").FirstOrDefault(x => x.U("RegionId") == point &&
            x.U("Id") is >= 1 and <= 5 && x.U("IndexId") == e.Get(128, slot + BossBase + x.U("Id")));
        return boss == null ? null : [.. boss["Boss"].Numbers()];
    }
}
