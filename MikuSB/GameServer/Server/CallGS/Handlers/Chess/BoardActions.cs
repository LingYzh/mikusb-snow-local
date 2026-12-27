using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Festival;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using static MikuSB.GameServer.Game.Festival.FestivalData;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Chess;

[CallGSApi("ChessLogic_CheckOpenAct")]
[CallGSApi("ChessLogic_EnterMap")]
[CallGSApi("ChessLogic_ChangeFormation")]
[CallGSApi("Chess_EnterLevel")]
[CallGSApi("Chess_LevelFail")]
[CallGSApi("Chess_LevelSettlement", Settlement = true)]
[CallGSApi("chess.apply_get_reward")]
[CallGSApi("chess.apply_map_complete")]
[CallGSApi("chess.apply_on_map_save")]
[CallGSApi("chess.client_operation_log")]
[CallGSApi("RichmanLogic_CheckOpenAct")]
[CallGSApi("RichmanLogic_EnterMap")]
[CallGSApi("RichmanLogic_MapSettlement")]
[CallGSApi("RichmanLogic_VoteGirl")]
[CallGSApi("RichmanLogic_ReceiveVoteveReward")]
[CallGSApi("RichManLoveLogic_CheckOpenAct")]
[CallGSApi("RichManLoveLogic_EnterMap")]
[CallGSApi("RichManLoveLogic_EnterMapLog")]
[CallGSApi("RichManLoveLogic_MapSettlement")]
[CallGSApi("RichManLoveLogic_SettlementUnlockEnd")]
[CallGSApi("RichManLoveLogic_LikeEnd")]
[CallGSApi("RichManLoveLogic_UseDice")]
[CallGSApi("RichManLoveLogic_QuickGetReward")]
internal sealed class BoardActions : FestivalAction
{
    private const string Root = "challenge/chess/";
    private const uint ChessRun = 308, BoardRun = 309;
    private sealed class BoardState
    {
        public uint Visited { get; set; }
        public uint Cleared { get; set; }
        public uint Op { get; set; }
        public Dictionary<uint, uint> Maps { get; set; } = [];
        public Dictionary<uint, string> Saves { get; set; } = [];
    }

    private static JsonObject? Map(uint act, uint map) => Rows(Root + "chess_map").FirstOrDefault(r => r.U("ID") == act && r.U("MapId") == map);

    // The live events reused these slots in successive years. Keep each board's map progress when switching offline.
    private static void Switch(FestivalPlayer p, uint act)
    {
        var old = p.Get(12, 0);
        if (old != act && old is >= 1 and <= 4)
        {
            var previous = new BoardState {
                Visited = p.Get(12, 2), Cleared = p.Get(12, 99), Op = p.Get(12, 202),
                Maps = p.Values(121).Where(kv => kv.Key is >= 11 and <= 45).ToDictionary(),
                Saves = p.Player.Data.StrAttrs.Where(a => a.Gid == 52 && a.Sid is >= 1 and <= 8)
                    .GroupBy(a => a.Sid).ToDictionary(g => g.Key, g => g.First().Val)
            };
            OfflineState.Write(p.Player, 310 + old, previous);
            var next = OfflineState.Read<BoardState>(p.Player, 310 + act);
            p.Set(12, 2, next.Visited);
            p.Set(12, 99, next.Cleared);
            p.Set(12, 202, next.Op);
            foreach (var sid in previous.Maps.Keys.Union(next.Maps.Keys)) p.Set(121, sid, next.Maps.GetValueOrDefault(sid));
            foreach (var sid in previous.Saves.Keys.Union(next.Saves.Keys)) p.Text(52, sid, next.Saves.GetValueOrDefault(sid, ""));
        }
        p.Set(12, 0, act);
        p.Set(12, 201, 1);
    }

