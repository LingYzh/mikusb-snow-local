using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.BossPvp;
using MikuSB.GameServer.Game.Festival;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using static MikuSB.GameServer.Game.Festival.FestivalData;
using System.Globalization;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Boss;

[CallGSApi("BossLogic_GetOpenID")]
[CallGSApi("BossLogic_EnterLevel")]
[CallGSApi("BossLogic_LevelFail")]
[CallGSApi("BossLogic_LevelSettlement", Settlement = true)]
[CallGSApi("BossLogic_Record")]
[CallGSApi("BossLogic_Reset")]
[CallGSApi("BossLogic_GetReward")]
[CallGSApi("BossLogic_OneClicReward")]
[CallGSApi("SeasonBoss_CheckOpen")]
[CallGSApi("SeasonBoss_EnterLevel")]
[CallGSApi("SeasonBoss_LevelFail")]
[CallGSApi("SeasonBoss_LevelSettlement", Settlement = true)]
[CallGSApi("SeasonBoss_Record")]
[CallGSApi("SeasonBoss_GetReward")]
internal sealed class BossActions : FestivalAction
{
    private const string Classic = "challenge/boss/";
    private const string Season = "challenge/seasonboss/";
    private sealed class Attempt
    {
        public uint Seed { get; set; }
        public uint Id { get; set; }
        public uint Zone { get; set; }
        public uint Visit { get; set; }
        public uint Difficulty { get; set; }
        public uint Score { get; set; }
        public string[] Team { get; set; } = [];
        public bool? Won { get; set; }
        public bool? Recorded { get; set; }
    }

    private static uint[] Roster(JsonObject period) => Enumerable.Range(1, 10)
        .Select(i => period.U("Boss" + i)).Where(id => id > 0).ToArray();
    private static uint Read(FestivalPlayer p, uint group, uint sid) => uint.TryParse(p.Str(group, sid), out var v) ? v : 0;
    private static void Write(FestivalPlayer p, uint group, uint sid, uint value) =>
        p.Text(group, sid, value.ToString(CultureInfo.InvariantCulture));

    private static void SaveScore(FestivalPlayer p, uint group, uint sid, Attempt run, JsonObject req)
    {
        for (var i = 0; i < run.Team.Length; i++) p.Text(group, sid + 1 + (uint)i, run.Team[i]);
        Write(p, group, sid + 4, run.Score);
        var duration = req["nTime"] is JsonValue time && time.TryGetValue<double>(out var elapsed)
            && double.IsFinite(elapsed) && elapsed >= 0 ? elapsed : 0;
        p.Text(group, sid + 5, duration.ToString(CultureInfo.InvariantCulture));
        run.Recorded = true;
    }

