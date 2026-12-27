using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.Database;
using MikuSB.Data;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server.CallGS.Handlers.Chapter;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Activity;

public static class GachaTryRequest
{
    // Different activities can reuse the same level. Store the activity and its 1-based bit index together.
    internal readonly record struct Trial(uint Activity, uint Index, GachaTryGirlExcel Girl)
    {
        internal uint Slot => (Activity << 5) | Index;
    }

    internal static Trial? Read(JsonObject? request)
    {
        var activity = ScriptRequest.UInt(request?["nActId"]);
        var index = ScriptRequest.UInt(request?["nGirlIdx"]);
        var level = ScriptRequest.UInt(request?["nLevelID"]);
        if (activity > uint.MaxValue >> 5 || !OfflineActivityState.IsPublished(activity) ||
            index is 0 or > 31 || level == 0)
            return null;

        var girls = GetGirls(activity);
        return index <= girls.Count && GameData.GachaTryGirlData.TryGetValue(girls[(int)index - 1], out var girl) &&
               girl.LevelId == level ? new Trial(activity, index, girl) : null;
    }

    public static IReadOnlyList<uint> GetGirls(uint activityId)
    {
        if (GameData.GachaTryData.TryGetValue(activityId, out var config))
            return config.TryGirl;
        return OfflineGachaTryAdditions.TryGetGirls(activityId, out var additions) ? additions : [];
    }
}

[CallGSApi("GachaTry_EnterLevel")]
public sealed class GachaTry_EnterLevel : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        var result = GachaTryRequest.Read(ScriptRequest.Parse(param)) is { } trial
            ? JsonSerializer.Serialize(new { nSeed = StageAttempt.BeginTrial(connection.Player!, trial.Girl.LevelId, trial.Slot) })
            : "{\"err\":\"error.BadParam\"}";
        return CallGSRouter.SendScript(connection, "GachaTry_EnterLevel", result);
    }
}

[CallGSApi("GachaTry_LevelSettlement")]
public sealed class GachaTry_LevelSettlement : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var (payload, sync) = await Settle(connection.Player!, ScriptRequest.Parse(param));
        await CallGSRouter.SendScript(connection, "GachaTry_LevelSettlement", payload.ToJsonString(), sync!);
    }

    internal static async Task<(JsonNode Payload, NtfSyncPlayer? Sync)> Settle(PlayerInstance player, JsonObject? request)
    {
        if (GachaTryRequest.Read(request) is not { } trial ||
            !StageAttempt.Finish(player, trial.Girl.LevelId, ScriptRequest.UInt(request?["nSeed"]), trial.Slot))
            return (new JsonArray(), null);

        var attr = RewardGrant.GetOrCreateAttr(player, OfflineActivityState.GroupId, trial.Activity * 10 + 3);
        var bit = 1u << (int)trial.Index;
        if ((attr.Val & bit) != 0 || StageSettlement.IsExplicitFail(request))
        {
            DatabaseHelper.SaveDatabaseType(player.Data);
            return (new JsonArray(), null);
        }

        var sync = new NtfSyncPlayer();
        await RewardGrant.GrantManyAsync(player, sync, trial.Girl.Reward);
        attr.Val |= bit;
        RewardGrant.SyncAttr(player, sync, attr);
        RewardGrant.Save(player);
        return (RewardGrant.ToAwardArray(trial.Girl.Reward), sync);
    }
}

[CallGSApi("GacheTry_GetAlreadyPassedAward")]
public sealed class GachaTry_GetAlreadyPassedAward : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        const string api = "GacheTry_GetAlreadyPassedAward";
        var id = ScriptRequest.UInt(ScriptRequest.Parse(param)?["nActId"]);
        if (id == 0 || !OfflineActivityState.IsPublished(id) || !GameData.ActivityData.TryGetValue(id, out var activity) ||
            activity.Class != "gacha_try")
        {
            await CallGSRouter.SendScript(connection, api, """{"sErr":"error.BadParam"}""");
            return;
        }

        var player = connection.Player!;
        var trials = player.Data.Attrs.Where(x => x.Gid == OfflineActivityState.GroupId && x.Sid % 10 == 3 && x.Val != 0)
            .ToDictionary(x => x.Sid / 10, x => x.Val);
        var passedGirls = new HashSet<uint>();
        foreach (var (trialId, flags) in trials)
        {
            var girls = GachaTryRequest.GetGirls(trialId);
            for (var index = 0; index < girls.Count && index < 31; index++)
            {
                if ((flags & (1u << (index + 1))) != 0)
                    passedGirls.Add(girls[index]);
            }
        }

        var sync = new NtfSyncPlayer();
        var awardList = new List<System.Text.Json.Nodes.JsonArray>();
        foreach (var other in GameData.ActivityData.Values)
        {
            if (other.Class != "gacha_try" || other.GroupId != activity.GroupId || !OfflineActivityState.IsPublished(other.Id))
                continue;
            var girls = GachaTryRequest.GetGirls(other.Id);
            var flags = trials.GetValueOrDefault(other.Id);
            for (var index = 0; index < girls.Count && index < 31; index++)
            {
                var bit = 1u << (index + 1);
                if ((flags & bit) != 0 || !passedGirls.Contains(girls[index]) ||
                    !GameData.GachaTryGirlData.TryGetValue(girls[index], out var girl))
                    continue;
                await RewardGrant.GrantManyAsync(player, sync, girl.Reward);
                awardList.Add(RewardGrant.ToAwardArray(girl.Reward));
                flags |= bit;
            }

            if (flags == trials.GetValueOrDefault(other.Id))
                continue;
            var attr = RewardGrant.GetOrCreateAttr(player, OfflineActivityState.GroupId, other.Id * 10 + 3);
            attr.Val = flags;
            RewardGrant.SyncAttr(player, sync, attr);
        }

        if (awardList.Count == 0)
        {
            await CallGSRouter.SendScript(connection, api, """{"sErr":"error.BadParam"}""");
            return;
        }
        RewardGrant.Save(player);
        await CallGSRouter.SendScript(connection, api, JsonSerializer.Serialize(new { nActId = id, tbAwardList = awardList }), sync);
    }
}

[CallGSApi("GachaTry_LevelFail")]
public sealed class GachaTry_LevelFail : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        Fail(connection.Player!, ScriptRequest.Parse(param));
        return Task.CompletedTask;
    }

    internal static void Fail(PlayerInstance player, JsonObject? request)
    {
        // The failure message in GachaTry.lua omits nSeed.
        uint? seed = request?.ContainsKey("nSeed") == true ? ScriptRequest.UInt(request["nSeed"]) : null;
        if (GachaTryRequest.Read(request) is { } trial &&
            StageAttempt.Finish(player, trial.Girl.LevelId, seed, trial.Slot))
            DatabaseHelper.SaveDatabaseType(player.Data);
    }
}
