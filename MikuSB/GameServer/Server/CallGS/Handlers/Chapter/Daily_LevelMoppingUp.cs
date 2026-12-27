using MikuSB.Data;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Chapter;

[CallGSApi("Daily_LevelMoppingUp")]
public class Daily_LevelMoppingUp : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        if (StageSweep.Parse(param, daily: true) is not { } request ||
            !GameData.DailyLevelData.ContainsKey(request.LevelId))
        {
            await CallGSRouter.SendScript(connection, "Daily_LevelMoppingUp", "{\"sErr\":\"error.BadParam\"}");
            return;
        }

        var parameters = new JsonObject { ["nLevelID"] = request.LevelId, ["nTeamID"] = request.TeamId };
        var (awards, sync) = await StageSettlement.GrantMoppingUpAsync(
            connection.Player!,
            parameters,
            request.Multiple);

        var response = new JsonObject
        {
            ["nLevelID"] = request.LevelId,
            ["nMultiple"] = request.Multiple,
            ["nTeamID"] = request.TeamId,
            ["tbAward"] = awards
        };
        await CallGSRouter.SendScript(connection, "Daily_LevelMoppingUp", response.ToJsonString(), sync);
    }
}
