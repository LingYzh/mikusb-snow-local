using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.House;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.House;

[HouseFunc("CompleteHousePuzzleTask")]
[HouseFunc("CompleteStarWishTask")]
public sealed class HouseStoryTasks : IHouseFuncHandler
{
    public async Task Handle(Connection connection, string param)
    {
        if (HouseJson.ParseObject(param) is not { } request)
            return;
        var name = request["FuncName"]!.GetValue<string>();
        var puzzle = name == "CompleteHousePuzzleTask";
        var index = ScriptRequest.UInt(request["Index"]);
        var id = puzzle ? GameData.PuzzleQuestIds.GetValueOrDefault(index) : index;
        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        var state = new HouseStoryProgress(player, sync, puzzle ? HouseStoryProgress.Puzzle : HouseStoryProgress.Wish);
        var result = await state.Advance(id, HouseStoryCall.ShowPop(request));
        if (result != null)
        {
            RewardGrant.Save(player);
            // The house callback only refreshes speech bubbles. The story callback displays the award.
            var callback = puzzle ? "DecryptLogic_SetCompleted" : "StarWish_SetStoryQuestCompleted";
            await CallGSRouter.SendScript(connection, callback, result.ToJsonString(), sync);
        }
        var reply = HouseRequestScript.Reply(name, result != null, new JsonObject { ["Index"] = index });
        await CallGSRouter.SendScript(connection, "House_Request", reply);
    }
}

public abstract class HouseStoryCall(string api) : ICallGSHandler
{
    internal static bool ShowPop(JsonObject request) =>
        request["bShowPop"] is JsonValue value && value.TryGetValue<bool>(out var show) && show;

    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        var puzzle = api.StartsWith("DecryptLogic_", StringComparison.Ordinal);
        if (api is "StarWish_GetRepeatQuestAward" or "StarWish_GetRepeatQuestExtraAward" or "StarWish_CheckOpenAct")
            OfflineDailyMissions.Refresh(player, sync);
        var state = new HouseStoryProgress(player, sync, puzzle ? HouseStoryProgress.Puzzle : HouseStoryProgress.Wish);
        var request = ScriptRequest.Parse(param) ?? new JsonObject();
        var id = ScriptRequest.UInt(request["nID"]);
        var pos = ScriptRequest.UInt(request["nPos"]);
        var show = ShowPop(request);
        JsonObject? reply = api switch
        {
            "StarWish_CheckOpenAct" => state.OpenWish(),
            "StarWish_LotteryJigsaw" => state.DrawWish(ScriptRequest.UInt(request["nTimes"])),
            "StarWish_AutoCompleteStoryQuest" => await state.SkipWish(id),
            "DecryptLogic_SetCompleted" or "StarWish_SetStoryQuestCompleted" =>
                request["Value"] == null || ScriptRequest.UInt(request["Value"]) == 1
                    ? await state.Advance(id, show) : null,
            "DecryptLogic_SetSubIDCompleted" or "StarWish_SetSubIDCompleted" =>
                request["v"] is JsonValue v && v.TryGetValue<uint>(out var number) && state.SetPart(id, pos, number)
                    ? new JsonObject { ["nID"] = id, ["nPos"] = pos, ["bShowPop"] = show } : null,
            "DecryptLogic_CleanSubIDCompleted" or "StarWish_CleanSubIDCompleted" =>
                state.ClearParts(id) ? new JsonObject { ["nID"] = id } : null,
            "StarWish_GetStoryQuestAward" => await state.ClaimTasks(request["tbID"] as JsonArray, false),
            "StarWish_GetRepeatQuestAward" => await state.ClaimTasks(request["tbTaskID"] as JsonArray, true),
            "StarWish_GetRepeatQuestExtraAward" => await state.ClaimExtra(pos),
            "StarWish_GetStoryPageAward" => await state.ClaimPage(id),
            "StarWish_GetScoreAward" => await state.ClaimScores(),
            "StarWish_GetAllCompleteAward" => await state.ClaimSouvenir(),
            _ => null
        };
        if (sync.Custom.Count > 0 || sync.Items.Count > 0)
            RewardGrant.Save(player);
        if (api == "DecryptLogic_CleanSubIDCompleted")
        {
            if (sync.Custom.Count > 0)
                await player.SendPacket(CmdIds.NtfSyncAttr, sync);
            return;
        }
        reply ??= new JsonObject { ["sError"] = "error.BadParam" };
        await CallGSRouter.SendScript(connection, api, reply.ToJsonString(), sync);
    }
}

[CallGSApi("DecryptLogic_SetCompleted")]
public sealed class DecryptLogic_SetCompleted() : HouseStoryCall(nameof(DecryptLogic_SetCompleted)) { }

[CallGSApi("DecryptLogic_SetSubIDCompleted")]
public sealed class DecryptLogic_SetSubIDCompleted() : HouseStoryCall(nameof(DecryptLogic_SetSubIDCompleted)) { }

[CallGSApi("DecryptLogic_CleanSubIDCompleted")]
public sealed class DecryptLogic_CleanSubIDCompleted() : HouseStoryCall(nameof(DecryptLogic_CleanSubIDCompleted)) { }

[CallGSApi("StarWish_CheckOpenAct")]
public sealed class StarWish_CheckOpenAct() : HouseStoryCall(nameof(StarWish_CheckOpenAct)) { }

[CallGSApi("StarWish_LotteryJigsaw")]
public sealed class StarWish_LotteryJigsaw() : HouseStoryCall(nameof(StarWish_LotteryJigsaw)) { }

[CallGSApi("StarWish_AutoCompleteStoryQuest")]
public sealed class StarWish_AutoCompleteStoryQuest() : HouseStoryCall(nameof(StarWish_AutoCompleteStoryQuest)) { }

[CallGSApi("StarWish_SetStoryQuestCompleted")]
public sealed class StarWish_SetStoryQuestCompleted() : HouseStoryCall(nameof(StarWish_SetStoryQuestCompleted)) { }

[CallGSApi("StarWish_SetSubIDCompleted")]
public sealed class StarWish_SetSubIDCompleted() : HouseStoryCall(nameof(StarWish_SetSubIDCompleted)) { }

[CallGSApi("StarWish_CleanSubIDCompleted")]
public sealed class StarWish_CleanSubIDCompleted() : HouseStoryCall(nameof(StarWish_CleanSubIDCompleted)) { }

[CallGSApi("StarWish_GetStoryQuestAward")]
public sealed class StarWish_GetStoryQuestAward() : HouseStoryCall(nameof(StarWish_GetStoryQuestAward)) { }

[CallGSApi("StarWish_GetStoryPageAward")]
public sealed class StarWish_GetStoryPageAward() : HouseStoryCall(nameof(StarWish_GetStoryPageAward)) { }

[CallGSApi("StarWish_GetAllCompleteAward")]
public sealed class StarWish_GetAllCompleteAward() : HouseStoryCall(nameof(StarWish_GetAllCompleteAward)) { }

[CallGSApi("StarWish_GetRepeatQuestAward")]
public sealed class StarWish_GetRepeatQuestAward() : HouseStoryCall(nameof(StarWish_GetRepeatQuestAward)) { }

[CallGSApi("StarWish_GetRepeatQuestExtraAward")]
public sealed class StarWish_GetRepeatQuestExtraAward() : HouseStoryCall(nameof(StarWish_GetRepeatQuestExtraAward)) { }

[CallGSApi("StarWish_GetScoreAward")]
public sealed class StarWish_GetScoreAward() : HouseStoryCall(nameof(StarWish_GetScoreAward)) { }
