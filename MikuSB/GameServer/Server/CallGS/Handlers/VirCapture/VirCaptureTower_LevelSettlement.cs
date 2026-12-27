using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Exploration.ExplorationTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.VirCapture;

[CallGSApi("VirCaptureTower_LevelSettlement", Settlement = true)]
[CallGSApi("VirCaptureTower_LevelFail")]
[CallGSApi("VirCaptureTower_GetStarAward")]
[CallGSApi("VirCaptureLevel_LevelSettlement", Settlement = true)]
[CallGSApi("VirCaptureTrial_EnterLevel")]
[CallGSApi("VirCaptureTrial_LevelSettlement", Settlement = true)]
[CallGSApi("VirCaptureTrial_LevelFail")]
internal sealed class CaptureBattles : ExplorationAction
{
    private const uint Map = 201, Tower = 202, Trial = 203;
    internal override async Task<JsonNode> Run(Expedition e, string api, JsonObject p, JsonNode? raw)
    {
        var level = p.U("nID");
        switch (api)
        {
            case "VirCaptureTower_LevelFail": return e.Fail(Tower, level);
            case "VirCaptureTrial_LevelFail": return e.Fail(Trial, level);
            case "VirCaptureTower_GetStarAward":
                var chapter = p.U("nChapterId");
                var index = p.U("nIndex");
                var cfg = Rows("dlc/vircapture/tower_chapter").FirstOrDefault(x =>
                    x.U("Difficult") == p.U("nDifficult") && x.U("ID") == chapter);
                if (cfg == null || index == 0 && p["nIndex"]?.ToString() != "-1") return Bad();
                var groups = await ExplorationStages.ClaimStars(e, cfg, 128, 140 + chapter, index, true);
                return new JsonObject { ["tbAwardList"] = groups };
            case "VirCaptureLevel_LevelSettlement":
                var region = p.U("nLevelID");
                if (e.Match(Map, region, p.U("nSeed")) == null || Find("dlc/vircapture/captureregion", region, "Id") == null)
                    return Bad();
                OfflineState.Clear(e.Player, Map);
                e.Pass(region);
                ExplorationMissions.Record(e, 216, ExplorationStages.KillCount(p["tbKill"]));
                return new JsonObject { ["nLevelID"] = region };
            case "VirCaptureTower_LevelSettlement":
                if (e.Match(Tower, level, p.U("nSeed")) == null || Find("dlc/vircapture/tower", level) is not { } tower)
                    return new JsonArray();
                OfflineState.Clear(e.Player, Tower);
                if (p.ContainsKey("bWin") && !p["bWin"].Yes()) return new JsonArray();
                var cleared = await ExplorationStages.Clear(e, tower, p.U("nStar"));
                OfflineAchievements.RecordDestructibles(e.Player, e.Sync, p);
                return cleared;
        }

        var trial = Find("dlc/vircapture/trial", level);
        if (trial == null) return Bad();
        if (api == "VirCaptureTrial_EnterLevel")
        {
            var season = Find("dlc/vircapture/trial_timelist", e.Get(128, 6), "Id") ?? Latest("dlc/vircapture/trial_timelist");
            if (season == null || season.U("TrialId") != level || p.U("nTeamID") == 0) return Bad();
            if (e.Get(128, 3) < season["Condition"].U("20")) return Bad("tip.LevelLocked");
            var team = p.U("nTeamID");
            return e.Begin(Trial, new ExploreRun { Level = level, Team = team, Chapter = season.U("Id"),
                Options = new JsonObject { ["Lineup"] = TrialLineup(e, team) } });
        }
        var run = e.Match(Trial, level, p.U("nSeed"));
        if (run == null || run.Chapter != 0 && e.Get(128, 6) != 0 && run.Chapter != e.Get(128, 6) ||
            ExplorationStages.Score(trial["Score"], p) is not { } score) return Bad();
        var lineup = (run.Options?["Lineup"] as JsonArray) ?? TrialLineup(e, run.Team);
        if (p["tbTrialCard"] != null)
        {
            if (p["tbTrialCard"] is not JsonArray { Count: 3 } cards) return Bad();
            var allowed = trial["TrialCard"].Numbers().ToHashSet();
            for (int i = 0; i < 3; i++)
            {
                if (cards[i] is not JsonValue v || !uint.TryParse(v.ToString(), out var card)) return Bad();
                if (card == 0) continue;
                if (!allowed.Remove(card)) return Bad();
                lineup[i + 1] = card.ToString();
            }
        }
        OfflineState.Clear(e.Player, Trial);
        if (score > e.Get(128, 7))
        {
            e.Set(128, 7, score);
            lineup[0] = score;
            e.Str(57, 2, lineup);
        }
        e.Pass(level);
        ExplorationMissions.Record(e, 203, score, maximum: true);
        OfflineAchievements.RecordDestructibles(e.Player, e.Sync, p);
        return new JsonObject { ["nScore"] = score, ["tbAward"] = new JsonArray() };
    }

    // VirCapture.GetTrialHistoryFormation reads score, 3 player slots and 5 monster GDPL strings.
    private static JsonArray TrialLineup(Expedition e, uint team)
    {
        var lineup = e.Player.LineupManager?.LineupData.LineupInfo.GetValueOrDefault((int)team);
        var result = new JsonArray(0, lineup?.Member1 ?? 0, lineup?.Member2 ?? 0, lineup?.Member3 ?? 0);
        var monsters = e.Str(57, 1).Numbers();
        for (int i = 0; i < 5; i++)
        {
            var item = e.Player.InventoryManager.GetNormalItem(monsters.ElementAtOrDefault(i));
            if (item != null && GameData.MonsterCardData.TryGetValue(item.TemplateId, out var card))
                result.Add($"{card.Genre}-{card.Detail}-{card.Particular}-{card.Level}");
            else result.Add(0);
        }
        return result;
    }
}
