using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Game.Rogue;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Rogue.RogueData;

namespace MikuSB.GameServer.Server.CallGS.Handlers.RogueLogic;

[CallGSApi("RogueLogic_ChangeFormation")]
[CallGSApi("RogueLogic_ClientMoveNext")]
[CallGSApi("RogueLogic_EnterRogue")]
[CallGSApi("RogueLogic_FetchDailyBuff")]
[CallGSApi("RogueLogic_FinishNode")]
[CallGSApi("RogueLogic_QuickGetReward")]
[CallGSApi("RogueLogic_RefreshShopGoods")]
[CallGSApi("RogueLogic_ResetRogue")]
[CallGSApi("RogueLogic_ReviveRole")]
[CallGSApi("RogueLogic_ShowOpenStory")]
[CallGSApi("RogueLogic_VisitShop")]
[CallGSApi("Rogue_LevelSettlement", Settlement = true)]
internal sealed class RogueLogicActions : OfflineActionHandler
{
    internal override string ResponseApi(string api) => api == "RogueLogic_ShowOpenStory" ? "" : api;

    internal override async Task<(JsonNode Payload, NtfSyncPlayer? Sync)> Execute(
        PlayerInstance player, string api, JsonNode? args)
    {
        var game = new ClassicRun(player);
        var result = await game.Apply(api, args as JsonObject ?? []);
        return (result, game.Sync);
    }
}

internal sealed partial class ClassicRun(PlayerInstance player) : RoguePlayer(player, 25, 25)
{
    private const string Root = "dlc/dlc1/rogue/";
    private const uint Slot = 130, Money = 9;
    private static readonly Lazy<ILookup<uint, JsonObject>> Maps = new(() => Rows(Root + "map1").ToLookup(r => r.U("MapID")));
    private static JsonObject? Config(string table, uint id) => Find(Root + table, id);
    private JsonObject info = [], path = [], roles = [];
    private JsonObject Activity => Config("activities", info.U("nID")) ?? Rows(Root + "activities").Last();
    private JsonObject? Node(uint id) => Maps.Value[info.U("nMapID")].FirstOrDefault(r => r.U("ID") == id);
    private uint Current => info.U("nCurNode");
    private JsonObject? Step => path[Current.ToString()] as JsonObject;
    private sealed class Fight
    {
        public uint Node { get; set; }
        public uint Level { get; set; }
        public uint Seed { get; set; }
        public uint? Map { get; set; }
        public JsonArray? Team { get; set; }
        public JsonArray? Result { get; set; }
    }