    internal override async Task<JsonNode> Apply(FestivalPlayer p, string api, JsonObject req, JsonArray? list)
    {
        var love = api.StartsWith("RichManLove", StringComparison.Ordinal);
        var classic = api.StartsWith("RichmanLogic", StringComparison.Ordinal);
        var act = p.Get(12, 0);
        if (api.EndsWith("_CheckOpenAct", StringComparison.Ordinal))
        {
            act = love ? 3u : classic ? act == 2 ? 2u : 4u : 1u;
            if (Row(Root + "chess", act) is not { } period) return new JsonObject { ["bOpen"] = false };
            Switch(p, act);
            return new JsonObject { ["bOpen"] = true, ["nId"] = act, ["nBeginTime"] = Timestamp(period["BeginTime"]), ["nEndTime"] = int.MaxValue };
        }
        if (api.EndsWith("_EnterMap", StringComparison.Ordinal))
        {
            var id = req.U("nId");
            var map = req.U("nMapId");
            if ((love ? id != 3 : classic ? id is not (2 or 4) : id != 1) || Map(id, map) == null) return Error();
            if ((classic || love) && req["bContinue"]?.GetValueKind() is not (null or JsonValueKind.True or JsonValueKind.False))
                return Error();
            Switch(p, id);
            var visited = p.Get(12, 2);
            var flag = 1u << (int)map;
            p.Set(12, 2, visited | flag);
            var result = new JsonObject { ["nId"] = id, ["nMapId"] = map, ["First"] = (visited & flag) == 0 ? 1 : 0 };
            if (classic || love)
            {
                if (req["bContinue"]?.GetValueKind() != JsonValueKind.True)
                {
                    p.Set(121, 10 * map + 1, 0);
                    p.Set(121, 10 * map + 3, 0);
                }
                p.Set(121, 10 * map + 2, 1);
                result["nSeed"] = p.Begin(BoardRun, map, id);
            }
            return result;
        }
        if (love || classic) return await Richman(p, api, act, req);
        if (api == "ChessLogic_ChangeFormation")
        {
            // ChessLogic.SetLineup serializes an empty slot as [0], a card as [id, isTrial].
            static bool Valid(JsonNode? row) => row is JsonArray { Count: 1 or 2 } slot &&
                slot[0] is JsonValue id && id.TryGetValue<uint>(out var value) &&
                (slot.Count == 1 ? value == 0 : value > 0 && slot[1]?.GetValueKind() is JsonValueKind.True or JsonValueKind.False);
            if (req["tbFormation"] is not JsonArray { Count: 3 } team ||
                team.Any(row => !Valid(row)) ||
                team.Select(row => row.At(0)).Where(x => x != 0).GroupBy(x => x).Any(g => g.Count() > 1)) return Error();
            p.Text(12, 51, team.ToJsonString());
            return new JsonObject();
        }
        if (api == "chess.client_operation_log")
        {
            if (list is not { Count: 7 } || list.At(0) != 1 || list.At(1) != 1 || list.At(3) == 0) return Error();
            OfflineState.Write(p.Player, 315, new { Map = list.At(2), Action = list.At(3), Score = list.At(4) });
            return new JsonObject();
        }
        if (act != 1 || req.U("activityId") != act || req.U("activityType") != 1) return Error();
        var entered = p.Get(12, 2);
        bool Visited(uint map) => Map(1, map) != null && (entered & (1u << (int)map)) != 0;
        if (api == "chess.apply_map_complete")
        {
            var map = req.U("mapId");
            if (!Visited(map)) return Error();
            p.Set(12, 99, p.Get(12, 99) | (1u << (int)map));
            return new JsonObject();
        }
        if (api == "chess.apply_get_reward")
        {
            var id = req.U("rewardIndex");
            var row = Row("chess/dlc1/rewards", id, "Id");
            var sid = 100 + id / 32;
            var bit = 1u << (int)(id % 32);
            if (row == null || !Visited(row.U("Map")) || (p.Get(12, sid) & bit) != 0 || row["GDPL"].Awards() is not { Length: > 0 } rewards)
                return new JsonArray();
            p.Set(12, sid, p.Get(12, sid) | bit);
            return await p.Give(rewards);
        }
        if (ScriptRequest.Text(req["moduleName"]) != "dlc1") return Error();
        if (api == "chess.apply_on_map_save")
        {
            // ChessData.SaveData sends NtfSetStrAttr first. The CallGS message only lists changed map IDs.
            var maps = req["tbMapId"].Ids();
            if (req["tbMapId"] is not JsonArray || maps.Any(map => map != 0 && Map(1, map) == null)) return Error();
            foreach (var map in maps.Distinct())
                if (p.Str(12, map) is { } data) p.Text(12, map, data);
            return new JsonObject { ["tbMapId"] = req["tbMapId"]?.DeepClone() };
        }
        var fight = req.U("fightId");
        if (Row("chess/dlc1/cfg/fight", fight, "Id") is not { } cfg || entered == 0) return Error();
        if (api == "Chess_EnterLevel") return req.U("nTeamID") is > 0 and <= int.MaxValue
            ? new JsonObject { ["nSeed"] = p.Begin(ChessRun, fight) } : Error();
        var fail = api == "Chess_LevelFail";
        var run = p.Run(ChessRun, fight, req.U("nSeed"), !fail || req.ContainsKey("nSeed"));
        if (run == null) return Error();
        if (fail)
        {
            if (run.Result != null) return Error();
            OfflineState.Clear(p.Player, ChessRun);
            return new JsonObject();
        }
        if (run.Result == null)
        {
            var awards = p.Get(12, 10 + fight) == 0 ? await p.Give(FestivalDrops.Items(cfg.U("FirstDropID"))) : new JsonArray();
            p.Inc(12, 10 + fight);
            run.Result = new JsonObject { ["items"] = awards };
            OfflineState.Write(p.Player, ChessRun, run);
        }
        return run.Result["items"]!.DeepClone();
    }

