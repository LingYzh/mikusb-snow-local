using MikuSB.Data;
using MikuSB.Database;
using MikuSB.Database.Inventory;
using MikuSB.GameServer.Game.Festival;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Fishing;

[CallGSApi("FishingServer_ConvertFood")]
public sealed class FishingServer_ConvertFood : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var sync = new NtfSyncPlayer();
        var result = await Convert(new FestivalPlayer(connection.Player!, sync), ScriptRequest.Parse(param) ?? new());
        await CallGSRouter.SendScript(connection, "FishingServer_ConvertFood", result.ToJsonString(), sync);
    }

    private static async Task<JsonObject> Convert(FestivalPlayer p, JsonObject req)
    {
        // umg_fish_cook limits both repeated clicks and the "max" button to 999.
        var id = ScriptRequest.UInt(req["nFoodID"]);
        var count = ScriptRequest.UInt(req["nNum"]);
        if (count is 0 or > 999 || !GameData.FishingFoodData.TryGetValue(id, out var food) ||
            food.FoodType is < 1 or > 3 || food.FishingLevel > FishingActions.Level(p))
            return FestivalData.Error("sError");

        var inventory = p.Player.InventoryManager.InventoryData;
        var materials = new Dictionary<BaseGameItemInfo, uint>();
        foreach (var cost in food.NeedItem)
        {
            if (cost.Count != 5 || cost[4] == 0) return FestivalData.Error("sError");
            var template = GameResourceTemplateId.FromGdpl(cost);
            var item = inventory.Items.Values.FirstOrDefault(x => x.TemplateId == template);
            var needed = (ulong)cost[4] * count;
            if (item == null || needed + materials.GetValueOrDefault(item) > item.ItemCount)
                return LackMaterials();
            materials[item] = materials.GetValueOrDefault(item) + (uint)needed;
        }
        if (materials.Count == 0) return FestivalData.Error("sError");

        var cash = food.BaitNum;
        if (cash.Count > 0 && (cash.Count != 2 || p.Get(1, cash[0] * 2 + 1) < (ulong)cash[1] * count))
            return LackMaterials();

        var output = food.CreateItems;
        uint sid = 0, expires = 0;
        if (food.FoodType == 2)
        {
            // All bait recipes yield auto-use cashboxes. Both the fishing UI and
            // BeginFishing spend the currency in Param1, never a backpack item.
            if (output.Count != 5 || !GameData.OtherItemData.TryGetValue(GameResourceTemplateId.FromGdpl(output), out var box)
                || box is not { UseMode: 1, LuaType: "cashbox", Param1: > 0 } ||
                (ulong)output[4] * count > (uint.MaxValue - p.Get(1, box.Param1 * 2 + 1)) / Math.Max(1u, box.Param2))
                return FestivalData.Error("sError");
            output[4] *= count;
        }
        else
        {
            sid = 30000 + id * 10 + (food.FoodType == 1 ? 1u : 2u);
            var start = Math.Max(p.Get(32, sid), (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            if (food.EffectTime == 0 || (ulong)food.EffectTime * count > uint.MaxValue - start)
                return FestivalData.Error("sError");
            expires = start + food.EffectTime * count;
        }

        foreach (var (item, amount) in materials)
            RewardGrant.TryConsumeItem(p.Player, p.Sync, item, amount);
        if (cash.Count == 2)
            RewardGrant.TryConsumeCash(p.Player, p.Sync, cash[0], cash[1] * count);

        var result = new JsonObject { ["nFoodID"] = id };
        if (food.FoodType == 2) result["tbBait"] = await p.Give([output.ToArray()]);
        else p.Set(32, sid, expires);
        DatabaseHelper.SaveDatabaseType(inventory);
        DatabaseHelper.SaveDatabaseType(p.Player.Data);
        return result;
    }

    private static JsonObject LackMaterials() => new() { ["sError"] = "tip.girlcard_cmd_err" };
}
