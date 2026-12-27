using System.Text.Json.Nodes;
using MikuSB.Database;
using MikuSB.GameServer.Game.House;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.House;

[HouseFunc("MassageSuccess")]
[HouseFunc("RouletteEnd")]
[HouseFunc("GetMassageLevelReward")]
[HouseFunc("GetGirlMassageHardLevelReward")]
[HouseFunc("GetWaterGunLevelReward")]
[HouseFunc("GetWaterGunAllLevelReward")]
public sealed class HouseLeisure : IHouseFuncHandler
{
    public async Task Handle(Connection connection, string param)
    {
        if (HouseJson.ParseObject(param) is not { } request)
            return;
        var sync = new NtfSyncPlayer();
        var player = connection.Player!;
        var reply = await Process(player, request, sync, (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        await CallGSRouter.SendScript(connection, "House_Request", reply, sync);
    }

    internal static async Task<string> Process(PlayerInstance player, JsonObject request, NtfSyncPlayer sync, uint now)
    {
        var house = new OfflineHouse(player, sync);
        var name = request["FuncName"]!.GetValue<string>();
        var girl = HouseJson.UInt(request["GirlId"]);
        var difficulty = HouseJson.UInt(request["HardLevel"]);
        var level = HouseJson.UInt(request["Level"]);
        var response = new JsonObject();
        bool ok;
        switch (name)
        {
            case "MassageSuccess":
                if (request["IsSuccess"] is not JsonValue status || !status.TryGetValue<bool>(out var success))
                    return HouseRequestScript.Reply(name, false);
                var result = house.FinishMassage(girl, difficulty, HouseJson.UInt(request["NowMassageTimes"], uint.MaxValue),
                    HouseJson.UInt(request["Star"]), HouseJson.UInt(request["SuccessNum"]), success, now);
                ok = result.HasValue;
                response["IsSuccess"] = ok && success;
                response["HisTime"] = result?.Time ?? 0;
                response["EvaRandId"] = result?.Evaluation ?? 0;
                response["HasUnLockNewHardLevel"] = result?.Unlocked ?? false;
                break;
            case "RouletteEnd":
                var mode = HouseJson.UInt(request["ModeType"]);
                var reason = HouseJson.UInt(request["IsSuccess"], uint.MaxValue);
                var rounds = HouseJson.UInt(request["Rounds"], uint.MaxValue);
                var wins = request["RoundsState"] switch
                {
                    JsonArray { Count: 3 } flags => flags.Select(x => HouseJson.UInt(x, 2)).ToArray(),
                    _ => Array.Empty<uint>()
                };
                ok = MatchesGirlCard(player, request, girl) && house.FinishWaterGun(mode, girl, reason, rounds, wins, now);
                // RouletteEndRsp selects an animation from IsSuccess even in an error reply.
                response["IsSuccess"] = ok ? reason : 2u;
                response["GirlId"] = girl;
                response["ModeType"] = mode;
                response["Rounds"] = rounds;
                break;
            default:
                IReadOnlyList<uint[]> rewards = name == "GetGirlMassageHardLevelReward"
                    ? await house.ClaimMassageStars(girl, difficulty)
                    : await house.ClaimLeisureLevels(name == "GetMassageLevelReward",
                        name == "GetWaterGunAllLevelReward" ? null : level);
                ok = rewards.Count > 0;
                response["Level"] = level;
                response["GirlId"] = girl;
                response["HardLevel"] = difficulty;
                response["tbReward"] = RewardGrant.ToAwardArray(rewards);
                break;
        }
        if (house.Changed)
        {
            if (response.ContainsKey("tbReward"))
                RewardGrant.Save(player);
            else
                DatabaseHelper.SaveDatabaseType(player.Data);
        }
        return HouseRequestScript.Reply(name, ok, response);
    }

    private static bool MatchesGirlCard(PlayerInstance player, JsonObject request, uint girl)
    {
        if (!request.ContainsKey("GirlItemId")) return true; // Legacy local clients.
        if (request["GirlItemId"] is not JsonValue value || !value.TryGetValue<long>(out var id)) return false;
        if (id == -1) return true; // HouseHotSpring's sentinel when no card was found.
        if (id is <= 0 or > uint.MaxValue) return false;
        var card = player.CharacterManager.GetCharacterByGUID((uint)id);
        return card != null && ((card.TemplateId >> 16) & 0xffff) == girl;
    }
}
