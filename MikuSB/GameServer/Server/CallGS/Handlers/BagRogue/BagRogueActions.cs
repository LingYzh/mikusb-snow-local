using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Game.Rogue;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Rogue.RogueData;

namespace MikuSB.GameServer.Server.CallGS.Handlers.BagRogue;

[CallGSApi("BagRogue_AwardRefresh")]
[CallGSApi("BagRogue_CheckNewMapNode")]
[CallGSApi("BagRogue_CheckOpenAct")]
[CallGSApi("BagRogue_DoCraftItem")]
[CallGSApi("BagRogue_EnterLevel")]
[CallGSApi("BagRogue_EquipBag")]
[CallGSApi("BagRogue_FirstEnter")]
[CallGSApi("BagRogue_GetQuestAward")]
[CallGSApi("BagRogue_LevelMoppingUp")]
[CallGSApi("BagRogue_LevelSelectAward")]
[CallGSApi("BagRogue_NodeFinish")]
[CallGSApi("BagRogue_NodeWalk")]
[CallGSApi("BagRogue_ReforgeItem")]
[CallGSApi("BagRogue_RefreshStore")]
[CallGSApi("BagRogue_RemoveExternStorageItem")]
[CallGSApi("BagRogue_SaveItemToExternStorage")]
[CallGSApi("BagRogue_SaveTrialCard")]
[CallGSApi("BagRogue_SelectAdventure")]
[CallGSApi("BagRogue_SelectCraftItem")]
[CallGSApi("BagRogue_SelectExternStorageItem")]
[CallGSApi("BagRogue_SellItem")]
[CallGSApi("BagRogue_StoreBuyItem")]
[CallGSApi("BagRogue_UpgradeItem")]
[CallGSApi("BagRogue_LevelSettlement", Settlement = true)]
[CallGSApi("BagRogue_ExFightLog")]
internal sealed class BagRogueActions : OfflineActionHandler
{
    internal override string ResponseApi(string api) => api == "BagRogue_ExFightLog" ? "" : api;

    internal override async Task<(JsonNode Payload, NtfSyncPlayer? Sync)> Execute(
        PlayerInstance player, string api, JsonNode? args)
    {
        var game = new Backpack(player);
        var result = await game.Apply(api, args as JsonObject ?? []);
        return (result, game.Sync);
    }
}

internal sealed partial class Backpack(PlayerInstance player) : RoguePlayer(player, 142, 61)
{
    private const string Root = "dlc/bag_rogue/";
    private const uint Slot = 120;
    private const uint Bag = 31, Extern = 401, Relic = 501;
    private static JsonObject? Config(string name, uint id, string key = "ID") => Find(Root + name, id, key);
    private static readonly Lazy<ILookup<uint, JsonObject>> Maps = new(() => Rows(Root + "mapnode").ToLookup(r => r.U("Id")));
    private static readonly Lazy<ILookup<uint, JsonObject>> Adventures = new(() => Rows(Root + "adventure").ToLookup(r => r.U("GroupId")));
    private static readonly Lazy<ILookup<uint, JsonObject>> Levels = new(() => Rows(Root + "level").ToLookup(r => r.U("GroupId")));
    private JsonObject Activity => Config("timelist", Get(1), "Id") ?? Rows(Root + "timelist").Last();
    private uint Money => Activity["InitialCoin"].At(0).Num();
    private uint Key => Activity["KeyItem"].At(0).Num();
    private JsonObject nodes = [];
    private JsonObject equipped = [];
    private JsonObject? Node(uint id) => nodes["N" + id] as JsonObject;
    private JsonObject? Current => Node(Get(6));
    private JsonObject? CurrentConfig => Config("mapnode", Get(6), "NodeId");
    private JsonObject? Shop => Current.U("T") == 3 ? Config("store", CurrentConfig.U("StoreId"), "Id") : null;
    private sealed class Route
    {
        public List<uint> Branches { get; set; } = [];
        public uint? ActivityId { get; set; }
        public uint? RunNumber { get; set; }
        public uint? FightNode { get; set; }
        public uint Seed { get; set; }
        public uint Level { get; set; }
        public JsonObject? Result { get; set; }

    }
    private Route route = new();

