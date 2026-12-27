using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Exploration.ExplorationTables;
using System.Globalization;

namespace MikuSB.GameServer.Server.CallGS.Handlers.DarkZone;

[CallGSApi("DarkZone_CheckOpenAct")]
[CallGSApi("DarkZone_CompleteMission")]
[CallGSApi("DarkZone_EndExplore")]
[CallGSApi("DarkZone_EnterLevel")]
[CallGSApi("DarkZone_EnterMiniLevel")]
[CallGSApi("DarkZone_ExchangeData")]
[CallGSApi("DarkZone_ExchangeKey")]
[CallGSApi("DarkZone_GetGainReward")]
[CallGSApi("DarkZone_GetLevelAward")]
[CallGSApi("DarkZone_GetMissionAward")]
[CallGSApi("DarkZone_LeaveLevel")]
[CallGSApi("DarkZone_RefreshMission")]
[CallGSApi("DarkZone_SaveFightData", Settlement = true)]
[CallGSApi("DarkZone_TrackingMission")]
internal sealed partial class DarkZoneActions : ExplorationAction
{
    private const string Dir = "dlc/darkzone/activity/";
    // DarkZoneData.GetDataOffsetByType adds one to each zero-based offset.
    private const uint Group = 16, TaskGroup = 98, Slot = 210;
    private sealed class History
    {
        public Dictionary<uint, JsonArray> Maps { get; set; } = [];
        public Dictionary<uint, uint> Gains { get; set; } = [];
        public HashSet<ulong> Tasks { get; set; } = [];
        public HashSet<ulong> Points { get; set; } = [];
        public uint Mini { get; set; }
        public uint Day { get; set; }
        public uint RefreshDay { get; set; }
    }

    // The original slot 210 stored bare IDs for map 35. Keep them readable across upgrades.
    private static ulong ClaimKey(uint level, uint id) => level == 35 ? id : ((ulong)level << 32) | id;
    private sealed record MapData(string Region, Dictionary<uint, uint[][]> Points, ILookup<uint, uint> Patrol,
        Dictionary<uint, uint> Destinations);
    private static readonly ExplorationCache<Dictionary<uint, MapData>> Maps = new(() =>
        Rows(Dir + "level_common").ToDictionary(row => row.U("LevelID"), ReadMap));

    private static MapData ReadMap(JsonObject stage)
    {
        var name = stage["LevelName"]?.ToString();
        if (string.IsNullOrEmpty(name) && stage.U("LevelID") == 35) name = "dlc3_openworld";
        var region = $"dlc/darkzone/{name}/";
        Dictionary<uint, uint[][]> index = [];
        Dictionary<uint, uint> destinations = [];
        foreach (var row in Rows(region + "points"))
        {
            // In the extract, rows without the optional Area column shift the remaining columns left.
            // Identify these by both vector fields and the absent numeric Id.
            var shifted = row["Name"] is JsonArray && row["Pos"] is JsonArray && row.U("Id") == 0;
            var id = row.U(shifted ? "Area" : "Id");
            var kind = row.U(shifted ? "Type" : "Index");
            if (id == 0 || Find("dlc/darkzone/interaction_define", kind, "Id") is not { } interaction) continue;
            var target = row[shifted ? "Index" : "CustomParam"].At(0).U();
            if (target > 0 && Find("dlc/darkzone/level", target) != null) destinations[id] = target;
            var items = interaction["Item"].Items();
            if (items.Length > 0) index[id] = items;
        }
        foreach (var row in Rows(region + "points_extra"))
        {
            var id = row.U("Id");
            if (id == 0) continue;
            index[id] = [..index.GetValueOrDefault(id) ?? [], ..row["Drop"].Items()];
        }
        var patrol = Rows(region + "patrol_npcs").ToLookup(x => x.U("GroupId"), x => x.U("Index"));
        return new MapData(region, index, patrol, destinations);
    }

    internal static void OnFishing(Expedition e, uint map)
    {
        var packed = e.Get(Group, 2);
        var level = packed & 65535;
        if (level == 0 || map == 0 || !Rows(Dir + "level_time").Any(x =>
            x.U("LevelID") == level && x.U("ID") == (packed >> 16) && x.U("MapID") == map)) return;
        var act = e.Get(Group, 1);
        foreach (var row in Rows(Dir + "mission"))
        {
            if (row.U("Type") != 7 || row.U("ActId") != act || !Available(e, row)) continue;
            var id = row.U("ID");
            if ((e.Get(TaskGroup, id) >> 1) < row.U("CheckValue")) e.Add(TaskGroup, id, 2);
        }
    }

