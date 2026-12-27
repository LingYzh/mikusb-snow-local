using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Festival;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using static MikuSB.GameServer.Game.Festival.FestivalData;
using System.Numerics;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.DreamCard;

[CallGSApi("DreamCard_LevelFail", Settlement = true)]
[CallGSApi("DreamCard_LevelOut")]
[CallGSApi("DreamCard_EndlessLevelSettlement")]
[CallGSApi("DreamCard_CleanData")]
[CallGSApi("DreamCard_UpdateData3")]
[CallGSApi("DreamCard_UnlockTalent")]
[CallGSApi("DreamCard_ResetTalent")]
[CallGSApi("DreamCard_QuickGetReward")]
[CallGSApi("DreamCard_QuickGetScoreReward")]
[CallGSApi("DreamCard_QuickGetStarReward")]
internal sealed class DreamCardActions : FestivalAction
{
    internal const uint Slot = 300;
    private const uint ArchiveReceipt = 325;
    private sealed class ArchivedResult { public JsonObject? Result { get; set; } }
    private const string Root = "dlc/DreamCard/";
    private static readonly Dictionary<(uint Id, uint Type, uint Diff), JsonObject> Levels =
        Rows(Root + "levellist").Select(r => (r.U("LevelListID"), 1u, r.U("HardStage"), r))
        .Concat(Rows(Root + "challenge").Select(r => (r.U("ChallengeId"), 2u, r.U("HardStage"), r)))
        .Concat(Rows(Root + "endless").Select(r => (r.U("EndlessID"), 3u, 1u, r)))
        .ToDictionary(x => (x.Item1, x.Item2, x.Item3), x => x.r);
    private static readonly HashSet<uint> Missions = Rows(Root + "activity").SelectMany(r => r["MissionID"].Ids()).ToHashSet();
    internal static JsonObject? Level(uint id, uint type, uint diff) => Levels.GetValueOrDefault((id, type, diff));
    internal static bool Unlocked(FestivalPlayer p, JsonObject? req)
    {
        var id = ScriptRequest.UInt(req?["nID"]);
        var type = ScriptRequest.UInt(req?["nType"]);
        var diff = type == 3 ? 1u : ScriptRequest.UInt(req?["nDiff"]);
        var cfg = Level(id, type, diff);
        if (cfg == null || !DreamCardPeriods.Matches(p, type, id)) return false;
        if (type == 1)
        {
            var parents = cfg["Condition"].Ids();
            return parents.Length == 0 || parents.Any(previous => p.Get(152, previous * 10 + 1) != 0);
        }
        return TotalStars(p.Values(152)) >= cfg.U("Condition");
    }

    private static int TotalStars(Dictionary<uint, uint> levels) =>
        Levels.Keys.Where(k => k.Type == 1).Sum(k =>
            BitOperations.PopCount((levels.GetValueOrDefault(k.Id * 10 + 3) >> (int)(3 * (k.Diff - 1))) & 7));

    internal static void ClearReceipt(FestivalPlayer p) => OfflineState.Clear(p.Player, ArchiveReceipt);

    internal static bool ValidArchive(JsonObject data) =>
        Level(data.U("LevelId"), 3, 1) != null && data["nScore"] is JsonValue score &&
        score.TryGetValue<uint>(out var value) && value <= int.MaxValue;

    internal override async Task<JsonNode> Apply(FestivalPlayer p, string api, JsonObject req, JsonArray? list)
    {
        switch (api)
        {
            case "DreamCard_LevelFail": return Finish(p, req, false);
            case "DreamCard_LevelOut":
                var run = p.Run(Slot, req.U("nID"), req.U("nSeed"));
                if (run == null || run.Result != null || run.Mode != req.U("nType") ||
                    req.ContainsKey("nDiff") && run.Difficulty != req.U("nDiff")) return Error();
                OfflineState.Clear(p.Player, Slot);
                return new JsonObject();
            case "DreamCard_EndlessLevelSettlement":
                return Finish(p, req, false, fromSave: true);
            case "DreamCard_CleanData":
                if (!DreamCardPeriods.CanWrite(p, req)) return Error();
                Clean(p);
                ClearReceipt(p);
                if (OfflineState.Read<FestivalRun>(p.Player, Slot)?.Mode == 3) OfflineState.Clear(p.Player, Slot);
                return new JsonObject();
            case "DreamCard_UpdateData3": return Merge(p, list);
            case "DreamCard_UnlockTalent":
            case "DreamCard_ResetTalent": return Talent(p, req, api == "DreamCard_UnlockTalent");
            default: return await Claim(p, req, api);
        }
    }