    internal async Task<JsonNode> Apply(string api, JsonObject req)
    {
        if (api == "RogueLogic_ShowOpenStory")
        {
            SaveString(9999, DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString());
            return new JsonObject();
        }
        info = Read(1) as JsonObject ?? [];
        if (api == "RogueLogic_FetchDailyBuff")
        {
            var day = OfflineActivityState.SignDayNow();
            RefreshMoves(day);
            return Daily(day);
        }
        path = Read(2) as JsonObject ?? [];
        roles = Read(3) as JsonObject ?? [];
        if (api == "RogueLogic_QuickGetReward") return await Claim(req["tbIdList"], Activity, "tbAwards");
        if (api is "RogueLogic_EnterRogue" or "RogueLogic_ResetRogue")
        {
            if (api.EndsWith("ResetRogue") || info.Count == 0) Start();
            else if (Node(Current) == null || Step == null || Activity.U("MapID") != info.U("nMapID")) return Error();
            else RefreshMoves(OfflineActivityState.SignDayNow());
            return new JsonObject { ["nID"] = info.U("nID") };
        }
        if (Node(Current) is not { } current || Step == null) return Error();
        if (api == "RogueLogic_ChangeFormation") return Formation(req["tbFormation"]);
        if (api == "Rogue_LevelSettlement") return await Settlement(req, current);
        if (api == "RogueLogic_ClientMoveNext") return Move(current, req.U("nID"), false);
        if (api == "RogueLogic_FinishNode" && req.U("nID") != Current && req.U("nType", 99) == 0)
            return Move(current, req.U("nID"), true);
        if (Step.U("nState") != 1 || (req.U("nID") != Current && req.U("nNodeID") != Current)) return Error();
        if (current.U("Node") == 3) return Shop(api, current, req);
        if (api != "RogueLogic_FinishNode" || current.U("Node") != req.U("nType")) return Error();
        var idx = req.U("nSelectIndex");
        var effect = Config("random", current.U("RandomID"))?["Effect" + idx].Ids() ?? [];
        if (Step.U("nSelectIndex") != 0 && Step.U("nSelectIndex") != idx) return Error();
        if (req.U("nState") == 1)
        {
            var level = current.U("Node") == 1 ? current.U("LevelID") : effect is [6, var target] ? target : 0;
            if (level == 0 || level != req.U("nLevelID") || Config("level", level) == null) return Error();
            var fight = new Fight { Node = Current, Level = level, Seed = Seed(), Map = info.U("nMapID"), Team = Read(5).List() };
            OfflineState.Write(Player, Slot, fight);
            if (idx != 0) Step!["nSelectIndex"] = idx;
            Save(2, path);
            return new JsonArray(new JsonObject { ["nSeed"] = fight.Seed });
        }
        if (idx is 0 or > 3) return Error();
        if (current.U("Node") == 4 && current["RestOption"] is JsonObject choices)
        {
            var value = choices.U(idx.ToString());
            if (value == 0) return Error();
            if (idx == 1) Health(value);
            if (idx == 2) EarnMoney(value);
            if (idx == 3)
            {
                var buffs = Rows(Root + "buff");
                for (var i = 0; i < value; i++) GiveBuff(buffs[Random.Shared.Next(buffs.Length)].U("ID"));
            }
        }
        else if (current.U("Node") == 2)
        {
            switch (effect)
            {
                case [1, var money]: EarnMoney(money); break;
                case [2, var price, var hp] when Spend(Money, price): Health(hp); break;
                case [3, var lost, var coins]: Health(-(int)lost); EarnMoney(coins); break;
                case [4, var buff] when Config("buff", buff) != null: GiveBuff(buff); break;
                case [7, var cost, var reward] when Config("buff", reward) != null && Spend(Money, cost): GiveBuff(reward); break;
                default: return Error();
            }
        }
        else return Error();
        Step!["nSelectIndex"] = idx;
        Complete(current);
        return new JsonArray();
    }

    internal static JsonObject Daily(uint day)
    {
        // TxtTutorialRogue09: three distinct cards with one effect per number of cards deployed.
        // Rotate within each table pool for a stable response across process restarts.
        JsonArray PickDaily(string file, string key, string pool)
        {
            var groups = Rows(Root + file).GroupBy(r => r.U(pool)).OrderBy(g => g.Key)
                .Select(g => g.OrderBy(r => r.U(key)).ToArray()).ToArray();
            JsonArray result = [];
            for (var i = 0; i < 3; i++)
            {
                var group = groups[i % groups.Length];
                var offset = (int)(day % group.Length) + i / groups.Length;
                result.Add(new JsonObject { ["nID"] = group[offset % group.Length].U(key) });
            }
            return result;
        }
        return new JsonObject { ["tbDailyBuffRole"] = PickDaily("role", "ID", "Dynamic"),
            ["tbDailyBuff"] = PickDaily("dayupbuff", "Id", "Lv") };
    }

    private static JsonObject Role(uint id, bool trial) => new()
    {
        ["RoleID"] = id, ["nGot"] = trial ? 0 : 1, ["nIsDead"] = 0, ["nCurHP"] = 100
    };

    // There is no daily amount in activities.txt. One complete route is the local
    // daily allowance. An undated save gets a baseline, with no retroactive refill.
    private void RefreshMoves(uint day)
    {
        var previous = info.U("nLastActDay");
        if (day <= previous || !RouteBudget.Value.TryGetValue(info.U("nMapID"), out var budget) ||
            Activity.U("MapID") != info.U("nMapID") || Node(Current) == null) return;
        if (previous != 0)
        {
            var available = Math.Max(budget, info.U("nAvaActTimes"));
            info["nAvaActTimes"] = available;
            info["nUpperActTimes"] = Math.Max(available, info.U("nUpperActTimes"));
        }
        info["nLastActDay"] = day;
        Save(1, info);
    }

