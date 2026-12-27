using MikuSB.Database;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.House;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.House;

internal static class HouseRequestScript
{
    internal static void AddFavorFields(JsonObject response, OfflineHouse house)
    {
        if (house.AddedFavor > 0)
            response["AddFavor"] = house.AddedFavor;
        if (house.NewLevel > house.PreviousLevel)
        {
            response["PreLevel"] = house.PreviousLevel;
            response["NewLevel"] = house.NewLevel;
        }
    }

    internal static readonly Dictionary<string, string> FuncNameMap = new()
    {
        ["ChangeGirlBeachSuitId"] = "ChangeGirlBeachSuitIdSuccess",
        ["ChangeNpcSuitByAreaId"] = "ChangeNpcSuitByAreaIdRsp",
        ["SetGroupFurIndex"] = "SetGroupFurSuccess",
        ["RouletteEnd"] = "RouletteEndRsp",
        ["ThrowGameTutorialFinish"] = "ThrowTutorialFinish",
        ["MassageSuccess"] = "MassageSuccessRsp",
        ["GetMassageLevelReward"] = "GetMassageLevelRewardRsp",
        ["GetGirlMassageHardLevelReward"] = "GetGirlMassageHardLevelRewardRsp",
        ["GetWaterGunLevelReward"] = "GetWaterGunLevelRewardRsp",
        ["GetWaterGunAllLevelReward"] = "GetWaterGunAllLevelRewardRsp",
        ["CompleteAchievement"] = "CompleteAchievementRsp",
        ["GetWaterGunAchReward"] = "GetWaterGunAchRewardRsp",
        ["GetWaterGunAllAchReward"] = "GetWaterGunAllAchRewardRsp",
        ["GetGirlExLoveReward"] = "GetGirlExLoveRewardSuccess",
        ["UnLockWaterGunGameItem"] = "UnLockWaterGunGameItemRsp",
        ["ChangeNpcSuit"] = "ChangeNpcSuitSuccess",
        ["GiveGiftToArea"] = "GiveGiftToAreaSuccess",
        ["GiftExchange"] = "GiftExchangeSuccess",
        ["BuyGift"] = "BuyGiftSuccess",
        ["ExchangeGift"] = "ExchangeGiftRsp",
        ["GiveGift"] = "GiveGiftSuccess",
        ["BuyRefreshMapTimes"] = "BuyRefreshMapTimesSuccess",
        ["SetBornArea"] = "OnSetBornAreaSuccess",
        ["ChangeFurnitureFoldByTmpId"] = "FurnitureFoldChangeSuccess",
        ["RouletteChooseLog"] = "RouletteChooseLogRsp",
        ["RouletteExitLog"] = "RouletteExitLogRsp",
        ["CollectDrop"] = "GetRandomClipSuccess",
        ["QuickCollectDrop"] = "QuickGetRandomClipSuccess",
        ["GetPuzzleMapReward"] = "GetPuzzleRewardSuccess",
        ["FreeRefreshMap"] = "FreeRefreshMapSuccess",
        ["GiveClipToFriend"] = "GiveClipSuccess",
        ["GetClipsFromFriend"] = "GetClipSuccess",
        ["ExchangeClip"] = "ExchangeClipSuccess",
        ["SetWishClipId"] = "SetWishClipIdSuccess",
        ["GetSendClipReward"] = "GetSendClipRewardRsp",
        ["CompleteHousePuzzleTask"] = "CompleteHousePuzzleTaskSuccess",
        ["CompleteStarWishTask"] = "CompleteStarWishTaskSuccess",
        ["SetPlayerRingInfo"] = "SetPlayerRingInfoSuccess",
        ["ReadGirlLoveStory"] = "ReadGirlLoveStorySuccess",
        ["GetHouseLevelReward"] = "GetHouseLevelRewardSuccess",
        ["GirlRoomChange"] = "GirlRoomChangeSuccess",
        ["GirlRegister"] = "GirlRegisterSuccess"
    };

    internal static string Synthesize(JsonObject request)
    {
        var funcName = request["FuncName"]?.GetValue<string>();
        var response = CreateSuccessObject();
        foreach (var (key, value) in request)
        {
            if (key is "FuncName" or "tblog")
                continue;

            response[key] = value?.DeepClone();
        }

        if (!string.IsNullOrEmpty(funcName))
            response["FuncName"] = FuncNameMap.TryGetValue(funcName, out var renamed) ? renamed : funcName;

        return response.ToJsonString();
    }

    internal static string Reply(string name, bool success, JsonObject? data = null)
    {
        var response = data ?? new JsonObject();
        // HouseMessageHandle dispatches even on failure. Its empty acknowledgement closes the
        // wait overlay without playing a locked story or showing a locally calculated payout.
        var noOp = !success && name is "ReadGirlLoveStory" or "GetGirlExLoveReward" or
            "GetWaterGunAchReward" or "GetWaterGunAllAchReward" or "GetPuzzleMapReward" or "CollectDrop" or
            "QuickCollectDrop" or "GiveClipToFriend" or "GetSendClipReward" or "FreeRefreshMap" or
            "SetWishClipId" or "ExchangeClip" or "GetClipsFromFriend" or "BuyRefreshMapTimes" or
            "ChangeFurnitureFoldByTmpId" or "SetBornArea" or "ChangeNpcSuit" or
            "ChangeGirlBeachSuitId" or "ChangeNpcSuitByAreaId" or "SetGroupFurIndex" or "SetPlayerRingInfo" or
            "GirlRegister" or "GirlRoomChange" or "DoDailyTalk" or "SetBedroomGirlId" or
            "ExchangeRoomGirl" or "GirlLeaveRoom" or "PubGameAchievementFinish";
        response["FuncName"] = noOp ? "CompleteAchievementRsp" : FuncNameMap.GetValueOrDefault(name, name);
        response["bSuccess"] = success;
        response["nResult"] = success ? 0 : 1;
        if (!success)
            response["sErr"] = "error.BadParam";
        return response.ToJsonString();
    }

