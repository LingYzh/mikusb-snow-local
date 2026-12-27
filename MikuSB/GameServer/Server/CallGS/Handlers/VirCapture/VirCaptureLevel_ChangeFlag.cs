using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Player;
using static MikuSB.GameServer.Game.Exploration.ExplorationTables;
using MikuSB.Database;
using MikuSB.Proto;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MikuSB.GameServer.Server.CallGS.Handlers.VirCapture;

[CallGSApi("VirCaptureLevel_ChangeFlag")]
public class VirCaptureLevel_ChangeFlag : ICallGSHandler
{
    // PalManage.UpdateNpcShowState reads these triples. Do not let a visibility
    // update clear the persistent award flag of an unrelated fight or chest.
    private static readonly ExplorationCache<HashSet<(uint Map, uint Point, bool Clean)>> Npcs = new(() =>
        Rows("dlc/vircapture/build/vircapture_task").SelectMany(row => row["NPCShow"].Values())
            .OfType<System.Text.Json.Nodes.JsonArray>().Where(x => x.Count == 3)
            .Select(x => (x[0].U(), x[1].U(), x[2].U() == 1)).ToHashSet());

    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var req = JsonSerializer.Deserialize<VirCaptureChangeFlagParam>(param);
        // PalManage.UpdateNpcShowState uses ChangeFlag for NPC visibility. Wish boxes
        // and fireworks use the seeded SaveFightData route, not a visibility toggle.
        var player = connection.Player!;
        if (req == null || req.LevelId <= 0 || req.RegionId <= 0 ||
            !Npcs.Value.Contains(((uint)req.LevelId, (uint)req.RegionId, req.Clean)) ||
            req.Seed > 0 && OfflineState.Read<ExploreRun>(player, 201).Seed != req.Seed ||
            VirCaptureStateHelper.FindOrAllocateMapSlot(player, (uint)req.LevelId) == 0 ||
            CaptureTasks.WishPoint((uint)req.LevelId, (uint)req.RegionId) != null)
        {
            await CallGSRouter.SendScript(connection, "VirCaptureLevel_ChangeFlag", "{\"sErr\":\"error.BadParam\"}");
            return;
        }

        var sync = new NtfSyncPlayer();
        VirCaptureStateHelper.SetPointState(player, (uint)req.LevelId, (uint)req.RegionId, req.Clean ? 0u : 1u, sync);

        DatabaseHelper.SaveDatabaseType(player.Data);
        var rsp = $"{{\"nLevelID\":{req.LevelId},\"nRegionId\":{req.RegionId},\"bClean\":{req.Clean.ToString().ToLowerInvariant()}}}";
        await CallGSRouter.SendScript(connection, "VirCaptureLevel_ChangeFlag", rsp, sync);
    }
}

internal sealed class VirCaptureChangeFlagParam
{
    [JsonPropertyName("nLevelID")]
    public int LevelId { get; set; }

    [JsonPropertyName("nRegionId")]
    public int RegionId { get; set; }

    [JsonPropertyName("nSeed")]
    public uint Seed { get; set; }

    [JsonPropertyName("bClean")]
    public bool Clean { get; set; }
}
