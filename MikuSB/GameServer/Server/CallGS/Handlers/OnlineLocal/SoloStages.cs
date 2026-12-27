using MikuSB.Data;
using MikuSB.Database;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Festival;
using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using System.Text.Json.Nodes;
using static MikuSB.GameServer.Game.Activity.LocalTables;
using static MikuSB.GameServer.Game.OnlineLocal.OnlineTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.OnlineLocal;

[CallGSApi("OnlineBoss_CheckOpenAct")]
[CallGSApi("OnlineBoss_DamageAward")]
[CallGSApi("OnlineBoss_EnterLevel")]
[CallGSApi("OnlineBoss_LevelSettlement", Settlement = true)]
[CallGSApi("OnlineBoss_LevelFail")]
[CallGSApi("OnlineTraining_EnterLevel")]
[CallGSApi("OnlineTraining_LevelSettlement", Settlement = true)]
[CallGSApi("OnlineTraining_LevelFail")]
internal sealed class SoloStages : OnlineAction
{
    private const uint RunSlot = 602;

    private sealed class Attempt
    {
        public uint Level { get; set; }
        public uint Seed { get; set; }
        public uint Activity { get; set; }
        public bool Training { get; set; }
        public uint Team { get; set; }
        public JsonObject? Report { get; set; }
        public JsonNode? Receipt { get; set; }
    }

    // Reconnect.lua resends the same settlement until its callback arrives. Keep a
    // single receipt in the attempt slot. A new entry replaces it, including on retry.
    private static JsonObject Report(JsonObject request) => new(request
        .Where(field => field.Key is not ("tbLog" or "tbMonster"))
        .Select(field => KeyValuePair.Create(field.Key, field.Value?.DeepClone())));

    private static JsonNode Finish(OnlineState p, Attempt run, JsonObject request, JsonNode response)
    {
        if (request.ContainsKey("nDestructibleNum") && (run.Training || request.Flag("bSuccess") == true))
            OfflineAchievements.RecordDestructibles(p.Player, p.Sync, request);
        run.Report = Report(request);
        run.Receipt = response;
        OfflineState.Write(p.Player, RunSlot, run);
        return response;
    }

    private static JsonObject TrainingError(string reason = "ui.TxtNotOpen")
    {
        var error = Error(reason);
        error["bLocalTrainingError"] = true;
        return error;
    }

    private static JsonNode SettleTraining(OnlineState target, Attempt run, JsonObject req, uint[][] rewards)
    {
        var player = target.Player;
        var id = run.Level;
        var clears = target.Get(24, id);
        var training = OfflineTrainingQuests.Read(player);
        if (training == null || clears >= uint.MaxValue - 1 ||
            training.Week > (OfflineActivityState.SignDayNow() + 3) / 7 ||
            (id == 9502 ? training.TowerClears : training.AssaultClears) > clears) return Error();

        // Both maps pay only gold and silver. Their balances, counters and private
        // receipts all live in one Player row. Never publish a partial settlement.
        foreach (var item in rewards)
            if (item is not [4, 3, 1 or 2, 1, > 0] ||
                RewardGrant.CashId(GameResourceTemplateId.FromGdpl(item)) != (item[2] == 1 ? 3u : 2u))
                return Error("tip.congif_err");
        var p = new OnlineState(player, new());
        var attrs = player.Data.Attrs;
        // Daily rollover can touch multiple groups. These writers only change
        // values or append attributes, so a compact value array is sufficient.
        var before = attrs.Select(a => a.Val).ToArray();
        var pending = CommunityStore.GetSlot(player, RunSlot);
        var ledger = CommunityStore.GetSlot(player, OfflineTrainingQuests.Slot);
        var saved = false;
        try
        {
            p.Add(24, id);
            OfflineTrainingQuests.RecordClear(player, p.Sync, run.Activity, id);
            LocalEventRewards.RecordTraining(player, p.Sync);
            foreach (var item in rewards)
                RewardGrant.GrantCash(player, p.Sync, item[2] == 1 ? 3u : 2u, item[4]);
            var result = Finish(p, run, req, new JsonArray { RewardGrant.ToAwardArray(rewards) });
            saved = DatabaseHelper.TrySaveDatabaseType(player.Data);
            if (!saved) return TrainingError();
            target.Sync.MergeFrom(p.Sync);
            return result;
        }
        finally
        {
            if (!saved)
            {
                attrs.RemoveRange(before.Length, attrs.Count - before.Length);
                for (var i = 0; i < before.Length; i++) attrs[i].Val = before[i];
                CommunityStore.Restore(player, RunSlot, pending);
                CommunityStore.Restore(player, OfflineTrainingQuests.Slot, ledger);
            }
        }
    }

    internal static long TotalDamage(OnlineState p, JsonObject period)
    {
        p.Index(119);
        var total = Numbers(period["LevelList"]).Sum(level => (long)p.Get(119, level));
        var coop = period.Number("OnlineLevel");
        return total + (coop != 0 && Mode(coop).Number("Type") == 4 ? p.Get(23, Sid(coop, 2)) : 0);
    }

    private static JsonObject Open(OnlineState p, JsonObject? period)
    {
        if (period == null) return new JsonObject { ["bOpen"] = false };
        var levels = new JsonArray();
        foreach (var id in Numbers(period["LevelList"]))
            if (Row("dlc/onlineboss/level", id, "ID") is { } level)
                levels.Add(new JsonArray(id, Start(level), LocalEnd));
        p.Resend(120);
        p.Resend(119);
        return new JsonObject
        {
            ["bOpen"] = levels.Count > 0, ["nId"] = period.Number("Id"),
            ["nStartTime"] = Start(period), ["nEndTime"] = LocalEnd, ["nAwardTime"] = LocalEnd,
            ["tbLevel"] = levels
        };
    }

