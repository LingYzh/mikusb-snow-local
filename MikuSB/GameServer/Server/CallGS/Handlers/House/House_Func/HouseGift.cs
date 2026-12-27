using MikuSB.Data;
using MikuSB.GameServer.Game.House;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.House;

[HouseFunc("GiveGiftToArea")]
[HouseFunc("GiftExchange")]
[HouseFunc("BuyGift")]
[HouseFunc("ExchangeGift")]
[HouseFunc("GiveGift")]
public class GiveGiftToArea : IHouseFuncHandler
{
    public async Task Handle(Connection connection, string param)
    {
        if (HouseJson.ParseObject(param) is not { } request)
            return;
        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        var reply = await Process(player, request, sync);
        if (sync.Items.Count > 0)
            RewardGrant.Save(player);
        await CallGSRouter.SendScript(connection, "House_Request", reply, sync);
    }

    internal static async Task<string> Process(PlayerInstance player, JsonObject request, NtfSyncPlayer sync)
    {
        var name = request["FuncName"]?.GetValue<string>() ?? "";
        var house = new OfflineHouse(player, sync);
        if (name is "GiveGiftToArea" or "GiveGift")
        {
            var area = HouseJson.UInt(request["AreaId"], uint.MaxValue);
            var received = house.Give(area, ParseGifts(request["tbGDPLN"]));
            if (received.Count == 0)
                return HouseRequestScript.Reply(name, false, new JsonObject { ["AddFurList"] = new JsonArray() });
            var list = new JsonArray();
            foreach (var furniture in received)
                list.Add(furniture);
            var response = new JsonObject { ["AreaId"] = area, ["GiftId"] = received[0], ["AddFurList"] = list };
            if (area is > 0 and <= 50)
                response["GirlId"] = area;
            HouseRequestScript.AddFavorFields(response, house);
            return HouseRequestScript.Reply(name, true, response);
        }

        var id = HouseJson.UInt(request["GiftId"] ?? request["nGiftId"] ?? request["nGiftID"] ?? request["nId"]);
        var offer = request.ContainsKey("Index")
            ? GameData.GiftExchangeByIndex.GetValueOrDefault(HouseJson.UInt(request["Index"]))
            : GameData.GiftExchangeData.GetValueOrDefault(id);
        var gold = request["UseGold"] is JsonValue value && value.TryGetValue<bool>(out var flag)
            ? flag : HouseJson.UInt(request["UseGold"]) == 1;
        var award = await house.Exchange(offer, gold, DateTimeOffset.UtcNow);
        return HouseRequestScript.Reply(name, award.Length > 0, new JsonObject
        {
            ["Index"] = offer?.Index ?? 0, ["GiftId"] = offer?.GiftId ?? 0,
            ["Award"] = RewardGrant.ToAwardArray(award.Length > 0 ? [award] : [])
        });
    }

    private static List<uint[]> ParseGifts(JsonNode? input)
    {
        if (input is not JsonArray { Count: > 0 } rows)
            return [];
        if (rows[0] is not JsonArray)
            return [ParseItem(rows)];
        var items = new List<uint[]>();
        foreach (var node in rows)
        {
            if (node is not JsonArray row)
                return [];
            items.Add(ParseItem(row));
        }
        return items;

        static uint[] ParseItem(JsonArray row) => row.Count != 5 ? [] :
            row.Select(field => HouseJson.UInt(field, uint.MaxValue)).ToArray();
    }
}
