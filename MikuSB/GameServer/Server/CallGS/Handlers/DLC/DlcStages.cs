using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using static MikuSB.GameServer.Game.Exploration.ExplorationTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.DLC;

[CallGSApi("DLC_Chapter_EnterLevel")]
[CallGSApi("DLC_Chapter_Mopup")]
[CallGSApi("DLC_Chapter_LevelSettlement", Settlement = true)]
[CallGSApi("DLC_Chapter_LevelFail")]
[CallGSApi("DLC_Chapter_STAR_AWARD")]
internal sealed class DlcStages : ExplorationAction
{
    private const uint Slot = 200;
    private const string Chapters = "dlc/dlc1/chapter/chapter";

    // A former DLC can start after a main-story scene (e.g. 50101). Its
    // authoritative first-clear flag lives in GID 201, not the DLC run counter.
    private static bool Unlocked(Expedition e, JsonObject row)
    {
        if (e.Unlocked(row)) return true;
        var condition = row["Condition"];
        var prior = condition.U("2");
        return prior != 0 && e.Player.Data.Level >= condition.U("1") &&
            GameData.ChapterLevelData.ContainsKey(prior) && OfflineActivityQuests.HasStageClear(e.Player, prior);
    }

    internal override async Task<JsonNode> Run(Expedition e, string api, JsonObject p, JsonNode? raw)
    {
        if (api == "DLC_Chapter_STAR_AWARD")
        {
            var awards = new JsonArray();
            e.Index();
            foreach (var pair in raw.Values().OfType<JsonArray>())
            {
                var chapterId = pair.At(0).U();
                var index = pair.At(1).U();
                if (index == 0 || Find(Chapters, chapterId) is not { } chapter) continue;
                var rewards = await ExplorationStages.ClaimStars(e, chapter, 30, chapterId, index, false);
                foreach (var item in rewards) awards.Add(item?.DeepClone());
            }
            return awards;
        }

        var level = p.U("nID");
        if (api == "DLC_Chapter_LevelFail") return e.Fail(Slot, level);
        var id = p.U("nChapterID");
        var row = Find("dlc/dlc1/chapter/level", level);
        if (row == null || Find(Chapters, id) is not { } config || !config["Level"].Numbers().Contains(level))
            return Bad();
        var cost = (uint)row["ConsumeVigor"].Numbers().Sum(x => (long)x);
        var sweep = api == "DLC_Chapter_Mopup";
        uint count;
        if (api == "DLC_Chapter_LevelSettlement")
        {
            var run = e.Match(Slot, level, p.U("nSeed"));
            if (run == null || run.Chapter != id ||
                run.Options.U("season") is > 0 and var season && season != e.Get(15, 1)) return new JsonArray();
            OfflineState.Clear(e.Player, Slot);
            if (run.Free || p.ContainsKey("bWin") && !p["bWin"].Yes()) return new JsonArray();
            count = run.Count;
        }
        else
        {
            if (!Unlocked(e, config) || !Unlocked(e, row)) return Bad("error.condition_limit");
            count = p.ContainsKey("nMultiple") ? p.U("nMultiple") : 1;
            var free = !sweep && p["bFree"].Yes();
            if (count is 0 or > Chapter.StageSettlement.MaxSweeps || count > 1 && row.U("MultipleFight") == 0 ||
                p.U("nTeamID") == 0 || sweep && (!e.Passed(level) || row.U("MultipleFight") == 0)) return Bad();
            if (!free && cost * count > e.Player.Data.Vigor) return Bad("ui.TxtEnergyTips");
            if (!sweep)
                return e.Begin(Slot, new ExploreRun
                {
                    Level = level, Chapter = id, Team = p.U("nTeamID"), Count = count, Free = free,
                    Options = new JsonObject { ["season"] = e.Get(15, 1) }
                });
        }
        var vigor = cost * count;
        if (vigor > e.Player.Data.Vigor) return Bad("ui.TxtEnergyTips");
        if (vigor != 0)
        {
            e.Player.SpendVigor(vigor, e.Sync);
            OfflineEnergyExchange.AddVigor(e.Player, e.Sync, vigor);
            OfflineJigsawPuzzle.AddVigor(e.Player, e.Sync, vigor);
            OfflineActivityQuests.RecordEvent(e.Player, e.Sync, 4, 4, vigor);
        }
        var cleared = await ExplorationStages.Clear(e, row, sweep ? 0 : p.U("nStar"), count);
        if (!sweep) OfflineAchievements.RecordBattle(e.Player, e.Sync, p);
        OfflineSeasonProgress.RecordDlcClear(e.Player, e.Sync, id, count);
        return cleared;
    }
}
