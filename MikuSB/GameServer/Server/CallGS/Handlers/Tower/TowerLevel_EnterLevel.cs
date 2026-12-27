using MikuSB.Data;
using MikuSB.Database;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Tower;

[CallGSApi("TowerLevel_EnterLevel")]
public class TowerLevel_EnterLevel : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var req = JsonSerializer.Deserialize<TowerLevelEnterLevelParam>(param);
        if (req == null || req.LevelId == 0 || req.TeamId <= 0)
        {
            await CallGSRouter.SendScript(connection, "TowerLevel_EnterLevel", "{\"sErr\":\"error.BadParam\"}");
            return;
        }

        if (!GameData.TowerLevelData.ContainsKey((uint)req.LevelId))
        {
            await CallGSRouter.SendScript(connection, "TowerLevel_EnterLevel", "{\"sErr\":\"error.BadParam\"}");
            return;
        }

        var seed = Random.Shared.Next(1, 1_000_000_000);
        TowerProgress.Begin(connection.Player!, req.LevelId, seed);
        DatabaseHelper.SaveDatabaseType(connection.Player!.Data);
        var rsp = $"{{\"nSeed\":{seed}}}";
        await CallGSRouter.SendScript(connection, "TowerLevel_EnterLevel", rsp);
    }
}

internal sealed class TowerLevelEnterLevelParam
{
    [JsonPropertyName("nID")]
    public int LevelId { get; set; }

    [JsonPropertyName("nTeamID")]
    public int TeamId { get; set; }
}
