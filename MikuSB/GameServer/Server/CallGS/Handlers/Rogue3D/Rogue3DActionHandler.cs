using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Rogue;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Rogue.RogueData;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Rogue3D;

internal abstract class Rogue3DActionHandler : OfflineActionHandler
{
    internal override async Task<(JsonNode Payload, NtfSyncPlayer? Sync)> Execute(
        PlayerInstance player, string api, JsonNode? args)
    {
        var game = new Maze(player);
        var result = await game.Apply(api, args);
        return (result, game.Sync);
    }
}

internal sealed partial class Maze(PlayerInstance player) : RoguePlayer(player, 124, 56)
{
    private const string Root = "dlc/rogue3d/";
    private const string Invalid = "rogue3.massage_gameProcessError";
    private static JsonObject? Config(string file, uint id, string field = "ID") => Find(Root + file, id, field);
    private static readonly Lazy<Dictionary<uint, JsonObject[]>> Rooms = new(() => Rows(Root + "server_07_gameplay")
        .GroupBy(r => r.U("GroupId")).ToDictionary(g => g.Key, g => g.OrderBy(r => r.U("NodeId")).ToArray()));
    private static readonly Lazy<Dictionary<string, string>> SaveKeys = new(() => Rows(Root + "server_08_compress")
        .Where(r => r["key"] != null && r["value"] != null)
        .GroupBy(r => r["key"]!.ToString()).ToDictionary(g => g.Key, g => g.First()["value"]!.ToString()));
    private static JsonNode? Field(JsonObject data, string key) => data[key] ?? data[SaveKeys.Value.GetValueOrDefault(key, key)];
    private static readonly Lazy<Dictionary<string, uint>> NumberCodes = new(() => Rows(Root + "server_08_compress")
        .Where(r => r.U("type") == 2 && r["value"] != null)
        .ToDictionary(r => r["value"]!.ToString(), r => r.U("key")));
    private static uint SavedNumber(JsonNode? value, uint fallback = 0) =>
        value is JsonValue v && v.TryGetValue<string>(out var key) && NumberCodes.Value.TryGetValue(key, out var n)
            ? n : value.Num(fallback);
    private JsonObject Activity => Config("server_04_timelist", Get(1)) ?? Rows(Root + "server_04_timelist").First();
    private JsonObject? Season => Config("server_10_season", Get(1001), "SeasonID");
    private sealed class Run
    {
        public uint Seed { get; set; }
        public uint Difficulty { get; set; }
        public uint Gameplay { get; set; }
        public uint SeasonId { get; set; }
        public uint? SaveIndex { get; set; }
        public uint Mode { get; set; }
        public uint ChaosWave { get; set; }
        public HashSet<uint> Cleared { get; set; } = [];
        public bool Closed { get; set; }
        public JsonObject? Result { get; set; }
    }

    private sealed class DailyLimit
    {
        public uint Day { get; set; }
    }

    private void RefreshLimits()
    {
        var limits = OfflineState.Read<DailyLimit>(Player, 105);
        var today = OfflineActivityState.SignDayNow();
        if (today <= limits.Day) return;
        // Preserve pre-existing counters until their first observed day boundary.
        if (limits.Day != 0)
        {
            Put(9, 0);
            Put(1011, 0);
        }
        limits.Day = today;
        OfflineState.Write(Player, 105, limits);
    }

