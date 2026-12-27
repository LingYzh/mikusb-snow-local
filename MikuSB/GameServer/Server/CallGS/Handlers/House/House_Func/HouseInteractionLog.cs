using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.House;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.House;

[HouseFunc("LogHouseStoryFinish")]
[HouseFunc("RouletteChooseLog")]
[HouseFunc("RouletteExitLog")]
internal sealed class HouseInteractionLog : IHouseFuncHandler
{
    public async Task Handle(Connection connection, string param)
    {
        var request = ScriptRequest.Parse(param)!;
        var name = ScriptRequest.Text(request["FuncName"])!;
        await CallGSRouter.SendScript(connection, "House_Request", HouseRequestScript.Reply(name, Record(connection.Player!, request)));
    }

    // Keep only the most recent small record of each kind. None of these packets is a
    // second settlement and replaying one must not award experience or mark a story read.
    internal static bool Record(PlayerInstance player, JsonObject request)
    {
        var name = ScriptRequest.Text(request["FuncName"]);
        switch (name)
        {
            case "LogHouseStoryFinish":
                var kind = ScriptRequest.UInt(request["StoryType"]);
                var id = ScriptRequest.Text(request["StoryId"]);
                if (kind is not (3 or 4 or 5) || id is not { Length: > 0 and <= 64 }) return false;
                OfflineState.Write(player, 500, new { kind, id, finish = ScriptRequest.UInt(request["StoryFinishType"]) });
                return true;
            case "RouletteChooseLog":
            case "RouletteExitLog":
                var rounds = HouseJson.UInt(request["SuccessRound"], uint.MaxValue);
                var choose = ScriptRequest.UInt(request["Choose"]);
                if (rounds > ushort.MaxValue || name == "RouletteChooseLog" && choose is not (1 or 2)) return false;
                OfflineHouse.AcknowledgeWaterGun(player, rounds);
                OfflineState.Write(player, name == "RouletteChooseLog" ? 501u : 502u, new { rounds, choose });
                return true;
            case "ArcadeGameLogSettlement":
                var mode = HouseJson.UInt(request["nModeType"], uint.MaxValue);
                if (mode is not (1 or 2 or 3)) return false;
                OfflineState.Write(player, 503, new
                {
                    mode, result = ScriptRequest.UInt(request["nResult"]), rounds = ScriptRequest.UInt(request["nFinishRound"]),
                    score = ScriptRequest.UInt(request["nMaxScore"]), coins = ScriptRequest.UInt(request["nCoinPutin"]),
                    tickets = ScriptRequest.UInt(request["nGetTiickets"])
                });
                return true;
            default:
                return false;
        }
    }
}

[CallGSApi("HouseThrow_ClearData")]
[CallGSApi("GuideLogic_GMSetBeginner")]
[CallGSApi("StarWish_CompleteShareAchievement")]
[CallGSApi("PSCamera_SetEnterLog")]
internal sealed class OfflineInteraction : OfflineImmediateAction
{
    internal override string ResponseApi(string api) => "";

    internal override (JsonNode Payload, NtfSyncPlayer? Sync) Apply(PlayerInstance player, string api, JsonNode? args)
    {
        if (args is not (null or JsonObject { Count: 0 } or JsonArray { Count: 0 })) return (new JsonObject(), null);
        var sync = new NtfSyncPlayer();
        switch (api)
        {
            case "GuideLogic_GMSetBeginner":
                Set(187, 1, 2);
                break;
            case "HouseThrow_ClearData":
                // The Lua wrapper passes no stage or reward IDs. Invalidate the unfinished
                // round only. Earned levels, recipes, achievements and claim flags survive.
                Set(101, BeachThrowProgress.Seed, 0);
                Set(101, BeachThrowProgress.Mode, 0);
                break;
            case "StarWish_CompleteShareAchievement":
                new HouseStoryProgress(player, sync, HouseStoryProgress.Wish).RecordWishShareClick();
                break;
            case "PSCamera_SetEnterLog":
                OfflineState.Write(player, 504, new { entered = DateTimeOffset.UtcNow.ToUnixTimeSeconds() });
                break;
        }
        if (sync.Custom.Count == 0) return (new JsonObject(), null);
        RewardGrant.Save(player);
        return (new JsonObject(), sync);

        void Set(uint group, uint sid, uint value)
        {
            var attr = RewardGrant.GetOrCreateAttr(player, group, sid);
            if (attr.Val == value) return;
            attr.Val = value;
            RewardGrant.SyncAttr(player, sync, attr);
        }
    }
}
