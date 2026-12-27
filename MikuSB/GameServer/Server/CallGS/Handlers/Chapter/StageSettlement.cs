using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.House;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.Daily;
using MikuSB.Proto;
using MikuSB.Util;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Chapter;

internal static class StageSettlement
{
    private static readonly Logger Logger = new("Stage");

    // Current player/moppingup.json permits nine runs for both daily and role stages.
    internal const uint MaxSweeps = 9;

    public static Task<(JsonNode Payload, NtfSyncPlayer Sync)> GrantAsync(
        PlayerInstance player, JsonNode? tbParam, bool wrapShowAward) =>
        GrantWithTeamAsync(player, tbParam, wrapShowAward, 0);

    internal static async Task<(JsonNode Payload, NtfSyncPlayer Sync)> GrantWithTeamAsync(
        PlayerInstance player,
        JsonNode? tbParam,
        bool wrapShowAward,
        uint team)
    {
        var sync = new NtfSyncPlayer();
        var awards = new List<List<uint>>();
        var levelId = ReadLevelId(tbParam);
        if (levelId == 0)
        {
            Logger.Warn($"Settlement missing level id: {tbParam?.ToJsonString() ?? "null"}");
            JsonNode empty = wrapShowAward
                ? new JsonObject { ["tbShowAward"] = new JsonArray() }
                : new JsonArray();
            return (empty, sync);
        }

        if (IsExplicitFail(tbParam) ||
            (GameData.RoleLevelData.TryGetValue(levelId, out var role) && OfflineRoleStory.IsReplay(role) &&
             OfflineRoleStory.ConsumeReplay(player, sync, role, 1) != null))
        {
            DatabaseHelper.SaveDatabaseType(player.Data);
            JsonNode empty = wrapShowAward
                ? new JsonObject { ["tbShowAward"] = new JsonArray() }
                : new JsonArray();
            return (empty, sync);
        }

        var firstClear = !OfflineActivityQuests.HasStageClear(player, levelId);
        var doubled = OfflineMultDrop.Consume(player, sync, levelId, 1) != 0;
        CollectStageAwards(levelId, firstClear, awards, doubled);
        awards = MergeAwards(awards);
        await RewardGrant.GrantManyAsync(player, sync, awards);
        RecordStageActivityProgress(player, sync, levelId, 1);
        if (!wrapShowAward && tbParam is JsonObject report)
            OfflineAchievements.RecordBattle(player, sync, report, !GameData.RoleLevelData.ContainsKey(levelId));
        if (tbParam is JsonObject resultData && GameData.ChapterLevelData.TryGetValue(levelId, out var chapter))
        {
            var stars = ReadUInt(resultData["nStar"]) & chapter.StarMask;
            if (stars != 0)
            {
                var progress = RewardGrant.GetOrCreateAttr(player, 21, levelId);
                progress.Val |= stars;
                RewardGrant.SyncAttr(player, sync, progress);
            }
        }

        if (firstClear)
        {
            var attr = RewardGrant.GetOrCreateAttr(player, OfflineActivityQuests.StageClearGroup, levelId);
            attr.Val = 1;
            RewardGrant.SyncAttr(player, sync, attr);
            OfflineLimitedTrial.OnStageClear(player, sync, levelId);
            if (GameData.ChapterLevelData.ContainsKey(levelId))
                OfflineActivityQuests.RecordChapterProgress(player, sync);
            else if (GameData.DailyLevelData.TryGetValue(levelId, out var daily) &&
                     daily.Type == DailyLevelExcel.CombatTrainingType)
                OfflineActivityQuests.RecordCombatTraining(player, sync);
        }

        RecordStageGrowth(player, sync, levelId, 1, team);
        RewardGrant.Save(player);
        Logger.Info($"Settlement level={levelId} first={firstClear} awards={awards.Count}");

        var awardArray = RewardGrant.ToAwardArray(awards);
        if (wrapShowAward)
        {
            var result = new JsonObject { ["tbShowAward"] = awardArray };
            if (tbParam is JsonObject source && source.TryGetPropertyValue("bWaitServer", out var wait))
                result["bWaitServer"] = wait?.DeepClone();
            return (result, sync);
        }

        // Settlement.ShowAwardItems iterates an outer list of award groups.
        // Each group is itself the normal GDPLN award array.  Returning the
        // inner list directly makes it interpret the five GDPLN numbers as
        // separate awards, hence the repeated "2" rows in direct battles.
        return (new JsonArray { awardArray }, sync);
    }

