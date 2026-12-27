using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using System.Text.Json.Nodes;
using static MikuSB.GameServer.Game.Activity.LocalTables;
using static MikuSB.GameServer.Game.OnlineLocal.OnlineLogin;
using static MikuSB.GameServer.Game.OnlineLocal.OnlineTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.OnlineLocal;

[CallGSApi("WorldBossLogic_CheckOpen")]
[CallGSApi("WorldBossLogic_EnterLevel")]
[CallGSApi("WorldBossLogic_LevelFail", Settlement = true)]
[CallGSApi("WorldBossLogic_LevelSettlement", Settlement = true)]
[CallGSApi("WorldBossLogic_Record")]
[CallGSApi("WorldBossLogic_UpdateProgressTask")]
[CallGSApi("WorldBossLogic_GetReward")]
[CallGSApi("WorldBossLogic_CheckReward")]
internal sealed class WorldBoss : OnlineAction
{
    private const uint RunSlot = 601;

    private sealed class Attempt
    {
        public uint Seed { get; set; }
        public uint Activity { get; set; }
        public uint Phase { get; set; }
        public uint Level { get; set; }
        public uint TeamId { get; set; }
        public uint[] Members { get; set; } = [];
        public uint? Damage { get; set; }
        public bool Personal { get; set; }
        public bool Timeout { get; set; }
    }

    // The client reserves slots +1..+5 even in legacy records without our period metadata.
    // Keep their space without treating unverifiable rows as reward-bearing results.
    internal static uint Occupied(OnlineState p, uint phase)
    {
        p.Index(179);
        for (uint i = 1; i <= 100; i++)
            if (p.Get(179, (phase - 1) * 1000 + i * 10 + 1) == 0) return i - 1;
        return 100;
    }