    internal static JsonObject Finish(FestivalPlayer p, JsonObject req, bool success, bool fromSave = false)
    {
        var id = req.U("nID");
        var type = req.U("nType");
        var diff = type == 3 ? 1u : req.U("nDiff");
        var cfg = Level(id, type, diff);
        if (cfg == null || fromSave && type != 3 || !DreamCardPeriods.Matches(p, type, id) &&
            !(fromSave && DreamCardPeriods.LegacyBoard(p, id))) return Error();
        if (success && type == 1 && (req["nStarValue"] is not JsonValue mask ||
            !mask.TryGetValue<uint>(out var stars) || stars > 7)) return Error();

        var run = p.Run(Slot, id, req.U("nSeed"), !fromSave || req.ContainsKey("nSeed"));
        var data = req;
        var savedExit = type == 3 && fromSave;
        if (savedExit)
        {
            // The direct Lua request has no seed or score. Use only this player's slot 601.
            // Replaying the response must not consume a new save or replace another mode's run.
            if (req.ContainsKey("nSeed") && run == null) return Error();
            var archive = p.Str(62, 601);
            if (archive == "null" && fromSave)
            {
                var receipt = OfflineState.Read<ArchivedResult>(p.Player, ArchiveReceipt).Result;
                return receipt != null && receipt.U("nID") == id ? Replay(p, receipt) : Error();
            }
            var saved = ScriptRequest.Parse(archive ?? "");
            if (saved == null || !ValidArchive(saved) || saved.U("LevelId") != id) return Error();
            data = saved;
        }
        if (!savedExit && (run == null || run.Mode != type || run.Difficulty != diff)) return Error();
        if (run?.Result != null && !savedExit) return run.Won.HasValue && run.Won != success ? Error() : Replay(p, run.Result);
        if (type is 2 or 3 && (data["nScore"] is not JsonValue points || !points.TryGetValue<uint>(out _))) return Error();
        var result = new JsonObject { ["nID"] = id, ["nType"] = type, ["nDiff"] = diff };
        var sid = id * 10;
        if (type == 1 && success)
        {
            var flag = 1u << (int)diff;
            var paid = p.Get(152, sid + 4);
            var previous = p.Get(152, sid + 2);
            p.Inc(152, sid + 1);
            p.Set(152, sid + 2, Math.Max(previous, diff));
            p.Set(152, sid + 3, p.Get(152, sid + 3) | ((req.U("nStarValue") & 7) << (int)(3 * (diff - 1))));
            if ((paid & flag) == 0 && Row(Root + "level_reward", cfg.U("RewardID"), "RewardID") is { } award)
            {
                foreach (var card in award["CardUnlock"].Ids()) p.Set(154, card, 1);
                if (award["MoonNum"].Ids() is [52, > 0 and var moons])
                    RewardGrant.GrantCash(p.Player, p.Sync, 52, moons);
                p.Set(152, sid + 4, paid | flag);
                result["nRewardID"] = cfg.U("RewardID");
            }
        }
        if (type is 2 or 3)
        {
            var score = Math.Min(int.MaxValue, data.U("nScore"));
            var current = p.Get(152, sid + 4 + diff);
            if (score > current)
            {
                result["NewRecord"] = score;
                p.Set(152, sid + 4 + diff, score);
            }
            if (type == 2 && Rows(Root + "chall_time").FirstOrDefault(c => c["ChallengeID"].Ids().Contains(id)) is { } period)
                p.Set(152, 0, period.U("ChallTimeID"));
            if (type == 3) Clean(p);
        }
        RecordTasks(p, data, type, success);
        if (savedExit) OfflineState.Write(p.Player, ArchiveReceipt, new ArchivedResult { Result = result });
        if (run != null)
        {
            run.Won = success;
            run.Result = result;
            OfflineState.Write(p.Player, Slot, run);
        }
        return result;
    }