    public static async Task<(JsonArray Awards, NtfSyncPlayer Sync)> GrantMoppingUpAsync(
        PlayerInstance player,
        JsonNode? tbParam,
        uint multiple,
        NtfSyncPlayer? sync = null)
    {
        sync ??= new NtfSyncPlayer();
        var levelId = ReadLevelId(tbParam);
        if (levelId == 0 || multiple is 0 or > MaxSweeps)
        {
            Logger.Warn($"Invalid mopping-up level={levelId} multiple={multiple}");
            return (new JsonArray(), sync);
        }

        var allAwards = new List<List<uint>>();
        var team = tbParam is JsonObject request ? OfflineHouse.CaptureTeam(player, ReadUInt(request["nTeamID"])) : 0;
        var results = new JsonArray();
        var doubled = OfflineMultDrop.Consume(player, sync, levelId, multiple);
        for (var i = 0u; i < multiple; i++)
        {
            var attemptAwards = new List<List<uint>>();
            CollectStageAwards(levelId, firstClear: false, attemptAwards, i < doubled);
            attemptAwards = MergeAwards(attemptAwards);
            allAwards.AddRange(attemptAwards);

            // MopupResult renders one award-list per sweep.  Returning one
            // flattened list makes it treat each GDPL number as a separate row.
            results.Add(RewardGrant.ToAwardArray(attemptAwards));
        }

        await RewardGrant.GrantManyAsync(player, sync, allAwards);
        RecordStageActivityProgress(player, sync, levelId, multiple);
        RecordStageGrowth(player, sync, levelId, multiple, team);
        RewardGrant.Save(player);
        Logger.Info($"MoppingUp level={levelId} multiple={multiple} awards={allAwards.Count}");
        return (results, sync);
    }

    private static void RecordStageGrowth(PlayerInstance player, NtfSyncPlayer sync, uint levelId, uint attempts, uint team)
    {
        uint cost = 0;
        int exp = 0;
        if (GameData.ChapterLevelData.TryGetValue(levelId, out var chapter))
        {
            cost = chapter.VigorCost;
            exp = chapter.PlayerExp;
        }
        else if (GameData.DailyLevelData.TryGetValue(levelId, out var daily))
        {
            cost = daily.VigorCost;
            exp = daily.PlayerExp;
        }
        else if (GameData.RoleLevelData.TryGetValue(levelId, out var role))
        {
            cost = role.VigorCost;
            exp = role.PlayerExp;
        }
        OfflinePlayerGrowth.GrantStageExperience(player, sync, exp, attempts);
        uint vigor = cost * attempts;
        OfflineHouse.GrantBattleFavor(player, sync, team, vigor);
        if (vigor == 0)
            return;

        OfflineEnergyExchange.AddVigor(player, sync, vigor);
        OfflineJigsawPuzzle.AddVigor(player, sync, vigor);
        OfflineActivityQuests.RecordEvent(player, sync, 4, 4, vigor);
    }

    private static void RecordStageActivityProgress(PlayerInstance player, NtfSyncPlayer sync, uint levelId, uint attempts)
    {
        if (GameData.DailyLevelData.TryGetValue(levelId, out var daily))
        {
            DailyLogistics.Record(player, sync, daily, attempts);
            OfflineActivityQuests.RecordEvent(player, sync, daily.Type == DailyLevelExcel.CombatTrainingType ? 91u : 10u,
                levelId, attempts);
            if (OfflineMultDrop.IsRegularAction(levelId))
                OfflineActivityQuests.RecordEvent(player, sync, 60, 2, attempts);
        }
        else if (GameData.RoleLevelData.TryGetValue(levelId, out var role))
            OfflineRoleStory.RecordPass(player, sync, role, attempts);
        else if (!GameData.ChapterLevelData.ContainsKey(levelId))
            return;
        OfflineActivityQuests.RecordEvent(player, sync, 2, levelId, attempts);
        OfflineActivityQuests.RecordEvent(player, sync, 14, levelId, attempts);
    }