    // BranchQuest_desc_02 explicitly includes fish outside the island. The original
    // island nodes 1-10 are absent from fishingnode. Count a real catch elsewhere only
    // while the same commission and capture-map run are live at both ends of the cast.
    internal sealed record FishingTrip(uint Offer, uint Seed);
    internal static FishingTrip? OutsideTrip(PlayerInstance player, uint map)
    {
        var e = new Expedition(player);
        if (e.Get(Group, 1) != 2 || e.Get(Group, 2) != 0 || e.Get(Group, 13) is not (> 0 and var offer) ||
            Find(Dir + "mission", 1002) is not { } task || task.U("ActId") != 2 || task.U("Type") != 7 ||
            task.U("Group") != 2 || task["Param"].Numbers().Length != 0 || !Available(e, task) ||
            (e.Get(TaskGroup, 1002) >> 1) >= task.U("CheckValue")) return null;
        var region = Find("dlc/vircapture/captureregion", map, "MapId").U("Id");
        var season = Find("dlc/vircapture/timelist", e.Get(128, 1), "Id");
        if (region == 0 || season == null || !season["CaptureRegionId"].Numbers().Contains(region) ||
            e.Match(201, region) is not { } run) return null;
        return new FishingTrip(offer, run.Seed);
    }

    internal static void LandOutside(PlayerInstance player, NtfSyncPlayer sync, uint map, FishingTrip trip)
    {
        if (OutsideTrip(player, map) == trip) new Expedition(player, sync).Add(TaskGroup, 1002, 2);
    }

    private static JsonArray Empty(uint packed) => new(packed, new JsonArray(), new JsonArray(), new JsonArray(),
        new JsonObject(), new JsonObject(), new JsonArray(), 0, 0, 0, 0);