    internal async Task<JsonNode> Apply(string api, JsonObject req)
    {
        switch (api)
        {
            case "BagRogue_CheckOpenAct":
                var act = Activity;
                Put(1, act.U("Id"));
                // BagRogue.lua explicitly accepts an offline replacement for the event window.
                return new JsonObject { ["bOpen"] = true, ["nId"] = Get(1), ["nStartTime"] = OfflineActivityState.StartUnix,
                    ["nEndTime"] = int.MaxValue };
            case "BagRogue_FirstEnter":
                var first = Get(8) == 0;
                Put(8, 1);
                return new JsonObject { ["bSet"] = first };
            case "BagRogue_SaveTrialCard":
                var cards = req["tbTrial"].List().Select(card => card.Num(uint.MaxValue)).ToArray();
                var valid = Activity["TrialID"].Ids();
                if (cards.Length != 3 || cards.Any(id => id > 0 && !valid.Contains(id))) return Error();
                for (uint i = 0; i < 3; i++) Put(9 + i, cards[i]);
                return new JsonObject();
            case "BagRogue_GetQuestAward":
                return await Claim(req["tbIdList"], Activity);
            case "BagRogue_ExFightLog":
                if (req["BagRogueLevel"] is not JsonArray log || log.Count == 0 || log.Count > 128) return Error();
                OfflineState.Write(Player, 121, log);
                return new JsonObject();
        }
        IndexGroup();
        nodes = Read(1) as JsonObject ?? [];
        equipped = Read(2) as JsonObject ?? [];
        route = OfflineState.Read<Route>(Player, Slot);
        if (api == "BagRogue_CheckNewMapNode") return Start();
        if (api is "BagRogue_RemoveExternStorageItem" or "BagRogue_SelectExternStorageItem") return Storage(api, req);
        if (Get(4) == 0 || route.ActivityId is { } actId && actId != Get(1) ||
            route.RunNumber is { } number && number != (Get(2) & 65535) ||
            Get(6) != 0 && (Current == null || CurrentConfig.U("Id") != Get(4))) return Error();
        if (api == "BagRogue_NodeFinish") return await Finish();
        if (api == "BagRogue_NodeWalk") return Walk(req.U("nNodeId"));
        if (api == "BagRogue_EquipBag") return Equip(req["tbList"], req["tbTalent"]);
        if (api == "BagRogue_UpgradeItem") return Upgrade(req);
        if (api == "BagRogue_SellItem") return Sell(req.U("nUniqueId"));
        if (Current == null || CurrentConfig == null) return Error();
        switch (api)
        {
            case "BagRogue_EnterLevel":
            case "BagRogue_LevelSettlement":
            case "BagRogue_LevelMoppingUp":
                return await Fight(api, req);
            case "BagRogue_SelectAdventure": return Adventure(req.U("nSelectIdx"));
            case "BagRogue_AwardRefresh":
            case "BagRogue_LevelSelectAward": return SelectReward(req.U("nSelectIdx"), api.EndsWith("Refresh"));
            case "BagRogue_SaveItemToExternStorage": return Storage(api, req);
            default: return Store(api, req);
        }
    }

    private JsonObject Start()
    {
        var activity = Activity;
        var maps = activity["MapID"].Ids();
        if (Get(4) != 0 || maps.Length == 0 || Count(Extern, 30) > activity.U("SaveVolume")) return Error();
        var map = maps[Random.Shared.Next(maps.Length)];
        if (!Maps.Value[map].Any()) return Error();
        var selected = Selected().ToArray();
        if (selected.Any(i => Item(Extern, i) == 0)) return Error();
        Put(1, activity.U("Id"));
        Put(2, Get(2) & 0xffff0000 | Math.Min(65535u, (Get(2) & 65535) + 1));
        route = new Route { ActivityId = Get(1), RunNumber = Get(2) & 65535 };
        Put(3, activity.U("BagVolume"));
        Put(5, 0);
        Put(13, activity.U("RefreshBattleReward"));
        Put(19, 0);
        SetCash(Money, activity["InitialCoin"].At(1).Num());
        if (Key != 0) SetCash(Key, activity["KeyItem"].At(1).Num());
        Save(3, new JsonArray());
        Save(2, equipped = []);
        foreach (var i in selected) AddItem(Item(Extern, i), Affixes(Extern, i));
        NewMap(map);
        return new JsonObject { ["nId"] = map };
    }