    internal override async Task<JsonNode> Apply(FestivalPlayer p, string api, JsonObject req, JsonArray? list)
    {
        var seasonal = api.StartsWith("SeasonBoss_", StringComparison.Ordinal);
        var slot = seasonal ? 305u : 304u;
        var group = seasonal ? 26u : 50u;
        var period = Latest(seasonal ? Season + "seasonlist" : Classic + "boss_challenge");
        JsonObject Invalid() => Error(seasonal ? "err" : "sErr");
        if (period == null) return Invalid();
        if (api == "BossLogic_GetOpenID")
        {
            var index = period.U("ID");
            Write(p, group, 0, index);
            // Lua indexes the supplied time table by the original numeric period ID.
            var times = new JsonArray();
            foreach (var row in Rows(Classic + "boss_challenge").OrderBy(r => r.U("ID")))
            {
                var time = new JsonObject {
                    ["nID"] = row.U("ID"), ["sName"] = row["Name"]?.DeepClone(), ["sDesc"] = row["Desc"]?.DeepClone(),
                    ["nStartTime"] = Timestamp(row["StartTime"]),
                    ["nEndTime"] = row.U("ID") == index ? int.MaxValue : Timestamp(row["EndTime"]),
                    ["tbBossID"] = new JsonArray(Roster(row).Select(i => (JsonNode?)JsonValue.Create(i)).ToArray()) };
                times.Add(time);
            }
            return new JsonObject { ["nID"] = index, ["tbTimeCfg"] = times };
        }
        if (api == "SeasonBoss_CheckOpen")
        {
            if (SeasonHistory.Tagged(req)) return SeasonHistory.Open(p, req);
            SeasonHistory.UseDefault(p);
            var refresh = p.Get(18, 1) != period.U("ActID") || p.Get(18, 2) != period.U("TermID");
            p.Set(18, 1, period.U("ActID"));
            p.Set(18, 2, period.U("TermID"));
            return new JsonObject { ["bNeedReresh"] = refresh, ["bForceEnter"] = req["ForceEnter"]?.DeepClone() };
        }
        SeasonHistory.Selection? selected = null;
        JsonObject[] zones = [];
        if (seasonal)
        {
            if (!SeasonHistory.Match(p, req, out selected, out zones)) return Invalid();
            if (selected == null)
                zones = Rows(Season + "seasonlist").Where(r =>
                    r.U("ActID") == period.U("ActID") && r.U("TermID") == period.U("TermID")).ToArray();
            else if (api == "SeasonBoss_GetReward" && !SeasonHistory.CanClaim(zones, req)) return Invalid();
        }
        if (api.EndsWith("Reward", StringComparison.Ordinal))
            return await Claim(p, req, period, zones, api);

        var id = req.U("nID");
        var zone = zones.FirstOrDefault(z => z["LevelList"].Ids().Contains(id));
        if (seasonal ? zone == null : !Roster(period).Contains(id)) return Invalid();
        var sid = 100 + id * 10;
        var run = OfflineState.Read<Attempt>(p.Player, slot);
        if (api == "BossLogic_Reset")
        {
            for (uint i = 1; i <= 3; i++) p.Text(group, sid + i, "null");
            Write(p, group, sid + 4, 0);
            Write(p, group, sid + 5, 0);
            if (run.Id == id) OfflineState.Clear(p.Player, slot);
            return new JsonObject();
        }
        if (api.EndsWith("_EnterLevel", StringComparison.Ordinal))
        {
            var diff = req.U("nDifficulty");
            var team = req.U("nTeamID");
            uint score = 0;
            if (team is 0 or > int.MaxValue || diff is 0 or > 8) return Invalid();
            if (seasonal)
            {
                if (zone.U("ZoneID") != req.U("nZoneID") || zone!["LevelList"].At((int)diff - 1) != id) return Invalid();
                if (selected != null)
                {
                    if (!SeasonHistory.CanEnter(p, selected, zone, diff, team)) return Invalid();
                    if (run.Visit == selected.Visit && run.Id == id && run.Seed > 0 && run.Won == null)
                        return new JsonObject { ["nSeed"] = run.Seed };
                }
            }
            else if (!TryScore(req, id, diff, out score)) return Invalid();
            run = new Attempt { Id = id, Seed = NewSeed(), Difficulty = diff, Score = score, Zone = zone.U("ZoneID"),
                Visit = selected?.Visit ?? 0,
                Team = p.Player.LineupManager == null ? [] : BossPvpService.CaptureOfflineLineup(p.Player, team) };
            OfflineState.Write(p.Player, slot, run);
            return new JsonObject { ["nSeed"] = run.Seed };
        }

        var failed = api.EndsWith("_LevelFail", StringComparison.Ordinal);
        if (run.Visit != (selected?.Visit ?? 0) || run.Id != id || run.Seed == 0 ||
            (!failed || seasonal || req.ContainsKey("nSeed")) && req.U("nSeed") != run.Seed ||
            seasonal && (req.U("nZoneID") != run.Zone || req.U("nDiff") != run.Difficulty)) return Invalid();
        if (api.EndsWith("_Record", StringComparison.Ordinal))
        {
            if (run.Won == null || req["bRecord"] is not JsonValue flag || !flag.TryGetValue<bool>(out var save)) return Invalid();
            if (run.Recorded == null)
            {
                if (save && run.Score > 0 && (run.Won == true || seasonal))
                    SaveScore(p, group, sid, run, req);
                else run.Recorded = false;
                OfflineState.Write(p.Player, slot, run);
            }
            return new JsonObject { ["bRecord"] = run.Recorded == true };
        }
        if (!failed && req.U("nDiff") != run.Difficulty) return Invalid();
        if (run.Won != null) return run.Won == !failed ? new JsonObject() : Invalid();
        if (seasonal)
        {
            if (req["nDamage"] is not JsonValue damage || !damage.TryGetValue<uint>(out var amount)) return Invalid();
            var innerId = Row(Season + "seasonleveldes", id).U("LevelID");
            var hp = Row(Season + "seasonlevel", innerId, "LevelID").U("BossMaxHp");
            run.Score = Math.Min(hp == 0 ? uint.MaxValue : hp, amount);
        }
        run.Won = !failed;
        Write(p, group, sid + 7, Math.Min(uint.MaxValue - 1, Read(p, group, sid + 7)) + 1);
        if (!failed)
        {
            Write(p, group, sid + 6, Math.Min(uint.MaxValue - 1, Read(p, group, sid + 6)) + 1);
            if (seasonal)
            {
                // ShowPanelSeasonBoss asks about replacing a lower result only
                // after a lineup change. A first win or improvement has no Record RPC.
                if (selected != null && run.Score > Read(p, group, sid + 4))
                    SaveScore(p, group, sid, run, req);
                if (selected == null || selected.Current)
                {
                    var packed = p.Get(18, 3);
                    var next = run.Zone == 1 ? Math.Max(packed / 100, run.Difficulty) * 100 + packed % 100
                        : packed / 100 * 100 + Math.Max(packed % 100, run.Difficulty);
                    p.Set(18, 3, next);
                    var history = p.Get(18, 5 + run.Zone);
                    var shift = period.U("TermID") == 1 ? 0 : 16;
                    if (((history >> shift) & 65535) < run.Difficulty)
                        p.Set(18, 5 + run.Zone, (history & ~(65535u << shift)) | (run.Difficulty << shift));
                }
                var task = selected == null ? Row(Season + "seasonleveldes", id).U("ReferAward")
                    : SeasonHistory.Task(zone!,run.Difficulty);
                if (task != 0 && zone!["TaskID"].Ids().Contains(task) && OfflineActivityQuests.Parameters(task).Contains(id))
                    OfflineActivityQuests.RecordGameResult(p.Player, p.Sync, task, 1);
            }
            else Write(p, group, 101, Math.Max(Read(p, group, 101), run.Difficulty));
        }
        OfflineState.Write(p.Player, slot, run);
        return new JsonObject();
    }