    internal override async Task<JsonNode> Apply(OnlineState p, string api, JsonObject req, JsonArray? list)
    {
        var id = p.Get(179, 0);
        var phase = p.Get(179, 1);
        var period = World(id, phase);
        if (api == "WorldBossLogic_CheckOpen")
        {
            // A restored save may have confirmed results but no matching quest sync.
            // Recover the personal milestones independently of the Top-N mail check.
            if (period != null) UpdateProgress(p, id);
            p.Resend(179);
            return new JsonObject { ["nOpen"] = period != null ? 1 : 0 };
        }
        if (period == null) return Error("ui.TxtNotOpen");

        if (api == "WorldBossLogic_CheckReward")
        {
            // Preserve the one-way Top-N contract. Only the local client explicitly
            // asks to refresh the personal board, without mail or group 181 writes.
            if (!LocalPractice.Supports(p.Player, boss: true) || req.Flag("bLocalPersonal") != true ||
                req.Number("nID") != id || req.Number("nActID") != phase ||
                req["tbID"] is not JsonArray { Count: 1 } || req["tbID"].At(0) != period.Number("ReferRank2") ||
                !LocalBossRewards.InWindow(period, DateTimeOffset.UtcNow)) return Error("ui.TxtNotOpen");
            foreach (var (task, amount) in Milestones(p, period))
                if (task.Number("Type") is 381 or 382) OnlineRewards.Progress(p, task, amount);
            return new JsonObject();
        }
        if (api == "WorldBossLogic_UpdateProgressTask")
        {
            if (req.Number("nID") != id) return Error();
            UpdateProgress(p, id);
            return new JsonObject { ["nID"] = id };
        }
        if (api == "WorldBossLogic_GetReward")
        {
            return new JsonObject { ["tbAward"] = await ClaimConfirmed(p, id, Requested(req["tbTaskID"])) };
        }
        var level = req.Number("nLevelID");
        if (req.Number("nID") != id || req.Number("nActID") != phase ||
            !Numbers(period["LevelList"]).Contains(level) || WorldLevel(level) is not { } levelConfig)
            return Error();

        var team = req.Number("nTeamID");
        if (api == "WorldBossLogic_EnterLevel")
        {
            if (req.ContainsKey("bLocalPersonal") && (req.Flag("bLocalPersonal") != true ||
                !LocalPractice.Supports(p.Player, boss: true) ||
                LocalBossRewards.Blocked(p, period, DateTimeOffset.UtcNow) != null)) return Error("ui.TxtNotOpen");
            var members = p.Team(team);
            if (members.Length == 0) return Error();
            if (p.Get(179, 2) == 0 || Occupied(p, phase) >= 100)
                return Error("worldboss.WorldBossaward_tip1");
            var attempt = new Attempt
            {
                Seed = (uint)Random.Shared.Next(1, int.MaxValue), Activity = id, Phase = phase,
                Level = level, TeamId = team, Members = members, Personal = req.Flag("bLocalPersonal") == true
            };
            OfflineState.Write(p.Player, RunSlot, attempt);
            return new JsonObject
            {
                ["nSeed"] = attempt.Seed, ["levelId"] = level,
                ["num"] = WorldDamage(p.Player, $"WorldBoss_Global_{level}") ?? 0
            };
        }
        var run = OfflineState.Read<Attempt>(p.Player, RunSlot);
        if (run.Seed == 0 || run.Seed != req.Number("nSeed") || run.Level != level ||
            run.Activity != id || run.Phase != phase || run.Members is not { Length: >= 1 and <= 3 }) return Error();

        if (api == "WorldBossLogic_Record")
        {
            if (run.Damage is not { } score || req.Flag("bRecord") is not { } keep) return Error();
            if (keep)
            {
                var count = Occupied(p, phase);
                if (p.Get(179, 2) == 0 || count >= 100) return Error("worldboss.WorldBossaward_tip1");
                var sid = 1000 * (phase - 1) + 10 * (count + 1);
                p.Set(179, sid + 1, count + 1);
                p.Set(179, sid + 2, score);
                for (var i = 0; i < 3; i++) p.Set(179, sid + 3 + (uint)i, run.Members.ElementAtOrDefault(i));
                p.Set(179, sid + 6, id);
                p.Set(179, sid + 7, phase);
                p.Set(179, sid + 8, 1);
                p.Set(179, sid + 9, (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                p.Set(179, 2, p.Get(179, 2) - 1);
                UpdateProgress(p, id);
            }
            OfflineState.Clear(p.Player, RunSlot);
            return new JsonObject { ["bRecord"] = keep };
        }

        if (team != run.TeamId) return Error();
        if (run.Damage != null)
        {
            // Reconnect.lua resends the same settlement before the player chooses
            // to keep or discard it. Never replace a pending score on a retry.
            if (!run.Personal || run.Timeout != (api == "WorldBossLogic_LevelFail") ||
                req.ContainsKey("nManualExit") || !req.TryUInt("nDamageNum", out var repeated) ||
                repeated != run.Damage) return Error();
            return new JsonObject { ["nDamageNum"] = repeated };
        }
        if (req.ContainsKey("nManualExit") && (api != "WorldBossLogic_LevelFail" ||
            !req.TryUInt("nManualExit", out var exit) || exit > 1)) return Error();
        if (req.Number("nManualExit") == 1)
        {
            OfflineState.Clear(p.Player, RunSlot);
            return new JsonObject { ["nManualExit"] = 1 };
        }
        if (!req.TryUInt("nDamageNum", out var damage) || damage > levelConfig.Number("BossMaxDamage"))
            return Error();
        // Both a time-out and a win lead to the score confirmation UI. Only Record(true)
        // commits the score. A manual exit, retry or Record(false) consumes nothing.
        run.Damage = damage;
        run.Timeout = api == "WorldBossLogic_LevelFail";
        OfflineState.Write(p.Player, RunSlot, run);
        return new JsonObject { ["nDamageNum"] = damage };
    }

    internal static IEnumerable<(JsonObject Task, uint Amount)> Milestones(OnlineState p, JsonObject period)
    {
        var results = Results(p, period).ToArray();
        var level = WorldLevel(period["LevelList"].At(0));
        var hp = level.Number("BossMaxHp") * 1_000_000L;
        var total = results.Sum(r => (long)r.Score);
        var best = results.Length == 0 ? 0 : results.Max(r => r.Score);
        foreach (var id in Tasks(period, "TaskID", "TaskID2"))
        {
            var task = OnlineRewards.Quest(id);
            if (task == null || task["Param"].At(0) != period.Number("ActID")) continue;
            var amount = task.Number("Type") switch
            {
                380 when hp > 0 => (uint)Math.Min(100, total * 100 / hp),
                381 => best,
                382 => (uint)results.Length,
                _ => 0u
            };
            yield return (task, amount);
        }
    }

    private static IEnumerable<(JsonObject Task, uint Amount)> Verified(OnlineState p, uint activity) =>
        Rows(WorldList).Where(r => r.Number("Id") == activity).SelectMany(row => Milestones(p, row));

    private static void UpdateProgress(OnlineState p, uint activity)
    {
        p.Index(7);
        foreach (var (task, amount) in Verified(p, activity)) OnlineRewards.Progress(p, task, amount);
    }

    internal static async Task<JsonArray> ClaimConfirmed(OnlineState p, uint activity, uint[] requested)
    {
        p.Index(7);
        var eligible = new List<uint>();
        foreach (var (task, amount) in Verified(p, activity))
        {
            OnlineRewards.Progress(p, task, amount);
            if (amount >= task.Number("CheckValue")) eligible.Add(task.Number("ID"));
        }
        return await OnlineRewards.ClaimQuests(p, eligible, requested);
    }
}