    private void NewMap(uint map)
    {
        Put(4, map);
        Put(6, 0);
        nodes = [];
        foreach (var cfg in Maps.Value[map])
        {
            var type = cfg.U("EventType");
            if (type == 4)
                type = Pick(cfg["RandomEventWeight"].List().OfType<JsonArray>(), a => a.At(2).Num()).At(0).Num();
            nodes["N" + cfg.U("NodeId")] = new JsonObject { ["T"] = type, ["C"] = 0 };
        }
        Save(1, nodes);
        OfflineState.Write(Player, Slot, route);
    }

    private JsonObject Walk(uint id)
    {
        var cfg = Config("mapnode", id, "NodeId");
        var node = Node(id);
        if (cfg == null || node == null || cfg.U("Id") != Get(4) || node.U("C") != 0 ||
            Get(7) > Activity.U("StockroomVolume") || Current?["CD"] != null) return Error();
        var pre = cfg["PreNode"].Ids();
        if (Get(6) == 0 ? pre.Length > 0 : Current.U("C") != 1 || !pre.Contains(Get(6))) return Error();
        var levels = Levels.Value[cfg.U("LevelGroup")].ToArray();
        switch (node.U("T"))
        {
            case 1:
                if (levels.Length == 0) return Error();
                node["D"] = new JsonArray(levels[Random.Shared.Next(levels.Length)].U("ID"));
                break;
            case 2:
                JsonArray choices = [];
                JsonObject affixes = [];
                foreach (var group in cfg["AdventureGroupId"].Ids())
                {
                    var choice = Pick(Adventures.Value[group], r => r.U("Weight"));
                    if (choice == null) return Error();
                    JsonArray option = new(choice.U("Id"));
                    if (choice.U("OptionType") is 1 or 6)
                    {
                        var range = choice.U("OptionType") == 1 ? choice["Option"] : choice["Option"].At(0);
                        var template = RandomItem(range.Ids());
                        if (template == 0) return Error();
                        option.Add(template);
                        affixes["J" + (choices.Count + 1)] = new JsonArray(Roll(template).Select(x => (JsonNode?)x).ToArray());
                    }
                    choices.Add(option);
                }
                node["D"] = choices;
                node["JA"] = affixes;
                break;
            case 3:
                if (Config("store", cfg.U("StoreId"), "Id") is not { } shop || !Offers(node, shop, false)) return Error();
                node["C"] = 1;
                break;
            case 5:
            case 6:
                var story = Rows(Root + "story").FirstOrDefault(r => r["Flag"].Ids().SequenceEqual(route.Branches));
                if (story == null) return Error();
                node["D"] = node.U("T") == 5 ? new JsonArray(story.U("Id")) :
                    new JsonArray(story.U("Id"), levels.FirstOrDefault().U("ID"));
                break;
            default: return Error();
        }
        Put(6, id);
        Put(14, 0);
        Put(17, 0);
        Put(18, 0);
        Save(1, nodes);
        return new JsonObject { ["nNodeId"] = id };
    }