    internal static string Success(JsonObject? extra = null) => CreateSuccessObject(extra).ToJsonString();

    internal static JsonObject CreateSuccessObject(JsonObject? extra = null)
    {
        var response = new JsonObject
        {
            ["bSuccess"] = true,
            ["nResult"] = 0
        };

        if (extra != null)
        {
            foreach (var (key, value) in extra)
                response[key] = value?.DeepClone();
        }

        return response;
    }
}

internal static class HouseJson
{
    internal static JsonObject? ParseObject(string json)
    {
        try
        {
            return JsonNode.Parse(json) as JsonObject;
        }
        catch
        {
            return null;
        }
    }

    internal static uint UInt(JsonNode? node, uint fallback = 0)
    {
        if (node is JsonValue value)
        {
            if (value.TryGetValue<uint>(out var number)) return number;
            if (value.TryGetValue<int>(out var signed) && signed >= 0) return (uint)signed;
            if (value.TryGetValue<string>(out var text) && uint.TryParse(text, out number)) return number;
        }
        return fallback;
    }

    internal static int NumField(JsonObject? obj, string name) => ToInt(obj?[name]);

    internal static int ToInt(JsonNode? node)
    {
        if (node == null) return 0;
        try
        {
            if (node is JsonValue value)
            {
                if (value.TryGetValue<int>(out var i)) return i;
                if (value.TryGetValue<uint>(out var u) && u <= int.MaxValue) return (int)u;
                if (value.TryGetValue<long>(out var l) && l is >= int.MinValue and <= int.MaxValue) return (int)l;
                if (value.TryGetValue<string>(out var s) && int.TryParse(s, out var parsed)) return parsed;
            }
        }
        catch
        {
        }
        return 0;
    }
}

internal static class HouseAttr
{
    internal const uint Gid = 101;
    internal const uint PlayerRingInfoSidBase = 3174;

    internal static uint Read(PlayerInstance player, uint sid)
    {
        var attr = player.Data.Attrs.FirstOrDefault(x => x.Gid == Gid && x.Sid == sid);
        return attr?.Val ?? 0;
    }

    // A move may touch multiple fingers. Commit the whole choice before notifying the UI.
    internal static async Task CommitChoice(Connection connection, string name,
        JsonObject response, Dictionary<uint, uint> changes)
    {
        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        var previous = new List<(PlayerAttr Attr, uint? Value)>();
        foreach (var (sid, value) in changes)
        {
            var attr = player.Data.Attrs.FirstOrDefault(x => x.Gid == Gid && x.Sid == sid);
            if ((attr?.Val ?? 0) == value)
                continue;
            var before = attr?.Val;
            attr ??= RewardGrant.GetOrCreateAttr(player, Gid, sid);
            previous.Add((attr, before));
            attr.Val = value;
        }
        var success = changes.Count > 0 && (previous.Count == 0 || DatabaseHelper.TrySaveDatabaseType(player.Data));
        foreach (var (attr, old) in previous)
        {
            if (!success)
            {
                if (old is { } original) attr.Val = original;
                else player.Data.Attrs.Remove(attr);
                continue;
            }
            RewardGrant.SyncAttr(player, sync, attr);
            await player.SendPacket(CmdIds.NtfSetAttr, new NtfSetAttr { Gid = Gid, Sid = attr.Sid, Val = attr.Val });
        }
        await CallGSRouter.SendScript(connection, "House_Request", HouseRequestScript.Reply(name, success, response), sync);
    }

    internal static async Task SetAsync(
        Connection connection,
        uint sid,
        uint value,
        NtfSyncPlayer sync,
        bool deleteIfZero = false,
        bool sendImmediate = false)
    {
        var player = connection.Player!;
        var attr = player.Data.Attrs.FirstOrDefault(x => x.Gid == Gid && x.Sid == sid);
        if (value == 0 && deleteIfZero)
        {
            if (attr != null)
                player.Data.Attrs.Remove(attr);
        }
        else
        {
            if (attr == null)
            {
                attr = new PlayerAttr { Gid = Gid, Sid = sid };
                player.Data.Attrs.Add(attr);
            }
            attr.Val = value;
        }

        sync.Custom[player.ToPackedAttrKey(Gid, sid)] = value;
        sync.Custom[player.ToShiftedAttrKey(Gid, sid)] = value;
        if (sendImmediate)
            await player.SendPacket(CmdIds.NtfSetAttr, new NtfSetAttr { Gid = Gid, Sid = sid, Val = value });
    }

}


// Private save slots. Keep at most one receipt per game for the client's reconnect callback.
internal static class HouseRound
{
    private const uint Group = 10012;
    internal const uint PubFlags = 20, PubSeed = 21, PubRank = 22, PubExp = 23;
    internal const uint ThrowGirl = 24, ThrowSeed = 25, ThrowExp = 26;

    internal static uint Read(PlayerInstance player, uint sid) =>
        player.Data.Attrs.FirstOrDefault(a => a.Gid == Group && a.Sid == sid)?.Val ?? 0;

    internal static void Set(PlayerInstance player, uint sid, uint value) =>
        RewardGrant.GetOrCreateAttr(player, Group, sid).Val = value;
}
