using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Inventory;

[CallGSApi("ItemConsole_Decomposition")]
[CallGSApi("ItemConsole_Synthesis")]
[CallGSApi("Item_Exchange")]
[CallGSApi("Cash_Exchange")]
internal sealed class ItemConversion : OfflineActionHandler
{
    private sealed record Recipe(uint[] Input, uint[] Output, uint[] Cash, uint Max);

    private static readonly Lazy<Dictionary<(string, ulong), Recipe>> Recipes = new(BuildRecipes);

    private static Dictionary<(string, ulong), Recipe> BuildRecipes()
    {
        var recipes = new Dictionary<(string, ulong), Recipe>();
        foreach (var row in Rows("item/exchange"))
        {
            uint[] output = [Value(row, "G"), Value(row, "D"), Value(row, "P"), Value(row, "L"), 1];
            var price = Numbers(row["Cash"]);
            if (price.Length == 2 && price[0] != 0 && price[1] != 0)
                recipes[("Item_Exchange", GameResourceTemplateId.FromGdpl(output))] = new([], output, price, uint.MaxValue);
        }
        foreach (var make in new[] { false, true })
        {
            var api = make ? "ItemConsole_Synthesis" : "ItemConsole_Decomposition";
            foreach (var row in Rows(make ? "item/item_convert/synthesis" : "item/item_convert/decomposition"))
            {
                var gdpl = Numbers(row["GDPL"]);
                var other = Numbers(row[make ? "item_expend" : "item_reward"]);
                if (gdpl.Length != 4 || other.Length != 5 || other[4] == 0) continue;
                uint[] one = [..gdpl, 1];
                recipes[(api, GameResourceTemplateId.FromGdpl(gdpl))] =
                    new(make ? other : one, make ? one : other, Numbers(row["cash_expend"]), Value(row, "max_index"));
            }
        }
        return recipes;
    }

    internal override async Task<(JsonNode Payload, NtfSyncPlayer? Sync)> Execute(
        PlayerInstance player, string api, JsonNode? args)
    {
        if (args is not JsonObject p) return (Error(), null);
        if (api == "Cash_Exchange") return Cash(player, p);
        var exchange = api == "Item_Exchange";
        var gdpl = Numbers(p[exchange ? "tbGDPLN" : "gdpl"]);
        if (gdpl.Length != (exchange ? 5 : 4) || gdpl.Take(4).Any(n => n is 0 or > ushort.MaxValue) ||
            !Recipes.Value.TryGetValue((api, GameResourceTemplateId.FromGdpl(gdpl)), out var recipe))
            return (Error(), null);

        var count = exchange ? gdpl[4] : Value(p, "nNum");
        var price = recipe.Cash;
        var pay = recipe.Input;
        var result = recipe.Output;
        var outputId = GameResourceTemplateId.FromGdpl(result);
        if (count == 0 || count > recipe.Max || price.Length != 2 ||
            !GameData.SuppliesData.TryGetValue(outputId, out var supply)) return (Error(), null);
        var quantity = (ulong)count * result[4];
        var previous = player.InventoryManager.GetNormalItemByTemplateId(outputId)?.ItemCount ?? 0;
        if (quantity + previous > InventoryManager.GetSuppliesMaxCount(supply)) return (Error("tip.ItemMaxCount"), null);

        var amount = (ulong)price[1] * count;
        var source = pay.Length == 0 ? null : player.InventoryManager.GetNormalItemByTemplateId(GameResourceTemplateId.FromGdpl(pay));
        var need = pay.Length == 0 ? 0 : (ulong)pay[4] * count;
        var sync = new NtfSyncPlayer();
        if (need != 0 && (source == null || source.ItemCount < need || InventoryFlags.Protected(source)) ||
            amount > uint.MaxValue || (amount > 0 && (price[0] == 0 || !RewardGrant.TryConsumeCash(player, sync, price[0], (uint)amount))))
            return (Error("tip.material_not_enough"), null);

        if (source != null) RewardGrant.TryConsumeItem(player, sync, source, (uint)need);
        uint[] gift = [result[0], result[1], result[2], result[3], (uint)quantity];
        await RewardGrant.GrantAsync(player, sync, gift);
        return (new JsonObject { ["award"] = RewardGrant.ToAwardArray([gift]) }, sync);
    }

    internal static (JsonNode, NtfSyncPlayer?) Cash(PlayerInstance player, JsonObject p)
    {
        var target = Value(p, "nExhcangTarget");
        var cost = Value(p, "nCost");
        if (target is not (3 or 4) || Value(p, "nExhcangeCash") != 2 || cost == 0) return (Error(), null);
        var vigor = target == 4;
        var sid = vigor ? 1u : 2u;
        var purchased = player.Data.Attrs.FirstOrDefault(a => a.Gid == 70 && a.Sid == sid)?.Val ?? 0;
        var row = Rows(vigor ? "cash/vigor_exchange" : "cash/silver_exchange")
            .FirstOrDefault(r => Value(r, "Times") == purchased + 1);
        var amount = Value(row, vigor ? "Vigor" : "Silver");
        var current = vigor ? player.Data.Vigor :
            player.Data.Attrs.FirstOrDefault(a => a.Gid == RewardGrant.CashGroupId && a.Sid == 7)?.Val ?? 0;
        var sync = new NtfSyncPlayer();
        if (amount == 0 || amount > uint.MaxValue - current || cost != Value(row, "Cost") ||
            !RewardGrant.TryConsumeCash(player, sync, 2, cost)) return (Error("tip.exchange_invaild"), null);

        RewardGrant.GrantCash(player, sync, target, amount);
        var counter = RewardGrant.GetOrCreateAttr(player, 70, sid);
        counter.Val++;
        RewardGrant.SyncAttr(player, sync, counter);
        return (new JsonObject { ["nCashType"] = target, ["nCount"] = amount }, sync);
    }
}