    internal async Task<JsonNode> Apply(string api, JsonNode? args)
    {
        JsonObject req = args as JsonObject ?? [];
        if (req.ContainsKey("nOfflineSeason") && api != "Rogue3D_CheckOpenAct" &&
            ScriptRequest.UInt(req["nOfflineSeason"]) != Get(1001)) return Error(Invalid);
        if (api.StartsWith("Rogue3DScoreModel_")) return await Score(api, req);
        if (api.StartsWith("Rogue3DUav_")) return Uav(api, args);
        if (api.Contains("Journey")) return await Journey(api, req);
        if (api is "Rogue3D_CheckOpenAct" or "Rogue3D_SelectMode")
        {
            if (api == "Rogue3D_CheckOpenAct")
            {
                if (args is not (null or JsonObject or JsonArray { Count: 0 })) return Error(Invalid);
                if (ChoosePeriod(req) is { } rejected) return rejected;
            }
            var mode = api == "Rogue3D_SelectMode" ? ScriptRequest.UInt(req["nModeID"]) : 0;
            if (api == "Rogue3D_SelectMode" && Config("server_11_gamemode", mode).U("IsOpen") != 1)
                return Error(Invalid);
            RefreshLimits();
            Sync.MergeFrom(Rogue3DStateHelper.EnsureUnlockState(Player));
            if (Get(1) == 0) Put(1, Activity.U("ID"));
            if (Get(3) == 0) Put(3, 1);
            if (Get(1001) == 0) Put(1001, Rows(Root + "server_10_season").Last().U("SeasonID"));
            if (Get(3101) == 0 && Season.U("UavId") is > 0 and var drone)
            {
                Put(3101, drone);
                Put(3102, Config("uav/uav", drone)?["CoreList"].At(0).Num() ?? 0);
            }
            if (mode != 0) OfflineState.Write(Player, 102, new Run { Mode = mode });
            var open = new JsonObject { ["bOpen"] = true };
            if (api == "Rogue3D_CheckOpenAct")
                open["tbOfflineWindow"] = new JsonObject
                {
                    ["nActId"] = Activity.U("ID"), ["nSeasonId"] = Season.U("SeasonID"), ["nEndTime"] = 2082657600
                };
            return open;
        }

        var season = api.Contains("Season");
        uint off = season ? 1000u : 0u, slot = season ? 101u : 100u, save = season ? 2u : 1u;
        var diff = req.U("nDiffId");
        var cfg = Config("server_01_difficult", diff, "DifficultID");
        var groups = cfg?["GameplayGroup"].Ids() ?? [];
        switch (api)
        {
            case "Rogue3D_SelectDiff":
                if (groups.Length == 0 || cfg.U("Type") != 2 || ScriptRequest.UInt(req["nDiffId"]) != diff ||
                    Get(8) != 0 && Get(5) != diff) return Error(Invalid);
                Put(5, diff);
                if (!groups.Contains(Get(6))) Put(6, groups[Get(4) % groups.Length]);
                return new JsonObject();
            case "Rogue3D_SelectTalent":
            case "Rogue3D_SelectSeasonTalent":
                var talent = ScriptRequest.UInt(req["nTalentId"]);
                var option = Config("server_03_talent", talent, "TalentID");
                if (option == null || option.U("UnlockCondition") is > 0 and var tech && Get(tech) == 0 ||
                    !season && Config("server_01_difficult", Get(5), "DifficultID").U("Type") != 2 ||
                    Get(off + 8) != 0 && Get(off + 7) != talent) return Error(Invalid);
                if (season && Get(off + 6) == 0 && Get(off + 8) == 0)
                {
                    var seasonDiff = Config("server_11_gamemode", 1)?["DifficultList"].At(0).Num() ?? 0;
                    if (Config("server_01_difficult", seasonDiff, "DifficultID")?["GameplayGroup"].Ids() is { Length: > 0 } maps)
                        Put(off + 6, maps[Get(off + 4) % maps.Length]);
                }
                Put(off + 7, talent);
                return new JsonObject();
            case "Rogue3D_GetQuestAward":
            case "Rogue3D_GetSeasonQuestAward":
                if (season && Season == null) return Error();
                return await Claim(req["tbIdList"], season ? Season! : Activity);
            case "Rogue3D_GetLevelAward":
            case "Rogue3D_MonsterRikiAward":
            case "Rogue3D_UpgradeTech":
            case "Rogue3D_RestrictTech":
            case "Rogue3D_GetSeasonLotteryAward":
                return await Progression(api, args);
        }

        var run = OfflineState.Read<Run>(Player, slot);
        var entered = Get(off + 8) > 0;
        var gameplay = Get(off + 6);
        bool SamePeriod() => run.SeasonId == 0 || run.SeasonId == Get(1001);
        bool SameRun() => SamePeriod() && (run.SaveIndex == null || run.SaveIndex == Get(off + 4));
        if (api is "Rogue3D_EnterLevel" or "Rogue3D_EnterSeasonLevel")
        {
            if (groups.Length == 0 || cfg.U("Type") != (season ? 1 : 2) ||
                !season && Get(5) > 0 && Get(5) != diff || entered && (!groups.Contains(gameplay) || !SameRun()))
                return Error(Invalid);
            RefreshLimits();
            if (!entered && Get(9) >= Activity.U("DailyCount", uint.MaxValue)) return Error(Invalid);
            if (!entered || run.Seed == 0 || run.Closed)
            {
                // Rotate through the table across new runs. Resuming an existing checkpoint never changes its group.
                gameplay = groups.Contains(gameplay) ? gameplay : groups[Get(off + 4) % groups.Length];
                run = new Run { Difficulty = diff, Gameplay = gameplay, Seed = Seed(),
                    SaveIndex = Get(off + 4), SeasonId = season ? Get(1001) : 0 };
                OfflineState.Write(Player, slot, run);
            }
            if (run.Difficulty != diff || run.Gameplay != gameplay) return Error(Invalid);
            if (!season) Put(5, diff);
            Put(off + 6, gameplay);
            if (!entered && req["tbTeam"] is JsonArray team) Save(save + 3, team);
            Add(off + 8);
            return new JsonObject { ["nSeed"] = run.Seed };
        }

        var reset = api.EndsWith("LevelReset");
        if (run.Closed && SamePeriod() && !reset && api.EndsWith("LevelSettlement") && run.Seed != 0 &&
            run.Seed == req.U("nSeed") && run.Difficulty == diff && run.Result != null) return run.Result;
        if (reset && (!entered || run.Seed == 0) && (Get(off + 7) > 0 || gameplay > 0) && groups.Contains(gameplay))
            run = new Run { Gameplay = gameplay, Difficulty = diff };
        else if (!entered || run.Closed || !SameRun() || gameplay != run.Gameplay || run.Seed == 0) return Error(Invalid);
        if (!Rooms.Value.TryGetValue(gameplay, out var rooms)) return Error(Invalid);
        if (req.ContainsKey("nSeed") && req.U("nSeed") != run.Seed ||
            req.ContainsKey("nDiffId") && diff != run.Difficulty) return Error(Invalid);

        if (api.EndsWith("RoomSettlement"))
        {
            var node = req.U("nNodeId");
            if (node == 0 || node > rooms.Length || !RogueCombat.TryRead(req, out var report)) return Error(Invalid);
            if (run.Cleared.Add(node))
            {
                report.Record(Player, Sync);
                Put(off + 10, Math.Max(Get(off + 10), node));
                OfflineState.Write(Player, slot, run);
            }
            return new JsonObject();
        }

        bool Matches(JsonObject data) =>
            (Field(data, "index") is not { } index || SavedNumber(index, uint.MaxValue) == Get(off + 4)) &&
            (Field(data, "gameplayId") is not { } game || SavedNumber(game) == gameplay) &&
            (Field(data, "talentId") is not { } talent || SavedNumber(talent) == Get(off + 7));

        if (api is "Rogue3D_SaveFightData" or "Rogue3D_SaveSeasonFightData")
        {
            var checkpoint = req["tbData"] switch
            {
                JsonObject data => data,
                JsonArray { Count: 0 } => new JsonObject(), // An empty Lua table clears the checkpoint.
                _ => null
            };
            if (checkpoint == null || !Matches(checkpoint) || Field(checkpoint, "isEnd").Yes() ||
                !ValidMonsterReport(Field(checkpoint, "tbKillMons")))
                return Error(Invalid);
            var node = Field(checkpoint, "nodeId").Num(checkpoint.Count == 0 ? 0 : uint.MaxValue);
            if (node >= rooms.Length || checkpoint.Count > 0 && node < Field(Read(save) as JsonObject ?? [], "nodeId").Num())
                return Error(Invalid);
            RecordCollection(checkpoint);
            Save(save, checkpoint);
            Put(off + 10, node);
            run.ChaosWave = req.U("chaosWave");
            OfflineState.Write(Player, slot, run);
            return new JsonObject();
        }

        if (run.Difficulty != diff || cfg == null || !reset && req.U("nSeed") != run.Seed) return Error(Invalid);
        // An unsuccessful finish carries a log only. The client expects to resume the same checkpoint.
        if (!reset && req["tbFightData"] == null)
            return req["tbLog"] is JsonObject ? new JsonObject { ["nDiffId"] = diff } : Error(Invalid);
        var end = reset ? (Read(save) as JsonObject ?? []) : req["tbFightData"] as JsonObject;
        if (end == null || !Matches(end) || !RogueCombat.TryRead(req, out var lastRoom)) return Error(Invalid);
        var kills = Field(end, "tbKillMons");
        if (!ValidMonsterReport(kills))
        {
            if (!reset) return Error(Invalid);
            kills = null; // An old malformed checkpoint must remain resettable.
        }
        var cur = Field(end, "nodeId").Num();
        if (!reset && (!Field(end, "isEnd").Yes() || cur != rooms.Length)) return Error(Invalid);
        var count = reset ? (int)Math.Min(cur, (uint)rooms.Length) - (Field(end, "nodeState").Num() < 2 ? 1 : 0) : rooms.Length;
        RefreshLimits();
        var completed = rooms.Take(count).ToArray();
        var rewards = LevelRewards(cfg, completed);
        var consumed = SpendJourneySan(completed);
        RecordCollection(end);
        var drops = MonsterDrops(kills);
        await Grant(rewards);
        if (!reset)
        {
            // Rogue3DMgr normally submits the final room before the level envelope.
            if (!run.Cleared.Contains(cur)) lastRoom.Record(Player, Sync);
            if (!season) Add(20 + diff);
            Add(9);
            RecordClear(end, diff, season);
        }
        Add(off + 4);
        if (!season) Put(5, 0);
        foreach (var i in new uint[] { 6, 7, 8, 10 }) Put(off + i, 0);
        Save(save, new JsonObject());
        Save(save + 3, new JsonArray());
        run.Closed = true;
        if (reset) run.Seed = 0;
        run.Result = new JsonObject
        {
            ["nDiffId"] = diff, ["tbLevelAward"] = AwardRows(rewards), ["tbMonsterDropRiki"] = drops,
            ["nConsumeSan"] = consumed
        };
        OfflineState.Write(Player, slot, run);
        return run.Result;
    }
}
