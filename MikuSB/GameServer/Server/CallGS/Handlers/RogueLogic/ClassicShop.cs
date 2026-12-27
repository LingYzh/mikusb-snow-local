using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Rogue;
using static MikuSB.GameServer.Game.Rogue.RogueData;

namespace MikuSB.GameServer.Server.CallGS.Handlers.RogueLogic;

internal sealed partial class ClassicRun
{
    private void CreateShop(JsonObject node)
    {
        var shop = Rows(Root + "shop").FirstOrDefault(r => r.U("Periods") == Activity.U("ShopID") &&
            r.U("ID") == node.U("ShopID"));
        if (shop == null) return;
        var bought = Read(11).Ids().ToHashSet();
        JsonArray goods = [];
        for (var n = 1; n <= 6; n++)
        {
            if (shop["Goods" + n] is not JsonObject choices) continue;
            var candidates = choices.Select(kv => new { Id = uint.Parse(kv.Key), Weight = kv.Value.Num() })
                .Where(c => !bought.Contains(c.Id) || Config("goods", c.Id).U("Only") == 0);
            var option = Pick(candidates, c => c.Weight);
            if (option == null) continue;
            goods.Add(new JsonObject { ["nGoodsID"] = option.Id, ["nBuyState"] = 0 });
        }
        var stock = Read(10) as JsonObject ?? [];
        stock[Current.ToString()] = goods;
        Save(10, stock);
        SaveString(9998, Current.ToString());
    }

    private JsonNode Shop(string api, JsonObject current, JsonObject req)
    {
        uint Price(string key, string counter)
        {
            var list = Activity[key].Ids();
            return list.Length > 0 ? list[Math.Min((uint)list.Length - 1, info.U(counter))] : uint.MaxValue;
        }
        uint Discount(uint price) => (uint)((ulong)info.U("nGoodsPriceBuff", 100) * price / 100);
        switch (api)
        {
            case "RogueLogic_VisitShop":
                if (Str(9998) != Current.ToString()) CreateShop(current);
                return new JsonObject();
            case "RogueLogic_RefreshShopGoods":
                if (!Spend(Money, Price("Refresh", "nRefreshTimes"))) return Error();
                info["nRefreshTimes"] = info.U("nRefreshTimes") + 1;
                Save(1, info);
                CreateShop(current);
                return new JsonObject();
            case "RogueLogic_ReviveRole":
                if (req["sRoleKey"] is not JsonValue value || !value.TryGetValue<string>(out var key) ||
                    roles[key] is not JsonObject dead || dead.U("nIsDead") != 1 ||
                    !Spend(Money, Discount(Price("Price", "nReviveTimes")))) return Error();
                info["nReviveTimes"] = info.U("nReviveTimes") + 1;
                dead["nIsDead"] = 0;
                dead["nCurHP"] = 100;
                Save(1, info);
                Save(3, roles);
                return new JsonObject();
            case "RogueLogic_FinishNode":
                if (req.U("nType") != 3) return Error();
                if (req["nGoodsID"] == null)
                {
                    Complete(current);
                    SaveString(9998, "0");
                    return new JsonArray();
                }
                var id = req.U("nGoodsID");
                var stock = Read(10) as JsonObject ?? [];
                var goods = stock[Current.ToString()].List();
                var row = goods.OfType<JsonObject>().FirstOrDefault(r => r.U("nGoodsID") == id);
                var purchases = Read(11).List();
                if (row == null || row.U("nBuyState") != 0 || Config("goods", id) is not { } item ||
                    item.U("Only") == 1 && purchases.Ids().Contains(id) ||
                    item.U("Type") == 4 && info.U("nAvaActTimes") >= info.U("nUpperActTimes") ||
                    !Spend(Money, Discount(item.U("Price")))) return Error();
                switch (item.U("Type"))
                {
                    case 1: Progress(Activity, (type, _) => type == 88 ? 1u : 0); break;
                    case 2: info["nGoodsPriceBuff"] = item.U("Percent"); break;
                    case 3:
                        var trial = item.U("TrialID");
                        roles[trial + "_T"] = Role(trial, true);
                        Save(3, roles);
                        break;
                    case 4: info["nAvaActTimes"] = info.U("nAvaActTimes") + 1; break;
                }
                row["nBuyState"] = 1;
                purchases.Add(id);
                Save(1, info);
                Save(10, stock);
                Save(11, purchases);
                Progress(Activity, (t, _) => t == 95 ? 1u : 0);
                return new JsonArray();
            default: return Error();
        }
    }
}
