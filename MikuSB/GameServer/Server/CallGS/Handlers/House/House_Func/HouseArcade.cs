using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Database;
using MikuSB.GameServer.Game.House;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.House;

[HouseFunc("ArcadeGameEnterMainUI")]
[HouseFunc("ArcadeGameEnter")]
[HouseFunc("ArcadeGameSettlement")]
[HouseFunc("ArcadeGameLogSettlement")]
[HouseFunc("ArcadeGameGetLevelReward")]
public sealed class HouseArcade : IHouseFuncHandler
{
    public async Task Handle(Connection connection, string param)
    {
        if (HouseJson.ParseObject(param) is not { } request)
            return;
        var sync = new NtfSyncPlayer();
        var reply = await Process(connection.Player!, request, sync);
        await CallGSRouter.SendScript(connection, "House_Request", reply, sync);
    }

    internal static async Task<string> Process(PlayerInstance player, JsonObject request, NtfSyncPlayer sync)
    {
        var name = request["FuncName"]!.GetValue<string>();
        var response = new JsonObject();
        if (name == "ArcadeGameEnterMainUI")
        {
            response["tbUnlockGirlList"] = JsonSerializer.SerializeToNode(GameData.ArcadeGirls.Keys);
            return HouseRequestScript.Reply(name, true, response);
        }
        if (name == "ArcadeGameLogSettlement")
            return HouseRequestScript.Reply(name, HouseInteractionLog.Record(player, request));

        var house = new OfflineHouse(player, sync);
        switch (name)
        {
            case "ArcadeGameEnter":
                response["nSeed"] = house.BeginArcade();
                break;
            case "ArcadeGameSettlement":
                var result = house.FinishArcade(request);
                if (result == null)
                    return HouseRequestScript.Reply(name, false);
                response["nAddExp"] = result.Value;
                break;
            case "ArcadeGameGetLevelReward":
                var level = HouseJson.NumField(request, "nLevel");
                var rewards = await house.ClaimArcadeLevels(level);
                if (rewards.Count == 0)
                    return HouseRequestScript.Reply(name, false);
                response["nLevel"] = level;
                response["tbReward"] = RewardGrant.ToAwardArray(rewards);
                RewardGrant.Save(player);
                return HouseRequestScript.Reply(name, true, response);
            default:
                return HouseRequestScript.Reply(name, false);
        }
        if (house.Changed)
            DatabaseHelper.SaveDatabaseType(player.Data);
        return HouseRequestScript.Reply(name, true, response);
    }
}