    private static void CollectStageAwards(uint levelId, bool firstClear, List<List<uint>> awards, bool doubleDrops)
    {
        List<uint> firstDrop = [];
        List<uint> baseDrop = [];
        List<uint> randomDrop = [];
        List<List<uint>> showAward = [];
        List<List<uint>> showFirst = [];

        if (GameData.ChapterLevelData.TryGetValue(levelId, out var chapter))
        {
            firstDrop = chapter.FirstDropIds;
            baseDrop = chapter.BaseDropIds;
            randomDrop = chapter.RandomDropIds;
            showAward = chapter.ShowAward;
            showFirst = chapter.ShowFirstAward;
        }
        else if (GameData.DailyLevelData.TryGetValue(levelId, out var daily))
        {
            firstDrop = daily.FirstDropIds;
            baseDrop = daily.BaseDropIds;
            randomDrop = daily.RandomDropIds;
            showAward = daily.ShowAward;
            showFirst = daily.ShowFirstAward;
        }
        else if (GameData.RoleLevelData.TryGetValue(levelId, out var role))
        {
            firstDrop = role.FirstDropIds;
            baseDrop = role.BaseDropIds;
            randomDrop = role.RandomDropIds;
            showAward = role.ShowAward;
            showFirst = role.ShowFirstAward;
        }

        var beforeRegularDrops = awards.Count;
        foreach (var dropId in baseDrop)
            AddRows(awards, RollDrop(dropId));
        foreach (var dropId in randomDrop)
            AddRows(awards, RollDrop(dropId));

        // ShowAward is UI metadata.  The base/random drop tables are the actual
        // rewards and usually contain the same rows, so never grant both.
        if (awards.Count == beforeRegularDrops)
            AddRows(awards, showAward);
        if (doubleDrops)
            awards.AddRange(awards.Skip(beforeRegularDrops).ToArray());

        if (firstClear)
        {
            var beforeFirstDrops = awards.Count;
            foreach (var dropId in firstDrop)
                AddRows(awards, RollDrop(dropId));
            if (awards.Count == beforeFirstDrops)
                AddRows(awards, showFirst);
        }
    }

    private static void AddRows(List<List<uint>> dest, IEnumerable<List<uint>> rows)
    {
        foreach (var row in rows)
        {
            if (row.Count >= 4)
                dest.Add(row);
        }
    }

    private static List<List<uint>> RollDrop(uint dropId)
    {
        var result = new List<List<uint>>();
        if (!GameData.DropData.TryGetValue(dropId, out var drop))
            return result;

        foreach (var groupId in drop.GroupIds())
        {
            if (!GameData.DropGroupData.TryGetValue(groupId, out var group))
                continue;
            result.AddRange(group.Roll(Random.Shared));
        }

        return result;
    }

    private static List<List<uint>> MergeAwards(IEnumerable<List<uint>> awards)
    {
        var merged = new Dictionary<(uint Genre, uint Detail, uint Particular, uint Level), uint>();
        foreach (var row in awards)
        {
            if (row.Count < 4)
                continue;

            var key = (row[0], row[1], row[2], row[3]);
            var count = row.Count >= 5 ? Math.Max(1u, row[4]) : 1u;
            merged[key] = merged.GetValueOrDefault(key) + count;
        }

        return merged.Select(x => new List<uint>
        {
            x.Key.Genre,
            x.Key.Detail,
            x.Key.Particular,
            x.Key.Level,
            x.Value
        }).ToList();
    }

    internal static bool IsExplicitFail(JsonNode? tbParam)
    {
        if (tbParam is not JsonObject obj)
            return false;
        if (obj.TryGetPropertyValue("bWin", out var win) && win is JsonValue winVal && winVal.TryGetValue<bool>(out var bWin))
            return !bWin;
        if (obj.TryGetPropertyValue("bSuccess", out var success) && success is JsonValue successVal && successVal.TryGetValue<bool>(out var bSuccess))
            return !bSuccess;
        return false;
    }

    internal static uint ReadLevelId(JsonNode? tbParam)
    {
        if (tbParam is JsonValue direct)
            return ReadUInt(direct);
        if (tbParam is not JsonObject obj)
            return 0;

        // Daily_EnterLevel sends both the dungeon category (nID) and the stage (nLevelID).
        foreach (var key in new[] { "nLevelID", "nLevelId", "nId", "nID", "nLevel", "nStageId", "nStageID" })
        {
            if (obj.TryGetPropertyValue(key, out var node))
            {
                var id = ReadUInt(node);
                if (id > 0)
                    return id;
            }
        }

        return 0;
    }

    internal static uint ReadUInt(JsonNode? node)
    {
        if (node is not JsonValue value)
            return 0;
        if (value.TryGetValue<uint>(out var u))
            return u;
        if (value.TryGetValue<int>(out var i) && i > 0)
            return (uint)i;
        if (value.TryGetValue<long>(out var l) && l is > 0 and <= uint.MaxValue)
            return (uint)l;
        if (uint.TryParse(ScriptRequest.Text(value), out var parsed))
            return parsed;
        return 0;
    }
}