    private static void RecordTasks(FestivalPlayer p, JsonObject data, uint type, bool success)
    {
        static uint Sum(JsonNode? counts) => (uint)Math.Min(int.MaxValue, counts switch
        {
            JsonArray a => a.Sum(n => (long)n.Num()),
            JsonObject o => o.Sum(pair => (long)pair.Value.Num()),
            _ => 0L
        });
        var cards = Sum(data["CardStarCount"] ?? data["CSC"]);
        var gifts = Sum(data["TreStarCount"] ?? data["TSC"]);
        var energy = data["BuildEnergy"] ?? data["tbBE"];
        var stage = Math.Max(1, (data["nStage"] ?? data["Stage"]).Num());
        var level = Math.Max(1, (data["nLevel"] ?? data["Level"]).Num());
        foreach (var id in Missions)
        {
            var key = OfflineActivityQuests.Parameters(id).FirstOrDefault();
            var kind = OfflineActivityQuests.QuestType(id);
            var value = kind switch
            {
                278 or 280 => cards,
                279 => (data["DestroyCount"] ?? data["DC"]).Num(),
                281 => gifts,
                // The victory request already sends Stage + 1. A loss or archive uses Stage.
                282 => stage - 1,
                283 => level - 1,
                284 => energy is JsonArray ? energy.At((int)key - 1) : energy.U(key.ToString()),
                285 when (key == 0 || key == type) && (success || type == 3) => 1u,
                286 when type == key => data.U("nScore"),
                292 when level >= key => 1u,
                _ => 0u
            };
            if (value > 0) OfflineActivityQuests.RecordGameResult(p.Player, p.Sync, id, value, kind is not (278 or 279 or 286));
        }
    }

    private static JsonObject Replay(FestivalPlayer p, JsonObject result)
    {
        var level = result.U("nID");
        var mode = result.U("nType");
        var unlocks = (Row(Root + "level_reward", result.U("nRewardID"), "RewardID")?["CardUnlock"]).Ids();
        p.Resend((group, sid) => group switch
        {
            1 => sid == 105 && result.ContainsKey("nRewardID"), // moon currency 52
            7 => Missions.Contains(sid),
            152 => sid / 10 == level || mode == 2 && sid == 0,
            154 => unlocks.Contains(sid),
            _ => false
        });
        if (mode == 3)
            foreach (var attr in p.Player.Data.StrAttrs)
                if (attr.Gid == 62 && attr.Sid is >= 1 and <= 604 && attr.Val == "null")
                    p.Sync.CustomStr[p.Player.ToShiftedAttrKey(62, attr.Sid)] = attr.Val;
        return result;
    }

    private static void Clean(FestivalPlayer p)
    {
        foreach (var attr in p.Player.Data.StrAttrs.Where(a => a.Gid == 62 && a.Sid is >= 1 and <= 604 && a.Val != "null"))
        {
            attr.Val = "null";
            p.Sync.CustomStr[p.Player.ToShiftedAttrKey(62, attr.Sid)] = "null";
        }
    }