    private void Start()
    {
        var activity = Activity;
        var map = activity.U("MapID");
        var cfg = Maps.Value[map];
        var first = cfg.First(r => r.U("Node") == 0).U("ID");
        // All fields named ConsumeVigor are zero in the three shipped maps. The UI still needs
        // an action to move. Budget a full route by its actual links, excluding page transitions.
        var moves = RouteBudget.Value[map];
        if (info.Count > 0) ResetRunQuests(activity);
        info = new JsonObject
        {
            ["nID"] = activity.U("ID"), ["nMapID"] = map, ["nCurNode"] = first,
            ["nAvaActTimes"] = moves, ["nUpperActTimes"] = moves, ["nUsedActTimes"] = 0,
            ["nLastActDay"] = OfflineActivityState.SignDayNow(),
            ["nRefreshTimes"] = 0, ["nReviveTimes"] = 0, ["nGoodsPriceBuff"] = 100
        };
        roles = [];
        foreach (var card in Player.CharacterManager.CharacterData.Characters) roles[card.Guid + "_P"] = Role(card.Guid, false);
        path = new JsonObject { [first.ToString()] = new JsonObject { ["nState"] = 2 } };
        Save(1, info);
        Save(2, path);
        Save(3, roles);
        foreach (var slot in new uint[] { 4, 5, 10, 11 }) Save(slot, new JsonArray());
        SaveString(9998, "0");
        SetCash(Money, activity.U("StartMoney"));
        OfflineState.Clear(Player, Slot);
    }

    private static uint MoveCost(JsonObject node) => node.U("Node") == 0 ? 0 : Math.Max(1, node.U("ConsumeVigor"));

    private static readonly Lazy<Dictionary<uint, uint>> RouteBudget = new(() => Maps.Value.ToDictionary(g => g.Key, g =>
    {
        // Each Next edge points forward. Map 10001 also lists absent targets 20012 and 20013.
        Dictionary<uint, uint> remaining = [];
        foreach (var node in g.OrderByDescending(n => n.U("ID")))
            remaining[node.U("ID")] = MoveCost(node) + node["Next"].Ids().Select(id => remaining.GetValueOrDefault(id)).DefaultIfEmpty().Max();
        return remaining[g.First(n => n.U("Node") == 0).U("ID")];
    }));

    private void ResetRunQuests(JsonObject activity)
    {
        // rogue.TxtResetWarn: reset per-run progress without making any paid reward claimable again.
        var ids = activity["TaskList"].Ids().ToHashSet();
        foreach (var attr in Player.Data.Attrs)
        {
            if (attr.Gid != OfflineActivityQuests.QuestGroup || attr.Val == 0 || (attr.Val & 1) != 0 || !ids.Contains(attr.Sid))
                continue;
            attr.Val = 0;
            RewardGrant.SyncAttr(Player, Sync, attr);
        }
    }

    private void EarnMoney(uint amount)
    {
        Credit(Money, amount);
        Progress(Activity, (type, p) => type == 3 && p is [4, 1, 6, 1] ? amount : 0);
    }

    private JsonObject Formation(JsonNode? list)
    {
        if (list is not JsonArray { Count: 3 } members) return Error();
        JsonArray team = [];
        HashSet<uint> seen = [];
        foreach (var member in members)
        {
            if (member is not JsonArray { Count: 1 or 2 }) return Error();
            var id = member.At(0).Num(uint.MaxValue);
            var trial = member.At(1).Yes();
            var key = id + (trial ? "_T" : "_P");
            if (id > 0 && (roles[key] is not JsonObject role || role.U("nIsDead") != 0 || !seen.Add(id))) return Error();
            team.Add(Role(id, trial));
        }
        Save(5, team);
        return new JsonObject();
    }

