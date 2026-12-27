using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Rogue;
using static MikuSB.GameServer.Game.Rogue.RogueData;

namespace MikuSB.GameServer.Server.CallGS.Handlers.BagRogue;

internal sealed partial class Backpack
{
    private static bool Offers(JsonObject node, JsonObject store, bool refresh)
    {
        JsonArray items = [];
        if (!Choices(node, items, store.U("Column"), store["JigsawGroup"].Ids())) return false;
        node["D"] = items;
        node["S"] = 0;
        if (refresh) node["R"] = node.U("R") + 1;
        return true;
    }

    private JsonObject Store(string api, JsonObject req)
    {
        if (Shop is not { } shop || Current is not { } node) return Error();
        uint uid = 0;
        switch (api)
        {
            case "BagRogue_StoreBuyItem":
                var i = req.U("nSelectIdx");
                if (i is 0 or > 30 || (node.U("S") & 1u << (int)i) != 0 || Empty(Bag, 100) == 0) return Error();
                var template = node["D"].At((int)i - 1).Num();
                if (Config("jigsaw", template) is not { } item || item.U("Price") == 0 ||
                    !Spend(Money, item.U("Price"))) return Error();
                uid = AddItem(template, GetOffer(node, i));
                node["S"] = node.U("S") | 1u << (int)i;
                break;
            case "BagRogue_RefreshStore":
                var costs = shop["RefreshCost"].Ids();
                if (costs.Length == 0) return Error();
                var price = costs[Math.Min(node.U("R"), (uint)costs.Length - 1)];
                if (Cash(Money) < price || !Offers(node, shop, true) || !Spend(Money, price)) return Error();
                break;
            case "BagRogue_DoCraftItem":
                uint a = req.U("nUniqueIdA"), b = req.U("nUniqueIdB");
                if (a == b || node["CD"] != null || shop.U("OpenCrafting") != 1 ||
                    Get(17) >= shop.U("CraftingCount") || Config("jigsaw", Item(Bag, a)) is not { } left ||
                    Config("jigsaw", Item(Bag, b)) is not { } right) return Error();
                var low = Math.Min(left.U("Quality"), right.U("Quality"));
                var high = Math.Max(left.U("Quality"), right.U("Quality"));
                JsonArray options = [];
                // ui.TxtBackPackBuildTips7/8: equal grades promote, otherwise keep the higher grade.
                var output = low == high ? Math.Min(5, high + 1) : high;
                if (!Choices(node, options, 3, [output], true)
                    || !Spend(Money, shop.U("CraftingCost"))) return Error();
                node["CD"] = options;
                WriteItem(Bag, a, 0, []);
                WriteItem(Bag, b, 0, []);
                Add(17);
                Progress(Activity, (t, _) => t == 289 ? 1u : 0);
                break;
            case "BagRogue_SelectCraftItem":
                var index = req.U("nIndex");
                if (index is 0 or > 3 || (uid = AddItem(node["CD"].At((int)index - 1).Num(), GetOffer(node, index, true))) == 0)
                    return Error();
                node.Remove("CD");
                node.Remove("CJA");
                break;
            case "BagRogue_ReforgeItem":
                uid = req.U("nUniqueId");
                var id = Item(Bag, uid);
                var quality = Config("jigsaw", id).U("Quality");
                var cost = shop["ReforgeCost"].At((int)quality - 1).Num();
                var selected = req["tbAffixIdx"].Ids();
                if (shop.U("OpenReforge") != 1 || Get(18) >= shop.U("ReforgeCount") || quality == 0 || cost == 0 ||
                    selected.Length is 0 or > 4 || selected.Distinct().Count() != selected.Length) return Error();
                var attrs = Affixes(Bag, uid);
                if (selected.Any(n => n is 0 or > 4 || attrs[n - 1] == 0)) return Error();
                var rolled = Roll(id, selected.Length);
                if (rolled.Length != selected.Length || !Spend(Money, cost)) return Error();
                for (var n = 0; n < selected.Length; n++) attrs[selected[n] - 1] = rolled[n];
                WriteItem(Bag, uid, id, attrs);
                Add(18);
                Progress(Activity, (t, _) => t == 288 ? 1u : 0);
                break;
            default: return Error();
        }
        Save(1, nodes);
        return new JsonObject { ["nUniqueId"] = uid };
    }
}