    private static async Task<JsonObject> Richman(FestivalPlayer p, string api, uint act, JsonObject req)
    {
        var id = req.U("nId");
        if (api == "RichManLoveLogic_QuickGetReward")
        {
            // Prefer the original chess list. Only a period with no such list may
            // use its own DLC missions through the shared local claim path.
            if (Row(Root + "chess", act) is not { } cfg) return Error();
            var eligible = new[] { "Daily", "Weekly", "Normal" }.SelectMany(k => cfg[k].Ids()).ToHashSet();
            if (eligible.Count == 0)
            {
                if (req["tbIdList"] is not JsonArray { Count: > 0 and <= 64 } requested ||
                    BoardMissions.LocalBatch(p.Player, act, LocalTables.Numbers(requested)) is not { Ids.Length: > 0 } batch)
                    return Error();
                var awards = await BoardMissions.ClaimLocal(p.Player, p.Sync, batch.Ids);
                if (awards.Count == 0) return Error();
                return new JsonObject { ["tbAwards"] = awards };
            }
            var items = new List<uint[]>();
            foreach (var task in req["tbIdList"].Ids().Distinct().Where(eligible.Contains))
                if (await OfflineActivityQuests.ClaimQuest(p.Player, p.Sync, task) is { } granted) items.AddRange(granted);
            return new JsonObject { ["tbAwards"] = RewardGrant.ToAwardArray(items) };
        }
        if (api is "RichmanLogic_VoteGirl" or "RichmanLogic_ReceiveVoteveReward")
        {
            var award = Row(Root + "chess_richmanawards", id, "Id");
            if (award == null || Row("dlc/richman/def/02_npcs", id, "Id") == null) return Error();
            if (api == "RichmanLogic_VoteGirl")
            {
                var num = req.U("nNum");
                if (num == 0 || !RewardGrant.TryConsumeItem(p.Player, p.Sync, GameResourceTemplateId.FromGdpl(5,25,4,1), num)) return Error();
                p.Inc(118, id * 2 + 1, num);
                BoardMissions.Record(p, 2, 148, num);
                return new JsonObject { ["nNum"] = num };
            }
            if (p.Get(118, id * 2 + 1) < award.U("Vote") || p.Get(118, id * 2 + 2) != 0) return Error();
            p.Set(118, id * 2 + 2, 1);
            return new JsonObject { ["tbAward"] = await p.Give(award["Award"].Awards()) };
        }
        if (api == "RichManLoveLogic_UseDice")
        {
            if (act != 3 || !RewardGrant.TryConsumeCash(p.Player, p.Sync, 30, 1)) return Error();
            return new JsonObject();
        }
        if (api is "RichManLoveLogic_SettlementUnlockEnd" or "RichManLoveLogic_LikeEnd")
        {
            if (act != 3 || Row("dlc/richman_love/def/12_end", id, "id") == null) return Error();
            var like = api.EndsWith("_LikeEnd", StringComparison.Ordinal);
            if (like ? p.Get(131, id) == 0 : p.Run(BoardRun, req.U("nMapId"), 0, false) is not { Mode: 3 } attempt ||
                attempt.Result != null && p.Get(131, id) == 0) return Error();
            if (!like && p.Get(131, id) == 0) BoardMissions.Record(p, act, 218, 1, id);
            p.Set(131, like ? 25 + id : id, 1);
            return new JsonObject();
        }
        var log = api == "RichManLoveLogic_EnterMapLog";
        var map = req.U(log ? "nMapId" : "mapId");
        var run = p.Run(BoardRun, map, req.U("nSeed"));
        if (run == null || run.Mode != act || Map(act, map) is not { } board ||
            (api.StartsWith("RichmanLogic_", StringComparison.Ordinal) ? act is not (2 or 4) : act != 3)) return Error();
        if (log)
        {
            if (req["tbLog"] is not JsonArray { Count: >= 3 } data) return Error();
            OfflineState.Write(p.Player, 316, new { Map = map, run.Seed, Ability = ScriptRequest.Text(data[2]) });
            return new JsonObject();
        }
        if (run.Result != null) return run.Result;
        uint reward = 0;
        if (act != 3)
        {
            var rank = req.U("nRank");
            if (rank is 0 or > 4 || board["RankAward"] is not JsonArray ranks || rank > ranks.Count ||
                req.U("activityId") != act || Row(Root + "chess", act) is not { } settings) return Error();
            var day = (uint)((DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 4 * 3600) / 86400);
            var counter = OfflineState.Read<DayCounter>(p.Player, 317 + act);
            if (counter.Day != day)
            {
                if (counter.Day != 0)
                    for (uint i = 1; i <= 4; i++) p.Set(121, i * 10 + 4, 0);
                OfflineState.Write(p.Player, 317 + act, new DayCounter { Day = day });
            }
            var used = Enumerable.Range(1,4).Sum(i => (long)p.Get(121, (uint)i * 10 + 4));
            reward = (uint)Math.Min(ranks.At((int)rank - 1), Math.Max(0, settings.U("AwardDayMax") - used));
            if (reward > 0)
            {
                if (settings.U("Award") is > 0 and var money)
                {
                    reward = Math.Min(reward, uint.MaxValue - p.Get(1, money * 2 + 1));
                    RewardGrant.GrantCash(p.Player, p.Sync, money, reward);
                }
                else await p.Give([[5,25,4,1,reward]]);
                p.Inc(121, map * 10 + 4, reward);
            }
        }
        BoardMissions.Complete(p, act, map, reward, req);
        p.Inc(121, map * 10 + 5);
        p.Set(12, 99, p.Get(12, 99) | (1u << (int)map));
        p.Text(52, map, "");
        p.Text(52, map + 4, "");
        run.Result = new JsonObject { ["RewardNum"] = reward };
        OfflineState.Write(p.Player, BoardRun, run);
        return run.Result;
    }

    private sealed class DayCounter { public uint Day { get; set; } }
}
