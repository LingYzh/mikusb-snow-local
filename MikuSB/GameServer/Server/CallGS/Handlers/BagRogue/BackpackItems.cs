using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Rogue;
using static MikuSB.GameServer.Game.Rogue.RogueData;

namespace MikuSB.GameServer.Server.CallGS.Handlers.BagRogue;

internal sealed partial class Backpack
{
    private static readonly Lazy<Dictionary<uint, uint>> MaxTalentLevel = new(() =>
        Rows(Root + "talent").GroupBy(r => r.U("TalentType")).ToDictionary(g => g.Key, g => g.Max(r => r.U("Level"))));
    private static readonly Lazy<ILookup<uint, JsonObject>> AffixGroups = new(() =>
        Rows(Root + "affixgroup").ToLookup(r => r.U("GroupID")));
    private static uint SlotOf(uint start, uint id) => start + (id - 1) * 3;
    private uint Item(uint start, uint id)
    {
        if (id == 0 || id > (start == Bag ? 100 : start == Extern ? 30 : 3)) return 0;
        var value = Get(SlotOf(start, id));
        return value >> 16 == id ? value & 65535 : 0;
    }
    private uint[] Affixes(uint start, uint id)
    {
        var slot = SlotOf(start, id);
        uint a = Get(slot + 1), b = Get(slot + 2);
        return [a >> 16, a & 65535, b >> 16, b & 65535];
    }
    private void WriteItem(uint start, uint id, uint template, uint[] suffixes)
    {
        var slot = SlotOf(start, id);
        Put(slot, template == 0 ? 0 : id << 16 | template);
        Put(slot + 1, suffixes.ElementAtOrDefault(0) << 16 | suffixes.ElementAtOrDefault(1));
        Put(slot + 2, suffixes.ElementAtOrDefault(2) << 16 | suffixes.ElementAtOrDefault(3));
        if (start != Bag) return;
        if (template == 0 && equipped.Remove("A" + id)) Save(2, equipped);
        if (template > 0) Put(5, Math.Max(Get(5), id));
        Stock();
    }

    private void Stock() => Put(7, (uint)Math.Max(0, Count(Bag, 100) - equipped.Count));
    private int Count(uint start, int max) => Enumerable.Range(1, max).Count(i => Item(start, (uint)i) != 0);
    private uint Empty(uint start, int max) => (uint)Enumerable.Range(1, max).FirstOrDefault(i => Item(start, (uint)i) == 0);
    private uint AddItem(uint template, uint[] affixes)
    {
        var uid = Empty(Bag, 100);
        var cfg = Config("jigsaw", template);
        if (uid == 0 || cfg == null) return 0;
        WriteItem(Bag, uid, template, affixes);
        Discover(cfg);
        return uid;
    }
    private void Discover(JsonObject cfg)
    {
        var id = cfg.U("RikiId");
        if (!Has(21 + id / 30, id % 30))
        {
            Flag(21 + id / 30, id % 30);
            Progress(Activity, (t, _) => t == 250 ? 1u : 0);
        }
        Progress(Activity, (t, p) => t == 244 && p.FirstOrDefault() == cfg.U("Quality") ? 1u : 0);
    }

    private static uint RandomItem(uint[] range, HashSet<uint>? except = null)
    {
        if (range.Length == 0) return 0;
        var rows = Rows(Root + "jigsaw").Where(r => r.U("Quality") >= range[0] && r.U("Quality") <= range[^1] &&
            except?.Contains(r.U("ID")) != true);
        return Pick(rows, r => r.U("Weight")).U("ID");
    }
    private static uint[] Roll(uint template, int? fixedCount = null)
    {
        if (Config("jigsaw", template)?["AffixRule"] is not JsonObject rules) return [];
        List<uint> result = [];
        foreach (var (key, value) in rules)
        {
            if (!uint.TryParse(key, out var group) || value.Ids() is not [var min, var max]) continue;
            var count = fixedCount ?? Random.Shared.Next((int)min, (int)max + 1);
            for (var i = 0; i < count && result.Count < 4; i++)
            {
                var row = Pick(AffixGroups.Value[group], r => r.U("Weight"));
                if (row != null) result.Add(row.U("AffixID"));
            }
        }
        return [.. result];
    }

    private static uint[] GetOffer(JsonObject node, uint index, bool craft = false) =>
        (node[craft ? "CJA" : "JA"] as JsonObject)?["J" + index].Ids() ?? [];
    private static bool Choices(JsonObject node, JsonArray items, uint count, uint[] range, bool craft = false)
    {
        JsonObject affixes = [];
        HashSet<uint> used = [];
        for (uint i = 1; i <= count; i++)
        {
            var template = RandomItem(range, used);
            if (template == 0) return false;
            used.Add(template);
            items.Add(template);
            affixes["J" + i] = new JsonArray(Roll(template).Select(x => (JsonNode?)x).ToArray());
        }
        node[craft ? "CJA" : "JA"] = affixes;
        return items.Count > 0;
    }