    internal override async Task<JsonNode> Apply(OnlineState p, string api, JsonObject req, JsonArray? list)
    {
        var activity = p.Get(120, 1);
        var period = Row("dlc/onlineboss/timelist", activity);
        if (api == "OnlineBoss_CheckOpenAct") return Open(p, period);
        if (api == "OnlineBoss_DamageAward")
        {
            if (period == null) return Error("ui.TxtNotOpen");
            var tiers = Rows("dlc/onlineboss/reward").Where(r => r.Number("ActId") == activity).ToArray();
            return new JsonObject { ["tbAwardList"] = await OnlineRewards.ClaimTiers(p, tiers,
                Requested(req["tbIdList"]), 120, 2, TotalDamage(p, period), "Damage") };
        }

        var training = api.StartsWith("OnlineTraining_", StringComparison.Ordinal);
        var id = req.Number("nID");
        var level = Row(training ? "online/chapter_level" : "dlc/onlineboss/level", id, "ID");
        if (level == null) return Error();
        if (api is "OnlineBoss_EnterLevel" or "OnlineTraining_EnterLevel")
        {
            if (training)
            {
                activity = req.Number("nOnlineId");
                if (id is not (9502 or LocalPractice.Chapter) || !LocalPractice.Linked(activity, id) || activity == LocalPractice.ModeId &&
                    (!LocalPractice.Supports(p.Player) || p.Get(23, 3) != 0))
                    return Error();
            }
            else if (period == null || !Numbers(period["LevelList"]).Contains(id)) return Error();

            var prerequisite = level["Condition"].Number(training ? "18" : "2");
            if (prerequisite != 0 && p.Get(training ? 24u : 22u, prerequisite) == 0)
                return Error("error.condition_limit");
            var team = req.Number("nTeamID");
            var preset = training && team == 9 && LocalPractice.HasPreset(level);
            if (!preset && (training && activity == LocalPractice.ModeId || p.Team(team).Length == 0)) return Error();
            var seed = (uint)Random.Shared.Next(1, int.MaxValue);
            if (seed == OfflineState.Read<Attempt>(p.Player, RunSlot).Seed)
                seed = seed == int.MaxValue - 1 ? 1 : seed + 1;
            var attempt = new Attempt
            {
                Seed = seed, Activity = activity, Level = id, Training = training, Team = team
            };
            if (!training) OfflineState.Write(p.Player, RunSlot, attempt);
            else if (!CommunityStore.Write(p.Player, RunSlot, attempt)) return TrainingError();
            return new JsonObject { ["nSeed"] = seed };
        }

        var run = OfflineState.Read<Attempt>(p.Player, RunSlot);
        if (run.Seed == 0 || run.Training != training || id != run.Level) return Error();
        if (req.ContainsKey("nTeamID") && run.Team != 0 && req.Number("nTeamID") != run.Team) return Error();
        if (training)
        {
            if (id is not (9502 or LocalPractice.Chapter) || !LocalPractice.Linked(run.Activity, id) ||
                req.ContainsKey("nOnlineId") && req.Number("nOnlineId") != run.Activity) return Error();
        }
        else if (run.Activity != activity) return Error();
        if (api is "OnlineBoss_LevelFail" or "OnlineTraining_LevelFail")
        {
            // Manual exit carries only the level ID in the client protocol.
            if (run.Receipt != null || req.ContainsKey("nSeed") && req.Number("nSeed") != run.Seed) return Error();
            var pending = training ? CommunityStore.GetSlot(p.Player, RunSlot) : null;
            OfflineState.Clear(p.Player, RunSlot);
            if (training && !DatabaseHelper.TrySaveDatabaseType(p.Player.Data))
            {
                CommunityStore.Restore(p.Player, RunSlot, pending);
                return Error("ui.TxtNotOpen");
            }
            return new JsonObject { ["nID"] = id };
        }
        if (req.Number("nSeed") != run.Seed) return Error();
        if (run.Receipt != null)
            return JsonNode.DeepEquals(run.Report, Report(req)) ? run.Receipt : Error();

        if (training)
        {
            // The original training script uses LevelSettlement only for success.
            if (req.ContainsKey("bSuccess") && req.Flag("bSuccess") != true ||
                req.ContainsKey("bWin") && req.Flag("bWin") != true ||
                req.ContainsKey("bFail") && req.Flag("bFail") != false ||
                req.ContainsKey("nManualExit") && (!req.TryUInt("nManualExit", out var exit) || exit != 0))
                return Error();
            var drops = Numbers(level["BaseDropID"]).AsEnumerable();
            if (p.Get(24, id) == 0) drops = drops.Concat(Numbers(level["FirstDropID"]));
            var groups = drops.Select(drop => FestivalDrops.Items(drop).ToArray()).ToArray();
            var rewards = groups.SelectMany(g => g).ToArray();
            if (groups.Any(g => g.Length == 0)) return Error("tip.congif_err");
            if (!new OnlineRewards.ClaimSpace(p).TryReserve(rewards)) return TrainingError("tip.congif_err");
            return SettleTraining(p, run, req, rewards);
        }
        if (!req.TryUInt("nAllDamage", out var damage) || req.Flag("bSuccess") is not { } won)
            return Error();
        // An unlimited stage reports timeout as bSuccess=false. It still has a valid score.
        if (level.Number("MaxDamage") is > 0 and var cap) damage = Math.Min(damage, cap);
        if (won) p.Add(22, id);
        if (damage > p.Get(119, id)) p.Set(119, id, damage);
        return Finish(p, run, req, new JsonObject { ["nID"] = id, ["nAllDamage"] = damage, ["bSuccess"] = won });
    }
}
