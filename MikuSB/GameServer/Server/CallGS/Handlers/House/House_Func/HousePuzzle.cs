using System.Text.Json.Nodes;
using MikuSB.Database;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.House;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.House;

[HouseFunc("CollectDrop")]
[HouseFunc("QuickCollectDrop")]
[HouseFunc("SavePuzzleMapState")]
[HouseFunc("GetPuzzleMapReward")]
[HouseFunc("FreeRefreshMap")]
[HouseFunc("BuyRefreshMapTimes")]
[HouseFunc("GiveClipToFriend")]
[HouseFunc("SetWishClipId")]
[HouseFunc("GetSendClipReward")]
[HouseFunc("ExchangeClip")]
[HouseFunc("GetClipsFromFriend")]
public sealed class HousePuzzle : IHouseFuncHandler
{
    public async Task Handle(Connection connection, string param)
    {
        if (HouseJson.ParseObject(param) is not { } request)
            return;
        var sync = new NtfSyncPlayer();
        var reply = await Process(connection.Player!, request, sync, OfflineActivityState.SignDayNow());
        await CallGSRouter.SendScript(connection, "House_Request", reply, sync);
    }

    internal static async Task<string> Process(PlayerInstance player, JsonObject request, NtfSyncPlayer sync, uint today)
    {
        var name = request["FuncName"]!.GetValue<string>();
        var house = new OfflineHouse(player, sync);
        house.RefreshPuzzle(today);
        var response = new JsonObject();
        var ok = false;
        switch (name)
        {
            case "CollectDrop":
                var position = HouseJson.UInt(request["PosId"]);
                var drop = house.CollectClips([position]);
                if (drop.Count != 0)
                {
                    response["PosId"] = position;
                    response["ClipId"] = drop[0].Clip;
                    ok = true;
                }
                break;
            case "QuickCollectDrop":
                if (request["tbPosIdList"] is not JsonArray { Count: > 0 and <= 28 } positions)
                    break;
                var all = house.CollectClips(positions.Select(p => HouseJson.UInt(p)));
                var cleared = new JsonArray();
                var received = new JsonArray();
                foreach (var entry in all)
                    cleared.Add(entry.Position);
                foreach (var group in all.GroupBy(item => item.Clip))
                    received.Add(new JsonArray(group.Key, group.Count()));
                response["tbClearList"] = cleared;
                response["tbRetClip"] = received;
                ok = all.Count > 0;
                break;
            case "FreeRefreshMap":
                ok = house.RedrawPuzzle();
                break;
            case "BuyRefreshMapTimes":
                ok = house.BuyPuzzleMap();
                break;
            case "SavePuzzleMapState":
            case "GetPuzzleMapReward":
                if (Parse(request["MapState"]) is not { } pieces)
                    break;
                if (name == "SavePuzzleMapState")
                    ok = house.SaveLayout(pieces);
                else
                {
                    var items = await house.CompletePuzzle(pieces);
                    response["tbReward"] = RewardGrant.ToAwardArray(items);
                    ok = items.Count > 0;
                }
                break;
            case "ExchangeClip":
                if (request["tbIndex"] is JsonArray { Count: > 0 and <= 30 } entries &&
                    entries.All(item => item is JsonObject))
                {
                    var give = house.ExchangeClips(entries.Select(item =>
                        (HouseJson.UInt(item!["ClipId"]), HouseJson.UInt(item["Num"]))).ToArray());
                    response["GiveNum"] = give;
                    ok = give > 0;
                }
                break;
            case "GetClipsFromFriend":
                if (request["tbIndex"] is JsonArray { Count: > 0 and <= 201 } indices &&
                    house.ReceiveClips(indices.Select(item => HouseJson.UInt(item)), today) is { Count: > 0 } clips)
                {
                    var rows = new JsonArray();
                    foreach (var group in clips.GroupBy(clip => clip))
                        rows.Add(new JsonObject { ["ClipId"] = group.Key, ["Num"] = group.Count() });
                    response["tbPiece"] = rows;
                    ok = true;
                }
                break;
            case "GiveClipToFriend":
                var gift = house.SendClip(HouseJson.UInt(request["FriendId"]), HouseJson.UInt(request["ClipId"]), today);
                response["HasReward"] = gift.Rewarded;
                if (gift.Bonus != 0)
                    response["WishClipReward"] = gift.Bonus;
                ok = gift.Sent;
                break;
            case "SetWishClipId":
                ok = house.SetWish(HouseJson.UInt(request["WishClipId"]));
                break;
            case "GetSendClipReward":
                var id = house.ClaimSentClips(HouseJson.UInt(request["Index"]));
                response["ClipId"] = id;
                ok = id != 0;
                break;
        }
        if (house.Changed)
            DatabaseHelper.SaveDatabaseType(player.Data);
        if (house.Delivery is { } delivered && Listener.GetActiveConnection(delivered.Target)?.Player is { } peer)
            await peer.SendPacket(CmdIds.NtfSyncAttr, new NtfSyncPlayer { Pieces = { delivered.Piece } });

        return HouseRequestScript.Reply(name, ok, response);
    }

    private static OfflineHouse.Placement[]? Parse(JsonNode? layout)
    {
        if (layout is not JsonArray { Count: <= 64 } and not JsonObject { Count: <= 64 })
            return null;
        var entries = layout is JsonArray array ? array.AsEnumerable() : layout.AsObject().Select(kv => kv.Value);
        var pieces = new List<OfflineHouse.Placement>();
        foreach (var element in entries)
        {
            if (element is not JsonObject row)
                return null;
            pieces.Add(new OfflineHouse.Placement(HouseJson.UInt(row["Pos"], uint.MaxValue),
                HouseJson.UInt(row["ClipId"]), HouseJson.UInt(row["RotId"])));
        }
        return pieces.ToArray();
    }
}