    private static bool TryScore(JsonObject req, uint id, uint diff, out uint score)
    {
        score = 0;
        if (Row(Classic + "boss", id) is not { } cfg ||
            cfg["BossLevel"].Arrays().FirstOrDefault(r => r.At(0) == diff) is not { Count: >= 4 } difficulty) return false;
        var valid = cfg["BossEntries"].Ids().SelectMany(pool =>
            Row(Classic + "entries_pool", pool)?["tbEntries"].Ids() ?? []).ToHashSet();
        if (req["tbEntrie"] is not (null or JsonArray or JsonObject { Count: 0 })) return false;
        var entries = req["tbEntrie"].Ids();
        if (entries.Length > valid.Count || entries.Distinct().Count() != entries.Length) return false;
        uint points = difficulty.At(3);
        foreach (var entry in entries)
        {
            var entryCfg = Row(Classic + "entries", entry);
            if (entryCfg == null || !valid.Contains(entry) || entryCfg.U("DiffLimit") > diff ||
                entryCfg["tbMutex"].Ids().Intersect(entries).Any()) return false;
            points += entryCfg.U("Score");
        }
        score = (uint)Math.Floor(points * difficulty[2]!.GetValue<double>() + 0.5);
        return true;
    }

    private static async Task<JsonObject> Claim(FestivalPlayer p, JsonObject req, JsonObject period, JsonObject[] zones, string api)
    {
        var awards = new List<uint[]>();
        if (api == "SeasonBoss_GetReward")
        {
            var eligible = zones.SelectMany(z => z["TaskID"].Ids()).ToHashSet();
            foreach (var id in req["tbTaskID"].Ids().Distinct().Where(eligible.Contains))
                if (await OfflineActivityQuests.ClaimQuest(p.Player, p.Sync, id) is { } items) awards.AddRange(items);
            return new JsonObject { ["tbAward"] = RewardGrant.ToAwardArray(awards) };
        }
        var total = Roster(period).Sum(id => (long)Read(p, 50, 104 + 10 * id));
        foreach (var row in Rows(Classic + "boss_award"))
        {
            var key = row.U("ID");
            if (api == "BossLogic_GetReward" && req.U("Mileage") != key || total < row.U("ScoreCount") ||
                Read(p, 50, key) != 0 || row["ScoreAward"].Awards() is not { Length: > 0 } items) continue;
            awards.AddRange(items);
            Write(p, 50, key, 1);
        }
        return new JsonObject { ["tbAward"] = await p.Give(awards) };
    }
}