    private JsonObject Sell(uint id)
    {
        var row = Config("jigsaw", Item(Bag, id));
        if (row == null || Money == 0) return Error();
        WriteItem(Bag, id, 0, []);
        Credit(Money, row.U("DiscardPrice"));
        return new JsonObject { ["nUniqueId"] = id };
    }
    private JsonObject Upgrade(JsonObject req)
    {
        uint a = req.U("nUniqueA"), b = req.U("nUniqueB");
        var template = Item(Bag, a);
        var cfg = Config("jigsaw", template);
        if (a == b || cfg == null || Item(Bag, b) != template || cfg.U("Quality") >= 5 ||
            Config("jigsaw", template + 1) is not { } next || next.U("SubID") != cfg.U("SubID")) return Error();
        WriteItem(Bag, b, 0, []);
        WriteItem(Bag, a, template + 1, Roll(template + 1));
        Discover(next);
        Progress(Activity, (t, _) => t == 243 ? 1u : 0);
        return new JsonObject { ["nUniqueA"] = a, ["nUniqueB"] = b };
    }

    private JsonObject Equip(JsonNode? change, JsonNode? talentIds)
    {
        if (change is not JsonArray { Count: > 0 and <= 100 } changes) return Error();
        foreach (var delta in changes)
        {
            var uid = delta.At(0).Num();
            if (Item(Bag, uid) == 0) return Error();
            if (delta.At(1).Yes()) equipped.Remove("A" + uid);
            else
            {
                var pos = delta.At(2).Num();
                var dir = delta.At(3).Num(4);
                if (pos is 0 or > 72 || dir > 3) return Error();
                equipped["A" + uid] = new JsonArray(pos, dir);
            }
        }
        HashSet<uint> taken = [];
        foreach (var (key, value) in equipped)
        {
            if (key.Length < 2 || !uint.TryParse(key.AsSpan(1), out var uid) || value.Ids() is not [var pos, var dir] ||
                pos is 0 or > 72 || dir > 3) return Error();
            var shapeId = Config("jigsaw", Item(Bag, uid)).U("Occupy");
            if (Config("occupy", shapeId)?["OccupyParameter"] is not JsonArray shape) return Error();
            // Client marks the first occupied cell on row one as the pivot before rotating.
            var anchor = Array.FindIndex(shape.At(0).Ids(), v => v > 0);
            if (anchor < 0) return Error();
            for (var y = 0; y < shape.Count; y++)
            for (var x = 0; x < shape[y].List().Count; x++)
            {
                if (shape[y].At(x).Num() == 0) continue;
                (int dx, int dy) = (x - anchor, y);
                for (var i = 0; i < dir; i++) (dx, dy) = (-dy, dx);
                var col = (int)(pos - 1) % 9 + dx;
                var row = (int)(pos - 1) / 9 + dy;
                if (col is < 0 or > 8 || row is < 0 or > 7) return Error();
                var cell = (uint)(row * 9 + col + 1);
                if (!taken.Add(cell) || Config("bagunlock", cell).U("UnlockOrder", 73) > Get(3)) return Error();
            }
        }
        if (talentIds is JsonArray { Count: > 0 } talents)
        {
            var active = talents.Select(x => Config("talent", x.Num())).OfType<JsonObject>().ToArray();
            var types = active.Select(r => r.U("TalentType")).ToHashSet();
            if (active.Length != talents.Count || active.Length != types.Count) return Error();
            var available = equipped.Select(x => uint.Parse(x.Key.AsSpan(1)))
                .Select(uid => Config("jigsaw", Item(Bag, uid))?["TalentNum"]).OfType<JsonObject>()
                .SelectMany(o => o.Select(kv => uint.Parse(kv.Key))).ToHashSet();
            if (!types.IsSubsetOf(available)) return Error();
            var maxed = active.Count(r => r.U("Level") == MaxTalentLevel.Value.GetValueOrDefault(r.U("TalentType")));
            Progress(Activity, (t, _) => t switch { 249 => (uint)maxed, 251 => (uint)active.Length, _ => 0 }, false);
        }
        Save(2, equipped);
        Stock();
        return new JsonObject();
    }

    private IEnumerable<uint> Selected()
    {
        var value = Get(16);
        for (var i = 0; i < 5; i++, value >>= 6)
            if ((value & 63) is > 0 and <= 30) yield return value & 63;
    }

    private JsonObject Storage(string api, JsonObject req)
    {
        var id = req.U("nUniqueId", uint.MaxValue);
        if (api.EndsWith("SaveItemToExternStorage"))
        {
            if (Current.U("T") != 6 || Get(6) != req.U("nNodeId") || Current.U("S") > 0) return Error();
            JsonObject result = [];
            if (id != 0)
            {
                var template = Item(Bag, id);
                var dest = Empty(Extern, 30);
                if (template == 0 || dest == 0) return Error();
                WriteItem(Extern, dest, template, Affixes(Bag, id));
                Put(19, template);
                result["tbExternItem"] = new JsonArray(dest, template);
            }
            Current!["S"] = 1;
            Save(1, nodes);
            return result;
        }
        if (Get(4) != 0) return Error();
        uint[] selected;
        if (api.EndsWith("RemoveExternStorageItem"))
        {
            if (Item(Extern, id) == 0) return Error();
            WriteItem(Extern, id, 0, []);
            selected = Selected().Where(i => i != id).ToArray();
        }
        else
        {
            if (req["tbUniqueId"] is not JsonArray) return Error();
            selected = req["tbUniqueId"].Ids();
            if (selected.Length > Math.Min(5, Activity.U("MaxInitialJigsawCount")) ||
                selected.Distinct().Count() != selected.Length || selected.Any(i => Item(Extern, i) == 0)) return Error();
        }
        uint packed = 0;
        for (var i = 0; i < selected.Length; i++) packed |= selected[i] << (6 * i);
        Put(16, packed);
        return new JsonObject { ["nUniqueId"] = id == uint.MaxValue ? 0 : id };
    }
}
