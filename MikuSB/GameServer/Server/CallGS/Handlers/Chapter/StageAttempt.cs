using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Database;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.House;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Chapter;

internal readonly record struct StageSweep(uint LevelId, uint Multiple, uint TeamId)
{
    internal static StageSweep? Parse(string param, bool daily)
    {
        var input = ScriptRequest.Parse(param);
        if (input == null)
            return null;
        var level = StageSettlement.ReadUInt(input[daily ? "nLevelID" : "nID"]);
        var runs = daily && !input.ContainsKey("nMultiple") ? 1u : StageSettlement.ReadUInt(input["nMultiple"]);
        var team = daily && input.ContainsKey("nTeamID") ? StageSettlement.ReadUInt(input["nTeamID"]) : 1u;
        if (level == 0 || runs is 0 or > StageSettlement.MaxSweeps || team is 0 or > int.MaxValue)
            return null;
        return new StageSweep(level, runs, team);
    }
}

internal static class StageAttempt
{
    // Reconnect can deliver the same result on a new connection. A player has one active combat stage.
    private const uint Group = 10012;
    private const uint Level = 3;
    private const uint Seed = 4;
    private const uint Team = 8;
    private const uint TrialSlot = 9;

    private static bool Matches(string api, uint level) => api switch
    {
        "Chapter_EnterLevel" or "Chapter_LevelSettlement" or "Chapter_LevelSettle" or "Chapter_LevelFail" =>
            GameData.ChapterLevelData.ContainsKey(level),
        "Daily_EnterLevel" or "Daily_LevelSettlement" or "Daily_LevelFail" => GameData.DailyLevelData.ContainsKey(level),
        "Role_EnterLevel" or "Role_LevelSettlement" or "Role_LevelFail" => GameData.RoleLevelData.ContainsKey(level),
        _ => false
    };

    public static Task Enter(Connection connection, string api, string param)
    {
        var request = ScriptRequest.ParseNode(param);
        var team = request is JsonObject obj ? StageSettlement.ReadUInt(obj["nTeamID"]) : 0;
        var seed = Begin(connection.Player!, api, StageSettlement.ReadLevelId(request), team);
        var result = seed == 0 ? """{"sErr":"error.BadParam"}""" : $$"""{"nSeed":{{seed}}}""";
        return CallGSRouter.SendScript(connection, api, result);
    }

    internal static uint Begin(PlayerInstance player, string api, uint level, uint team = 0)
    {
        if (!Matches(api, level))
            return 0;
        return Start(player, level, OfflineHouse.CaptureTeam(player, team), 0);
    }

    internal static uint BeginTrial(PlayerInstance player, uint level, uint slot) => Start(player, level, 0, slot);

    private static uint Start(PlayerInstance player, uint level, uint team, uint trial)
    {
        if (player.Connection != null)
            player.Connection.LastSettlement = null;
        var attr = RewardGrant.GetOrCreateAttr(player, Group, Seed);
        var seed = (uint)Random.Shared.Next(1, 1_000_000_000);
        if (seed == attr.Val)
            seed++;
        attr.Val = seed;
        RewardGrant.GetOrCreateAttr(player, Group, Level).Val = level;
        RewardGrant.GetOrCreateAttr(player, Group, Team).Val = team;
        RewardGrant.GetOrCreateAttr(player, Group, TrialSlot).Val = trial;
        DatabaseHelper.SaveDatabaseType(player.Data);
        return seed;
    }

    internal static bool Finish(PlayerInstance player, uint level, uint? seed, uint trial = 0)
    {
        var current = player.Data.Attrs.FirstOrDefault(a => a.Gid == Group && a.Sid == Seed);
        if (current is not { Val: > 0 } || seed.HasValue && seed != current.Val ||
            !player.Data.Attrs.Any(a => a.Gid == Group && a.Sid == Level && a.Val == level) ||
            (player.Data.Attrs.FirstOrDefault(a => a.Gid == Group && a.Sid == TrialSlot)?.Val ?? 0) != trial)
            return false;
        current.Val = 0;
        return true;
    }

    public static void Fail(PlayerInstance player, JsonNode? request, string? api = null)
    {
        var level = StageSettlement.ReadLevelId(request);
        if (api != null && !Matches(api, level)) return;
        var seed = request is JsonObject obj && obj.ContainsKey("nSeed") ? StageSettlement.ReadUInt(obj["nSeed"]) : (uint?)null;
        if (Finish(player, level, seed))
            DatabaseHelper.SaveDatabaseType(player.Data);
    }

    public static Task<(JsonNode Payload, NtfSyncPlayer Sync)> Settle(PlayerInstance player, string api, JsonNode? request)
    {
        var level = StageSettlement.ReadLevelId(request);
        if (api == "Chapter_NewPrologueSettlement")
        {
            // The guide can skip consecutive story scenes without sending a separate seed for each.
            if (GameData.PrologueLevels.Contains(level) && GameData.ChapterLevelData.ContainsKey(level) &&
                !OfflineActivityQuests.HasStageClear(player, level))
                return StageSettlement.GrantAsync(player, request, wrapShowAward: true);

            JsonNode empty = new JsonObject { ["tbShowAward"] = new JsonArray() };
            if (request is JsonObject source && source["bWaitServer"] is { } wait)
                empty["bWaitServer"] = wait.DeepClone();
            return Task.FromResult((empty, new NtfSyncPlayer()));
        }

        if (Matches(api, level) && request is JsonObject obj && Finish(player, level, StageSettlement.ReadUInt(obj["nSeed"])))
        {
            var team = player.Data.Attrs.FirstOrDefault(a => a.Gid == Group && a.Sid == Team)?.Val ?? 0;
            return StageSettlement.GrantWithTeamAsync(player, request, wrapShowAward: false, team);
        }

        return Task.FromResult(((JsonNode)new JsonArray(), new NtfSyncPlayer()));
    }
}