    private static JsonObject Merge(FestivalPlayer p, JsonArray? list)
    {
        if (list == null || list.Count is < 1 or > 20) return Error();
        var changes = new Dictionary<uint, JsonObject>();
        foreach (var entry in list)
        {
            var id = entry.U("id");
            // SaveData2 sends deltas for the game summary in slot 601 as well as card deltas.
            if (id is < 1 or > 601 || entry is not JsonObject row || !DreamCardPeriods.CanWrite(p, row) ||
                entry["data"] is not JsonObject patch ||
                (changes.GetValueOrDefault(id) ?? ScriptRequest.Parse(p.Str(62, id) ?? "")) is not { } card) return Error();
            var level = card.U("LevelId");
            foreach (var (key, value) in patch)
                if (ScriptRequest.Text(value) == "nil") card.Remove(key);
                else card[key] = value?.DeepClone();
            if (id == 601 && (!ValidArchive(card) || card.U("LevelId") != level)) return Error();
            changes[id] = card;
        }
        foreach (var (id, card) in changes) p.Text(62, id, card.ToJsonString());
        return new JsonObject();
    }

    private static JsonObject Talent(FestivalPlayer p, JsonObject req, bool unlock)
    {
        var id = req.U("nID");
        var row = Row(Root + "talent", id, "TalentID");
        if (unlock)
        {
            if (row == null || p.Get(154, id) != 0 || row.U("Condition") is > 0 and var parent && p.Get(154, parent) == 0 ||
                !RewardGrant.TryConsumeCash(p.Player, p.Sync, 52, row.U("MoonNum"))) return Error();
            p.Set(154, id, 1);
        }
        else
        {
            if (row == null && (req["nID"] != null || req["nTab"] is not JsonValue tab ||
                !tab.TryGetValue<uint>(out _))) return Error();
            var clear = new HashSet<uint>();
            var talents = Rows(Root + "talent");
            if (row != null) clear.Add(id);
            else foreach (var t in talents.Where(t => t.U("Tab") == req.U("nTab"))) clear.Add(t.U("TalentID"));
            // Removing a prerequisite also removes its dependants and refunds only owned ranks.
            while (talents.Where(t => clear.Contains(t.U("Condition"))).Any(t => clear.Add(t.U("TalentID")))) { }
            uint refund = 0;
            foreach (var key in clear.Where(key => p.Get(154, key) != 0))
            {
                refund += Row(Root + "talent", key, "TalentID").U("MoonNum");
                p.Set(154, key, 0);
            }
            RewardGrant.GrantCash(p.Player, p.Sync, 52, refund);
        }
        return new JsonObject();
    }

    private static async Task<JsonObject> Claim(FestivalPlayer p, JsonObject req, string api)
    {
        var ids = req["tbIdList"].Ids().Distinct().ToArray();
        if (ids.Length is 0 or > 64) return Error();
        var awards = new List<uint[]>();
        if (api == "DreamCard_QuickGetReward")
        {
            foreach (var id in ids.Where(Missions.Contains))
                if (await OfflineActivityQuests.ClaimQuest(p.Player, p.Sync, id) is { } rows) awards.AddRange(rows);
            return new JsonObject { ["tbAwards"] = RewardGrant.ToAwardArray(awards) };
        }

        var levels = p.Values(152);
        var star = api == "DreamCard_QuickGetStarReward";
        var period = req.U("nId");
        long total;
        if (star)
            total = TotalStars(levels);
        else
        {
            if (period != p.Get(152, 0) || Row(Root + "chall_time", period, "ChallTimeID") is not { } challenge) return Error();
            total = challenge["ChallengeID"].Ids().Sum(id => Levels.Keys.Where(k => k.Type == 2 && k.Id == id)
                .Select(k => (long)levels.GetValueOrDefault(id * 10 + k.Diff + 4)).DefaultIfEmpty().Max());
        }
        foreach (var id in ids)
        {
            var row = Row(Root + (star ? "star_reward" : "chall_reward"), id, "MessID");
            if (row == null || !star && row.U("ChallTimeID") != period || p.Get(153, id) > 0 ||
                total < row.U("NeedScore") || row["Rewards"].Awards() is not { Length: > 0 } items) continue;
            p.Set(153, id, 1);
            awards.AddRange(items);
        }
        return new JsonObject { ["tbAwards"] = await p.Give(awards) };
    }
}
