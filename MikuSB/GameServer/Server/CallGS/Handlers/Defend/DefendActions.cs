using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Exploration.ExplorationTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Defend;

[CallGSApi("DefendLogic_CheckOpenAct")]
[CallGSApi("DefendLogic_SelectDiff")]
[CallGSApi("DefendLogic_EnterLevel")]
[CallGSApi("DefendLogic_SaveFightData", Settlement = true)]
[CallGSApi("DefendLogic_LevelSettlement", Settlement = true)]
[CallGSApi("DefendLogic_GetReward")]
[CallGSApi("DefendLogic_GetLevelAward")]
internal sealed partial class DefendActions : ExplorationAction
{
    private const uint G = 10, Slot = 225;
    private const string Dir = "challenge/defend/";
    private static JsonObject? Season(Expedition e) =>
        Find(Dir + "defend_act", e.Get(G, 0)) ?? Latest(Dir + "defend_act");
    private static IEnumerable<JsonObject> Levels(JsonObject act) =>
        (act["LevelId"].U() is > 0 and var single ? new[] { single } : act["LevelId"].Numbers())
            .Select(id => Find(Dir + "level", id, "LevelId")).OfType<JsonObject>();
    private static readonly ExplorationCache<ILookup<uint, JsonObject>> Awards = new(() =>
        Rows(Dir + "levelaward_list").ToLookup(x => x.U("ActID")));
    private static IEnumerable<JsonObject> Tiers(uint id) => Awards.Value[id];

    internal static JsonObject Open(Expedition e)
    {
        var act = Season(e);
        var response = e.Open(act, G, 0, "ID");
        response["nBeginTime"] = response["nStartTime"]?.DeepClone();
        if (act != null && e.Get(G, 8) == 0 && Levels(act).FirstOrDefault() is { } first)
            Select(e, first.U("Diff"));
        return response;
    }

    private static void Select(Expedition e, uint diff)
    {
        e.Set(G, 8, diff);
        e.Set(G, 1, (diff << 16) | Math.Max(diff, e.Get(G, 1) & 65535));
    }

