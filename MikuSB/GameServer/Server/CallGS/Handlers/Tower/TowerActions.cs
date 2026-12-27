using MikuSB.GameServer.Game.Festival;
using MikuSB.GameServer.Game.Player;
using static MikuSB.GameServer.Game.Festival.FestivalData;
using System.Numerics;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Tower;

[CallGSApi("ClimbTowerLogic_TowerGiveUp")]
[CallGSApi("TowerEventChapter_LevelFail")]
[CallGSApi("TowerEventLogic_GetReward")]
[CallGSApi("ClimbTower_EnterLevel")]
[CallGSApi("ClimbTower_LevelSettlement", Settlement = true)]
[CallGSApi("ClimbTower_Award")]
internal sealed class TowerActions : FestivalAction
{
    internal const uint EventSlot = 302;
    private const uint ClimbSlot = 303;
    private const string Root = "dlc/climb_tower/climbtower_";

    internal override async Task<JsonNode> Apply(FestivalPlayer p, string api, JsonObject req, JsonArray? list)
    {
        switch (api)
        {
            case "ClimbTowerLogic_TowerGiveUp":
                var section = (int)req.U("nType");
                if (section is not (1 or 2)) return Error();
                var checkpoint = p.Get(3, TowerProgress.CheckpointSid(section)) & 0x00ff_ffff;
                if (!TowerProgress.ClearCheckpoint(p.Player, p.Sync, section, checkpoint)) return Error();
                if (TowerProgress.Playing(p.Player, checkpoint)) TowerProgress.Finish(p.Player);
                return new JsonObject();
            case "TowerEventChapter_LevelFail":
                if (p.Run(EventSlot, req.U("nID"), req.U("nSeed"), req.ContainsKey("nSeed")) is not { Result: null } active) return Error();
                active.Result = new JsonObject { ["items"] = Error() };
                OfflineState.Write(p.Player, EventSlot, active);
                return new JsonObject();
            case "TowerEventLogic_GetReward": return await EventReward(p, req);
        }

        var season = Row(Root + "season", p.Get(174, 1));
        if (season == null) return Error();
        var battles = season["Battles"].Ids();
        if (api == "ClimbTower_Award") return await ClimbAward(p, req, battles);
        var id = req.U("nId");
        var battle = Row(Root + "battle", id);
        var level = battle.U("Level");
        if (!battles.Contains(id) || Row(Root + "level", level) is not { } cfg) return Error();
        if (api == "ClimbTower_EnterLevel")
        {
            if (req.U("nTeamId") is 0 or > int.MaxValue || req.ContainsKey("nBuffId") &&
                !battle!["Buffs"].Ids().Contains(req.U("nBuffId"))) return Error();
            return new JsonObject { ["nSeed"] = p.Begin(ClimbSlot, id, p.Get(174, 1)) };
        }

        var run = p.Run(ClimbSlot, id, req.U("nSeed"));
        if (run == null || run.Mode != p.Get(174, 1) || req["bSuccess"] is not JsonValue flag ||
            !flag.TryGetValue<bool>(out var won)) return Error();
        if (run.Result != null) return run.Won.HasValue && run.Won != won ? Error() : run.Result;
        if (won && req.ContainsKey("nStar") && (req["nStar"] is not JsonValue value || !value.TryGetValue<uint>(out _))) return Error();
        run.Won = won;
        var drops = new JsonArray();
        if (won)
        {
            var starCount = (cfg["StarCondition"] as JsonArray)?.Count ?? 0;
            var stars = req.U("nStar") & ((1u << Math.Min(8, starCount)) - 1);
            if (p.Get(22, level) == 0 && (p.Get(21, level) & 256) == 0)
                drops = await p.Give(cfg["FirstDropID"].Ids().SelectMany(FestivalDrops.Items));
            p.Set(21, level, p.Get(21, level) | 256 | stars);
            p.Inc(22, level);
        }
        run.Result = new JsonObject { ["tbAward"] = drops };
        OfflineState.Write(p.Player, ClimbSlot, run);
        return run.Result;
    }

    private static async Task<JsonObject> EventReward(FestivalPlayer p, JsonObject req)
    {
        var id = req.U("nChapterID");
        var group = req.U("nGroup");
        if (Row("challenge/tower_event/award", id, "ChapterID") is not { } awards ||
            Row("challenge/tower_event/chapter", id) is not { } chapter ||
            req["nGroup"] != null && group is not (1 or 2 or 3)) return Error();
        var passes = p.Values(22);
        var count = chapter["Level"].Ids().Count(level => passes.GetValueOrDefault(level) > 0);
        var flags = p.Get(13, id);
        var items = new List<uint[]>();
        for (var i = 1; i <= 3; i++)
        {
            var shift = 4 * i;
            if (group != 0 && group != i || ((flags >> shift) & 15) != 0 || count < awards.U("LevelCount" + i) ||
                awards["Award" + i].Awards() is not { Length: > 0 } reward) continue;
            items.AddRange(reward);
            flags |= 1u << shift;
        }
        if (items.Count != 0) p.Set(13, id, flags);
        return new JsonObject { ["tbRewards"] = await p.Give(items) };
    }

    private static async Task<JsonObject> ClimbAward(FestivalPlayer p, JsonObject req, uint[] battles)
    {
        var ids = req["tbList"].Ids();
        if (ids.Length is 0 or >= 20) return Error();
        var states = p.Values(21);
        var stars = battles.Select(id => Row(Root + "battle", id)).Where(b => b.U("Type") == 2)
            .Sum(b => BitOperations.PopCount(states.GetValueOrDefault(b.U("Level")) & 255));
        var granted = new JsonArray();
        var awards = new JsonArray();
        foreach (var id in ids.Distinct())
        {
            if (Row(Root + "reward", id) is not { } cfg || p.Get(174, 9 + id) != 0 || stars < cfg.U("TargetNum") ||
                cfg["Reward"].Awards() is not { Length: > 0 } items) continue;
            p.Set(174, 9 + id, 1);
            granted.Add(id);
            awards.Add(await p.Give(items));
        }
        return new JsonObject { ["tbList"] = granted, ["tbAwardList"] = awards };
    }
}