    internal override async Task<JsonNode> Run(Expedition e, string api, JsonObject p, JsonNode? raw)
    {
        var history = OfflineState.Read<History>(e.Player, Slot);
        var day = OfflineActivityState.SignDayNow();
        var now = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var level = p.U("nLevelID");
        var act = Find(Dir + "darkzone", e.Get(Group, 1)) ??
            Rows(Dir + "darkzone").LastOrDefault(x => Rows(Dir + "mission").Any(m => m.U("ActId") == x.U("ID"))) ??
            Latest(Dir + "darkzone", "BeginTime");
        if (api == "DarkZone_EnterLevel")
            act = Rows(Dir + "darkzone").FirstOrDefault(x => x["Levels"].Numbers().Contains(level));
        var stage = Find(Dir + "level_common", level, "LevelID");
        if (act == null || api == "DarkZone_EnterLevel" && (stage == null || level > 65535)) return Bad();
        var id = act.U("ID");
        e.Set(Group, 1, id);
        e.Max(Group, 7, 1);
        if (history.Day != day)
        {
            if (history.Day != 0) e.Set(Group, 24, 0);
            history.Day = day;
        }
        var dataId = (uint)(Array.IndexOf(act["Levels"].Numbers(), level) + 2);
        var active = e.Get(Group, 2) & 65535;
        var fight = e.Str(Group, dataId) as JsonArray;
        if (api == "DarkZone_EnterLevel" && fight is { Count: 11 })
        {
            // The first map of each event shares string slot 2. Preserve older saves which
            // still have their only copy there before entering a different event.
            var previous = fight[0].U() & 65535;
            if (previous != level && Find(Dir + "level_common", previous, "LevelID") != null)
                history.Maps[previous] = fight;
        }
        if (fight?.Count != 11 || (fight[0].U() & 65535) != level)
            fight = history.Maps.GetValueOrDefault(level);
        if (fight != null && (fight.Count != 11 || (fight[0].U() & 65535) != level)) return Bad();
        JsonObject result = new();
        void Save()
        {
            history.Maps[level] = fight!;
            e.Str(Group, dataId, fight!);
        }
        switch (api)
        {
            case "DarkZone_CheckOpenAct":
                result["bOpen"] = true;
                result["nId"] = id;
                result["nBeginTime"] = OfflineActivityState.Timestamp(act["BeginTime"]?.ToString() ?? "");
                result["nEndTime"] = Math.Max(now + 86400L, OfflineActivityState.Timestamp(act["EndTime"]?.ToString() ?? ""));
                break;
            case "DarkZone_EnterLevel":
                if (dataId < 2) return Bad();
                if (active != level) history.Mini = 0;
                var period = Rows(Dir + "level_time").LastOrDefault(x => x.U("LevelID") == level);
                var packed = level | ((period?.U("ID") ?? 1) << 16);
                fight ??= Empty(packed);
                // nTotalPoint is lifetime progress. Only nCurTotalPoint belongs to one
                // period. An old map saved in a previous listed period can exchange again.
                var oldPeriod = fight[0].U() >> 16;
                if (oldPeriod > 0 && oldPeriod < packed >> 16 && Rows(Dir + "level_time").Any(row =>
                    row.U("LevelID") == level && row.U("ID") == oldPeriod)) fight[8] = 0;
                fight[0] = packed;
                e.Set(Group, 2, packed);
                e.Add(Group, 3, 1);
                e.Set(Group, 5, now);
                Save();
                RefreshCollections(e, id);
                result["nSeed"] = Random.Shared.Next(1, 1_000_000_000);
                break;
            case "DarkZone_EnterMiniLevel":
                if (active == 0 || Find("dlc/darkzone/level", level) == null) return Bad();
                history.Mini = level;
                result["nLevelID"] = level;
                break;
            case "DarkZone_LeaveLevel":
                if (active == 0 || level != 0 && active != level) return Bad();
                e.Set(Group, 2, 0);
                e.Set(Group, 5, 0);
                history.Mini = 0;
                break;
            case "DarkZone_EndExplore":
                if (fight == null || dataId < 2) return Bad();
                var reset = Empty(fight[0].U());
                reset[7] = fight[7].U();
                reset[8] = fight[8].U();
                fight = reset;
                Save();
                if (active == level)
                {
                    e.Set(Group, 2, 0);
                    e.Set(Group, 5, 0);
                    history.Mini = 0;
                }
                result["nLevelID"] = level;
                break;
            case "DarkZone_RefreshMission":
                var pool = Rows(Dir + "mission_list").Where(x => x.U("ActId") == id).OrderBy(x => x.U("Day")).ToArray();
                if (pool.Length == 0) return Bad();
                int weekday = ((int)day + 3) % 7 + 1;
                var batch = pool.LastOrDefault(x => x.U("Day") <= weekday) ?? pool[^1];
                var start = day - (uint)((weekday + 7 - batch.U("Day")) % 7);
                if (history.RefreshDay == start) return Bad("ui.TxtReceived");
                var picks = batch["List"].Numbers().Distinct().OrderBy(_ => Random.Shared.Next()).Take((int)Math.Min(10, batch.U("Count"))).ToArray();
                if (picks.Length == 0) return Bad();
                for (var i = 0; i < 10; i++)
                {
                    var pick = picks.ElementAtOrDefault(i);
                    e.Set(Group, (uint)i + 14, pick);
                    if (pick > 0) e.Set(TaskGroup, pick, 0);
                }
                e.Set(Group, 13, now);
                history.RefreshDay = start;
                break;
            case "DarkZone_TrackingMission":
            case "DarkZone_CompleteMission":
            case "DarkZone_GetMissionAward":
                var mission = Find(Dir + "mission", p.U("nId"));
                if (mission == null || mission.U("ActId") != id || !Available(e, mission)) return Bad();
                var key = mission.U("ID");
                var value = e.Get(TaskGroup, key);
                result["nId"] = key;
                if (api == "DarkZone_TrackingMission")
                {
                    e.Set(Group, 12, p["bClose"].Yes() ? 0 : key);
                    break;
                }
                if (api == "DarkZone_CompleteMission")
                {
                    if (active == 0 || !act["Levels"].Numbers().Contains(active)) return Bad();
                    var param = mission["Param"].At(0).U();
                    var valid = mission.U("Type") switch
                    {
                        3 => param > 0 && param == p.U("nNpcId"),
                        // DarkZoneMiniLogic.OnStart opens the map locally. On return the client
                        // re-enters the parent and reports the mission, with no child entry RPC.
                        11 => param > 0 && param == p.U("nMiniLevelId") && (history.Mini == param ||
                            history.Mini == 0 && Maps.Value.TryGetValue(active, out var parent) &&
                            parent.Destinations.GetValueOrDefault(mission.U("Owactor")) == param),
                        _ => false
                    };
                    if (!valid || (value >> 1) >= mission.U("CheckValue")) return Bad();
                    e.Add(TaskGroup, key, 2);
                    break;
                }
                if ((value >> 1) < mission.U("CheckValue")) return Bad("achievement.NotFinished");
                e.Set(TaskGroup, key, value | 1);
                if (e.Get(Group, 12) == key) e.Set(Group, 12, 0);
                var items = mission["Rewards"].Items();
                foreach (var item in items.Where(IsExp)) Experience(e, id, item.ElementAtOrDefault(4));
                await e.Grant(items.Where(x => !IsExp(x)));
                if (mission.U("Group") == 1) RefreshCollections(e, id);
                result["tbAwardList"] = RewardGrant.ToAwardArray(items);
                break;
            case "DarkZone_GetLevelAward":
                var awards = new JsonArray();
                foreach (var n in p["tbIdList"].Numbers().Distinct())
                {
                    var sid = 8 + n / 30;
                    var flag = 1u << (int)(n % 30);
                    var tier = Tier(id, n);
                    if (tier == null || n > e.Get(Group, 7) || sid > 11 || (e.Get(Group, sid) & flag) != 0) continue;
                    e.Set(Group, sid, e.Get(Group, sid) | flag);
                    awards.Add(await e.Grant(tier["AwardList"].Items()));
                }
                result["tbAwardList"] = awards;
                break;
            default:
                if (fight == null || stage == null || active != level || dataId < 2) return Bad();
                if (api == "DarkZone_SaveFightData")
                {
                    if (p["tbData"] is not JsonArray { Count: 11 } next || next[0].U() != fight[0].U() ||
                        next.Skip(1).Take(6).Any(x => x is not (JsonArray or JsonObject)) ||
                        next.Skip(7).Any(x => x is not JsonValue || !uint.TryParse(x.ToString(), out _))) return Bad();
                    var copy = next.DeepClone().AsArray();
                    copy[7] = fight[7].U();
                    copy[8] = fight[8].U();
                    // Snapshots are cumulative until exchange/reset. A delayed save cannot lower
                    // the baseline, or restore pre-exchange samples and grant experience a second time.
                    copy[9] = next[8].U() == fight[8].U() ? Math.Max(next[9].U(), fight[9].U()) : fight[9].U();
                    copy[10] = Math.Max(next[10].U(), fight[10].U());
                    await Progress(e, history, fight, copy, id, stage);
                    fight = copy;
                }
                else if (api == "DarkZone_ExchangeKey")
                {
                    var keys = stage["KeyItem"].Numbers();
                    var count = p.U("nNum");
                    if (keys.Length != 4 || count == 0 || !e.SpendItems([[..keys, count]])) return Bad();
                    result["nNum"] = count; // The client adds the returned samples to the next snapshot.
                }
                else if (api == "DarkZone_ExchangeData")
                {
                    var rate = stage.U("SimpleRate");
                    var sample = fight[9].U();
                    var point = stage["PointItem"].Numbers();
                    var prices = stage["ExchangeRate"];
                    static bool ReadPrice(JsonNode? value, out double price) =>
                        double.TryParse(value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out price)
                        && double.IsFinite(price) && price >= 0;
                    if (rate == 0 || sample == 0 || point.Length != 4 ||
                        !ReadPrice(prices.At(0), out var unitPrice) || !ReadPrice(prices.At(1), out var batchPrice)) return Bad();
                    // Dark Terrace shows the unit price for every sample when whole batches have no separate price.
                    var change = Math.Floor(batchPrice == 0 ? sample * unitPrice :
                        sample % rate * unitPrice + sample / rate * batchPrice);
                    var gain = (uint)Math.Min(change, Math.Max(0L, (long)stage.U("PointMax") - fight[8].U()));
                    if (gain == 0) return Bad();
                    fight[7] = (uint)Math.Min(uint.MaxValue, (ulong)fight[7].U() + gain);
                    fight[8] = fight[8].U() + gain;
                    fight[9] = 0;
                    result["tbReward"] = await e.Grant([[..point, gain]]);
                }
                else
                {
                    var gain = Find(Dir + "gain", p.U("nGainId"));
                    if (gain == null || gain.U("LevelID") != level || p.U("dataId") != dataId ||
                        gain.U("Point") > fight[7].U() || gain.U("ID") > 31) return Bad();
                    var bit = 1u << (int)gain.U("ID");
                    var mask = history.Gains.GetValueOrDefault(level);
                    if ((mask & bit) != 0) return Bad("ui.TxtReceived");
                    history.Gains[level] = mask | bit;
                    result["tbReward"] = await e.Grant(gain["Reward"].Items());
                }
                Save();
                break;
        }
        OfflineState.Write(e.Player, Slot, history);
        return result;
    }