    internal override async Task<JsonNode> Run(Expedition e, string api, JsonObject p, JsonNode? raw)
    {
        if (api == "DefendLogic_CheckOpenAct") return OpenPeriod(e, p);
        var act = Season(e);
        if (act == null) return Bad();
        var id = act.U("ID");
        // A delayed action from the former DLC must not start a battle or
        // collect a reward after the player has selected another DLC. An already
        // running battle can still deliver its own authenticated save/settlement.
        if (api is not ("DefendLogic_SaveFightData" or "DefendLogic_LevelSettlement") &&
            e.Get(15, 1) is > 0 and var owner && act.U("DlcId") != owner) return Bad();
        // The two legacy messages omitted nID. After a period switch that would
        // let an old BP button or difficulty response affect a different act.
        if (api is "DefendLogic_SelectDiff" or "DefendLogic_GetLevelAward")
        {
            if (p.ContainsKey("nID") ? p.U("nID") != id :
                e.Player.Data.StrAttrs.Any(a => a.Gid == OfflineState.ServerGroup && a.Sid == HistorySlot))
                return Bad();
        }
        e.Index();
        if (api == "DefendLogic_GetLevelAward")
        {
            var requested = p["tbIdList"].Numbers().ToHashSet();
            List<uint[]> awards = [];
            Dictionary<uint, uint> flags = [];
            foreach (var tier in Tiers(id))
            {
                var i = tier.U("Index");
                var sid = 20 + i / 30;
                var bit = 1u << (int)(i % 30);
                if (!requested.Contains(i) || tier.U("NeedExp") > e.Get(G, 5) || (e.Get(G, sid) & bit) != 0) continue;
                if (tier["AwardList"].Numbers() is not { Length: >= 4 } row || row[0] == 0) continue;
                awards.Add(row);
                flags[sid] = flags.GetValueOrDefault(sid) | bit;
            }
            return await Payout(e, awards, flags, "tbAwardList");
        }
        var diff = p.U(api == "DefendLogic_SelectDiff" ? "nDiffId" : "nDiff");
        var level = Levels(act).FirstOrDefault(x => x.U("Diff") == diff);
        if (level == null || diff is 0 or > 60) return Bad();
        if (api == "DefendLogic_SelectDiff")
        {
            if (e.Get(G, 8) != diff)
            {
                if (Pending(e)) return Bad();
                var prior = Find(Dir + "difficult", diff, "DifficultID").U("UnlockCondition");
                if (act["LevelId"] is JsonArray && prior > 0 && e.Get(G, 40 + prior) == 0) return Bad();
            }
            Select(e, diff);
            return new JsonObject();
        }
        if (p.U("nID") != id || e.Get(G, 8) != diff) return Bad();
        var lid = level.U("LevelId");
        if (api == "DefendLogic_GetReward")
        {
            List<uint[]> awards = [];
            Dictionary<uint, uint> flags = [];
            var all = p["bAll"].Yes();
            uint idx = 0;
            foreach (var target in level["Target"].Numbers().Take(60))
            {
                idx++;
                if (!all && (idx != p.U("nIdx") || target != p.U("nTargetId"))) continue;
                var row = Find(Dir + "level_target", target, "Id");
                var sid = 3 + (idx - 1) / 30;
                var bit = 1u << (int)((idx - 1) % 30 + 1);
                if (row == null || row.U("Type") != 1 || e.Get(G, 2) < row.U("Param") ||
                    (e.Get(G, sid) & bit) != 0 || row["Award"].Items() is not { Length: > 0 } items) continue;
                awards.AddRange(items);
                flags[sid] = flags.GetValueOrDefault(sid) | bit;
            }
            var result = await Payout(e, awards, flags, "tbReward");
            result["bGetAll"] = all;
            return result;
        }
        if (api == "DefendLogic_EnterLevel")
        {
            if (p.U("nTeamID") == 0) return Bad();
            var active = OfflineState.Read<ExploreRun>(e.Player, Slot);
            var resume = Checkpoint(e);
            if (active.Seed > 0)
            {
                if (active.Chapter != id || active.Level != lid || active.Team != p.U("nTeamID")) return Bad();
                // A retried initial entry shares one round. Resuming a saved wave
                // starts a new session so a delayed old checkpoint cannot overwrite it.
                if (!resume) return new JsonObject { ["nSeed"] = active.Seed };
            }
            if (!resume) e.Add(G, 11, 1);
            return e.Begin(Slot, new ExploreRun { Level = lid, Chapter = id, Team = p.U("nTeamID") });
        }
        if (e.Match(Slot, lid, p.U("nSeed"))?.Chapter != id) return Bad();
        if (api == "DefendLogic_SaveFightData")
        {
            if (p["tbData"] is not JsonObject fight || fight.U("Wave") == 0 ||
                fight.U("Wave") < e.Str(G, 1).U("Wave")) return Bad();
            e.Str(G, 1, fight);
            return new JsonObject();
        }
        OfflineState.Clear(e.Player, Slot);
        var score = p.U("nScore");
        var wave = p.U("nWave");
        e.Max(G, 2, wave);
        OfflineSeasonProgress.RecordDefendWave(e.Player, e.Sync, id, wave);
        e.Add(G, 5, score);
        e.Max(G, 7, score);
        foreach (var tier in Tiers(id))
            if (tier.U("NeedExp") <= e.Get(G, 5)) e.Max(G, 6, tier.U("Index"));
        if (p["bSuccess"].Yes())
        {
            e.Add(G, 40 + diff, 1);
            e.Add(G, 140 + diff, 1);
            e.Pass(lid);
        }
        // DefendLogic.IsInFight treats even an empty JSON object as a resumable checkpoint.
        e.Player.SetStrAttr(G, 1, "");
        e.Sync.CustomStr[e.Player.ToShiftedAttrKey(G, 1)] = "";
        return new JsonObject { ["nScore"] = score, ["nWave"] = wave };
    }
}
