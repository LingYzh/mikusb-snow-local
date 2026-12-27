using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Activity;

public abstract class SevenDayClaim : ICallGSHandler
{
    protected abstract string Reply { get; }

    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        var input = ActivityRequestParser.ReadRequest(param);
        var id = Read(input, "actId");
        JsonNode response = new JsonObject();
        if (id == OfflineSevenDay.ActivityId && OfflineActivityState.IsPublished(id))
        {
            OfflineSevenDay.Refresh(player, sync);
            var index = Read(input, "index");
            var task = Read(input, "achievementId");
            if (Reply == "GetAchievementAwardRsp_SevenDay")
            {
                if (await OfflineSevenDay.ClaimTask(player, sync, index, task) != null)
                    response = new JsonObject { ["actId"] = id, ["index"] = index, ["achievementId"] = task };
            }
            else if (Reply == "GetIndexAwardRsp_SevenDay")
            {
                if (await OfflineSevenDay.ClaimTier(player, sync, index) != null)
                    response = new JsonObject { ["actId"] = id, ["index"] = index };
                else
                    response = new JsonObject { ["actId"] = id, ["index"] = 0 };
            }
            else
            {
                var groups = await OfflineSevenDay.ClaimAll(player, sync);
                response = new JsonArray(groups.Select(RewardGrant.ToAwardArray).ToArray());
            }
            RewardGrant.Save(player);
        }
        await CallGSRouter.SendScript(connection, Reply, response.ToJsonString(), sync);
    }

    private static uint Read(JsonElement input, string key) =>
        input.ValueKind == JsonValueKind.Object && input.TryGetProperty(key, out var value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetUInt32(out var number) ? number : 0;
}

[CallGSApi("Seven_day_getAchievementAward")]
public sealed class Seven_day_getAchievementAward : SevenDayClaim
{
    protected override string Reply => "GetAchievementAwardRsp_SevenDay";
}

[CallGSApi("Seven_day_getIndexAward")]
public sealed class Seven_day_getIndexAward : SevenDayClaim
{
    protected override string Reply => "GetIndexAwardRsp_SevenDay";
}

[CallGSApi("Seven_day_getAllRewardCanGet")]
public sealed class Seven_day_getAllRewardCanGet : SevenDayClaim
{
    protected override string Reply => "GetAllAwardRsp_SevenDay";
}