    private static bool IsExp(uint[] x) => x is [4, 1, 9, 1 or 2, ..];
    private static JsonObject? Tier(uint act, uint level) => Rows(Dir + "level_list")
        .FirstOrDefault(x => x.U("ID") == act && x.U("Level") == level);

    private static void Experience(Expedition e, uint act, uint amount)
    {
        var level = Math.Max(1, e.Get(Group, 7));
        ulong exp = (ulong)e.Get(Group, 6) + amount;
        while (Tier(act, level) is { } row && row.U("NeedExp") is > 0 and var need && exp >= need)
        {
            if (Tier(act, level + 1) == null) { exp = need; break; }
            exp -= need;
            level++;
        }
        e.Set(Group, 6, (uint)Math.Min(uint.MaxValue, exp));
        e.Set(Group, 7, level);
    }

    private static bool Available(Expedition e, JsonObject row)
    {
        var id = row.U("ID");
        var prior = row.U("PreID");
        return (e.Get(TaskGroup, id) & 1) == 0 && (prior == 0 || (e.Get(TaskGroup, prior) & 1) != 0) &&
            (row.U("Group") != 2 || Enumerable.Range(14, 10).Any(slot => e.Get(Group, (uint)slot) == id));
    }

    private static bool Bit(JsonNode? flags, uint id)
    {
        if (id == 0) return false;
        var pos = (int)((id - 1) / 32);
        var word = flags is JsonObject map ? map[(pos + 1).ToString()] : flags.At(pos);
        return (word.U() & (1u << (int)((id - 1) % 32))) != 0;
    }

