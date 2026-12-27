using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using MikuSB.Database;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Tower;

[CallGSApi("TowerLevel_LevelFail")]
public sealed class TowerLevel_LevelFail : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        var (response, sync) = HandleFailure(connection.Player!, param);
        return CallGSRouter.SendScript(connection, "TowerLevel_LevelFail", response.ToJsonString(), sync);
    }

    internal static (JsonNode Response, NtfSyncPlayer Sync) HandleFailure(PlayerInstance player, string param)
    {
        var sync = new NtfSyncPlayer();
        Failure? request;
        try
        {
            request = JsonSerializer.Deserialize<Failure>(param);
        }
        catch (JsonException)
        {
            request = null;
        }
        var status = request == null ? TowerProgress.AttemptStatus.Invalid :
            TowerProgress.CheckAttempt(player, request.TowerId, request.LevelId, request.Seed);
        if (request == null || status == TowerProgress.AttemptStatus.Invalid)
            return (new JsonObject { ["sErr"] = "error.BadParam" }, sync);
        if (status == TowerProgress.AttemptStatus.Finished)
            return (new JsonObject(), sync);

        // Manual exit omits bClear so the player can resume in the next room.
        TowerProgress.Finish(player);
        if (request.Clear)
        {
            var towerId = (uint)request.TowerId;
            var section = TowerProgress.Section(TowerProgress.CurrentCycle, towerId);
            TowerProgress.ClearCheckpoint(player, sync, section, towerId);
        }
        DatabaseHelper.SaveDatabaseType(player.Data);
        return (new JsonObject(), sync);
    }

    private sealed record Failure(
        [property: JsonPropertyName("nID")] int LevelId,
        [property: JsonPropertyName("nTowerID")] int TowerId,
        [property: JsonPropertyName("nSeed")] int? Seed,
        [property: JsonPropertyName("bClear")] bool Clear);
}
