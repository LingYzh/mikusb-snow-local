using MikuSB.Database;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Player;
using static MikuSB.GameServer.Game.Exploration.ExplorationTables;
using MikuSB.Proto;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MikuSB.GameServer.Server.CallGS.Handlers.VirCapture;

[CallGSApi("VirCaptureLevel_SavePos")]
public class VirCaptureLevel_SavePos : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var req = JsonSerializer.Deserialize<VirCaptureSavePosParam>(param);
        if (req == null || req.LevelId == 0)
        {
            await CallGSRouter.SendScript(connection, "VirCaptureLevel_SavePos", "{\"sErr\":\"error.BadParam\"}");
            return;
        }

        var player = connection.Player!;
        var e = new Expedition(player);
        var sync = e.Sync;
        var run = e.Match(201, (uint)req.LevelId, req.Seed);
        var previous = run?.Options.U("positionSerial") ?? 0;
        if (run == null || req.Serial == 0 || req.Serial < previous || req.Serial == null && previous != 0)
        {
            await CallGSRouter.SendScript(connection, "VirCaptureLevel_SavePos", "{\"sErr\":\"error.BadParam\"}");
            return;
        }
        if (req.Serial == previous)
        {
            await CallGSRouter.SendScript(connection, "VirCaptureLevel_SavePos", "{}");
            return;
        }
        if (req.Serial.HasValue)
        {
            run.Options ??= new System.Text.Json.Nodes.JsonObject();
            run.Options["positionSerial"] = req.Serial.Value;
            OfflineState.Write(player, 201, run);
        }
        ExplorationMissions.Record(e, 216, ExplorationStages.KillCount(req.Kills));
        VirCaptureStateHelper.SetSignedMapOffset(player, (uint)req.LevelId, VirCaptureStateHelper.OffPosX, req.PosX, sync);
        VirCaptureStateHelper.SetSignedMapOffset(player, (uint)req.LevelId, VirCaptureStateHelper.OffPosY, req.PosY, sync);
        VirCaptureStateHelper.SetSignedMapOffset(player, (uint)req.LevelId, VirCaptureStateHelper.OffPosZ, req.PosZ, sync);
        VirCaptureStateHelper.SetSignedMapOffset(player, (uint)req.LevelId, VirCaptureStateHelper.OffToward, req.Toward, sync);

        DatabaseHelper.SaveDatabaseType(player.Data);
        await CallGSRouter.SendScript(connection, "VirCaptureLevel_SavePos", "{}", sync);
    }
}

internal sealed class VirCaptureSavePosParam
{
    [JsonPropertyName("nLevelID")]
    public int LevelId { get; set; }

    [JsonPropertyName("nSeed")]
    public uint Seed { get; set; }

    [JsonPropertyName("nSerial")]
    public uint? Serial { get; set; }

    [JsonPropertyName("tbKill")]
    public System.Text.Json.Nodes.JsonNode? Kills { get; set; }

    [JsonPropertyName("nPosX")]
    public int PosX { get; set; }

    [JsonPropertyName("nPosY")]
    public int PosY { get; set; }

    [JsonPropertyName("nPosZ")]
    public int PosZ { get; set; }

    [JsonPropertyName("nToward")]
    public int Toward { get; set; }
}