    // A slate is a one-time map drop. It can already be in the bag when the previous
    // mission is claimed or an old save resumes, with no further pickup event to come.
    private static void RefreshCollections(Expedition e, uint act)
    {
        foreach (var mission in Rows(Dir + "mission"))
        {
            if (mission.U("ActId") != act || mission.U("Type") != 9 || !Available(e, mission) ||
                mission["Param"].Numbers() is not { Length: 4 } gdpl) continue;
            var template = GameResourceTemplateId.FromGdpl(gdpl);
            if (e.Player.InventoryManager.InventoryData.Items.Values.Any(i => i.TemplateId == template && i.ItemCount > 0))
                e.Max(TaskGroup, mission.U("ID"), 2);
        }
    }

    private static async Task Progress(Expedition e, History history, JsonArray old, JsonArray next, uint act, JsonObject stage)
    {
        var level = stage.U("LevelID");
        var map = Maps.Value[level];
        e.Index();
        var items = new List<uint[]>();
        foreach (var (id, point) in map.Points)
        {
            var key = ClaimKey(level, id);
            if (Bit(old[2], id)) history.Points.Add(key);
            if (!Bit(next[2], id) || !history.Points.Add(key)) continue;
            items.AddRange(point);
        }
        foreach (var id in old[3].Numbers())
            if (Find(map.Region + "tasks", id, "Id") != null) history.Tasks.Add(ClaimKey(level, id));
        foreach (var id in next[3].Numbers())
            if (Find(map.Region + "tasks", id, "Id") is { } task && history.Tasks.Add(ClaimKey(level, id)))
                items.AddRange(task["tbItem"].Items());
        if (items.Count > 0)
        {
            foreach (var item in items.Where(IsExp)) Experience(e, act, item.ElementAtOrDefault(4));
            await e.Grant(items.Where(x => !IsExp(x)));
            RefreshCollections(e, act);
        }
        var gained = Math.Max(0L, (long)next[9].U() - old[9].U());
        var xp = (uint)Math.Min(gained, Math.Max(0L, (long)stage.U("MaxDailyExp") - e.Get(Group, 24)));
        if (xp > 0)
        {
            e.Add(Group, 24, xp);
            Experience(e, act, xp);
        }
        var kills = Math.Max(0L, (long)next[10].U() - old[10].U());
        foreach (var mission in Rows(Dir + "mission"))
        {
            if (mission.U("ActId") != act || !Available(e, mission)) continue;
            var param = mission["Param"].Numbers();
            var key = mission.U("ID");
            long value = mission.U("Type") switch
            {
                4 => (e.Get(TaskGroup, key) >> 1) + kills,
                5 when param.Length != 0 => map.Patrol.Contains(param[0]) &&
                     map.Patrol[param[0]].All(id => Bit(next[1], id)) ? 1 : 0,
                6 => history.Tasks.Contains(ClaimKey(level, param.FirstOrDefault())) ? 1 : 0,
                _ => 0
            };
            if (value > 0) e.Max(TaskGroup, key, (uint)Math.Min(mission.U("CheckValue"), value) << 1);
        }
    }
}