    private JsonObject Move(JsonObject from, uint id, bool page)
    {
        if (Step.U("nState") != 2 || !from["Next"].Ids().Contains(id) || Node(id) is not { } next ||
            page != (next.U("Node") == 0) || info.U("nAvaActTimes") < MoveCost(next)) return Error();
        Step!["nState"] = 3;
        info["nCurNode"] = id;
        path[id.ToString()] = new JsonObject { ["nState"] = page ? 2 : 1 };
        if (!page)
        {
            var cost = MoveCost(next);
            info["nAvaActTimes"] = info.U("nAvaActTimes") - cost;
            info["nUsedActTimes"] = info.U("nUsedActTimes") + cost;
            Progress(Activity, (t, _) => t == 83 ? cost : 0);
        }
        Save(1, info);
        Save(2, path);
        if (next.U("Node") == 3) CreateShop(next);
        return new JsonObject();
    }

    private void Complete(JsonObject current)
    {
        Step!["nState"] = 2;
        Save(2, path);
        var type = current.U("Node");
        Progress(Activity, (t, _) => t == 96 || t == 85 && type == 2 || t == 86 && type == 3 || t == 87 && type == 4 ? 1u : 0);
    }

    private void Health(double change)
    {
        foreach (var role in roles.Select(kv => kv.Value).OfType<JsonObject>().Where(r => r.U("nIsDead") == 0))
        {
            if (!double.TryParse(role["nCurHP"]?.ToString(), out var hp) || !double.IsFinite(hp)) continue;
            role["nCurHP"] = Math.Clamp(hp + change, 1, 100);
        }
        Save(3, roles);
    }
    private void GiveBuff(uint id)
    {
        var buffs = Read(4).List();
        buffs.Add(id);
        Save(4, buffs);
        Progress(Activity, (t, _) => t == 88 ? 1u : 0);
    }

    private async Task<JsonNode> Settlement(JsonObject req, JsonObject current)
    {
        var fight = OfflineState.Read<Fight>(Player, Slot);
        if (fight.Seed == 0 || req.U("nSeed") != fight.Seed || fight.Node != Current || req.U("nID") != Current ||
            req.U("nLevelID") != fight.Level || req.U("nState") is not (2 or 3) ||
            fight.Map is { } map && map != info.U("nMapID") || req.U("nType") != current.U("Node") ||
            current.U("Node") == 2 && Step.U("nSelectIndex") != req.U("nSelectIndex")) return Error();
        if (fight.Result != null) return fight.Result;
        if (Step.U("nState") != 1 || Config("level", fight.Level) is not { } cfg) return Error();
        JsonArray result = [];
        if (req.U("nState") == 2)
        {
            if (!RogueCombat.TryRead(req, out var report) ||
                req["tbHP"] is not (null or JsonArray { Count: <= 3 } or JsonObject { Count: <= 3 }) ||
                req["tbHP"] is JsonObject values && values.Any(entry => entry.Key is not ("1" or "2" or "3"))) return Error();
            var team = fight.Team ?? Read(5).List();
            for (var i = 0; i < team.Count; i++)
            {
                var raw = req["tbHP"] is JsonObject hpMap ? hpMap[(i + 1).ToString()] : req["tbHP"].At(i);
                if (raw == null) continue;
                if (raw is not JsonValue || !double.TryParse(raw.ToString(), out var hp) || !double.IsFinite(hp) || hp is < 0 or > 100)
                    return Error();
                var key = team[i].U("RoleID") + (team[i].U("nGot") == 1 ? "_P" : "_T");
                if (roles[key] is not JsonObject role) continue;
                role["nCurHP"] = hp;
                role["nIsDead"] = hp == 0 ? 1 : 0;
            }
            Save(3, roles);
            var rewards = cfg["BaseDropID"].List().Select(row => row.Ids()).Where(row => row.Length >= 4).ToArray();
            await Grant(rewards);
            result.Add(new JsonObject { ["Awards"] = AwardRows(rewards) });
            Complete(current);
            report.Record(Player, Sync);
            Progress(Activity, (t, _) => t switch { 84 => 1, 77 => report.Kills, _ => 0 });
            foreach (var reward in rewards)
                if (reward.Length == 5)
                    Progress(Activity, (t, p) => t == 3 && reward.Take(4).SequenceEqual(p) ? reward[4] : 0);
        }
        fight.Result = result;
        OfflineState.Write(Player, Slot, fight);
        return result;
    }
}