    private JsonObject Adventure(uint idx)
    {
        var node = Current!;
        var cfg = CurrentConfig!;
        if (node.U("T") != 2 || node.U("C") != 0 || idx == 0 ||
            node["D"].At((int)idx - 1) is not JsonArray choice || Config("adventure", choice.At(0).Num(), "Id") is not { } option ||
            option.U("GroupId") != cfg["AdventureGroupId"].At((int)idx - 1).Num())
            return Error();
        uint number = option["Option"].At(0).Num();
        var type = option.U("OptionType");
        switch (type)
        {
            case 1:
            case 6:
                var item = choice.At(1).Num();
                var range = (type == 6 ? option["Option"].At(0) : option["Option"]).Ids();
                var quality = Config("jigsaw", item).U("Quality");
                if (range.Length == 0 || quality < range[0] || quality > range[^1] || Empty(Bag, 100) == 0) return Error();
                // uw_backpack_bag_iteminfo.OnClick: the second option field is the key price.
                var cost = option["Option"].At(1).Num();
                if (type == 6 && (cost == 0 || !Spend(Key, cost))) return Error();
                AddItem(item, GetOffer(node, idx));
                break;
            case 2: Credit(Money, number); break;
            case 3:
                uint cap = (uint)Rows(Root + "bagunlock").Length;
                var size = Get(3) + number;
                if (size > cap && Activity["VolumeTransform"].Ids() is [var coin, var price]) Credit(coin, (size - cap) * price);
                Put(3, Math.Min(size, cap));
                Progress(Activity, (t, _) => t == 245 ? Get(3) : 0, false);
                break;
            case 4:
                if (!Maps.Value[number].Any()) return Error();
                break;
            case 5: if (Key == 0) return Error(); Credit(Key, number); break;
            default: return Error();
        }
        node["A"] = option.U("Id");
        node["C"] = 1;
        if (option.U("BuffId") > 0)
        {
            var active = ActiveTeamBuffs(Get(4), Get(6), nodes);
            Progress(Activity, (t, _) => t == 246 ? (uint)active.Count : 0, false);
        }
        if (cfg["StoryBranch"].At((int)idx - 1).Num() is > 0 and var branch) route.Branches.Add(branch);
        if (type == 4)
        {
            Save(3, AwardRows(RouteRewards()));
            NewMap(number);
        }
        else
        {
            Save(1, nodes);
            OfflineState.Write(Player, Slot, route);
        }
        return new JsonObject { ["nSelectIdx"] = idx };
    }

    // BagRogue.GetAllTeamBuff derives remaining turns from the persisted node choices.
    // Entering an unfinished encounter does not use up the turn until that encounter ends.
    internal static Dictionary<uint, uint> ActiveTeamBuffs(uint map, uint current, JsonObject saved)
    {
        Dictionary<uint, uint> active = [];
        if (Config("mapnode", current, "NodeId") is not { } cfg || cfg.U("Id") != map ||
            saved["N" + current] is not JsonObject walk) return active;
        var line = (int)cfg.U("Line") - (walk.U("C") == 1 ? 0 : 1);
        foreach (var previous in Maps.Value[map])
        {
            var node = saved["N" + previous.U("NodeId")];
            if (node.U("T") != 2 || node.U("A") == 0) continue;
            var elapsed = line - (int)previous.U("Line");
            var buff = Config("adventure", node.U("A"), "Id").U("BuffId");
            var duration = Config("teambuff", buff).U("Duration");
            if (elapsed < 0 || elapsed >= duration) continue;
            active[buff] = Math.Max(active.GetValueOrDefault(buff), duration - (uint)elapsed);
        }
        return active;
    }

    private uint[][] RouteRewards() => Read(3).List().Select(x => x.Ids())
        .Concat(Maps.Value[Get(4)].Where(cfg => Node(cfg.U("NodeId")).U("C") == 1)
            .SelectMany(cfg => cfg["Reward"].List()).Select(r => r.Ids())).Where(r => r.Length >= 5)
        .GroupBy(r => (r[0], r[1], r[2], r[3]))
        .Select(g => new[] { g.Key.Item1, g.Key.Item2, g.Key.Item3, g.Key.Item4, (uint)g.Sum(a => (long)a[4]) }).ToArray();

    private async Task<JsonObject> Finish()
    {
        var rewards = RouteRewards();
        await Grant(rewards);
        foreach (var row in rewards)
            Progress(Activity, (t, p) => t == 3 && row.Take(4).SequenceEqual(p) ? row[4] : 0);
        if (Current.U("T") == 6 && Config("story", Current?["D"].At(0).Num() ?? 0, "Id") is { } story)
        {
            var ending = story.U("EndingType");
            Flag(15, ending);
            Put(2, (Get(2) & 65535) | Math.Min(65535, (Get(2) >> 16) + 1) << 16);
            Progress(Activity, (t, p) => t == 248 && p.FirstOrDefault() == ending ? 1u : 0);
        }
        foreach (var attr in Player.Data.Attrs.Where(a => a.Gid == 142 && a.Val != 0 &&
            a.Sid is 3 or 4 or 5 or 6 or 7 or 13 or 14 or 17 or 18 or >= 31 and <= 330 or >= 501 and <= 530))
            Put(attr.Sid, 0);
        Save(1, new JsonObject());
        Save(2, new JsonObject());
        Save(3, new JsonArray());
        OfflineState.Clear(Player, Slot);
        return new JsonObject { ["tbAward"] = AwardRows(rewards) };
    }
}
