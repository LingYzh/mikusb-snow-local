using MikuSB.Database;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.House;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.House;

[HouseFunc("GirlRegister")]
[HouseFunc("SetBedroomGirlId")]
[HouseFunc("GirlRoomChange")]
[HouseFunc("GirlLeaveRoom")]
[HouseFunc("ExchangeRoomGirl")]
[HouseFunc("DoDailyTalk")]
public class HouseBedroom : IHouseFuncHandler
{
    public async Task Handle(Connection connection, string param)
    {
        if (HouseJson.ParseObject(param) is not { } request)
            return;
        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        var reply = Process(player, request, sync);
        if (sync.Custom.Count != 0)
            DatabaseHelper.SaveDatabaseType(player.Data);
        await CallGSRouter.SendScript(connection, "House_Request", reply, sync);
    }

    internal static string Process(PlayerInstance player, JsonObject request, NtfSyncPlayer sync)
    {
        var name = request["FuncName"]?.GetValue<string>() ?? "";
        var girl = HouseJson.UInt(request["GirlId"]);
        var house = new OfflineHouse(player, sync);
        var today = OfflineActivityState.SignDayNow();
        var room = HouseJson.UInt(request["RoomId"]);
        var bedroom = HouseJson.UInt(request["BedroomId"]);
        var old = house.Room(girl);
        if (name == "DoDailyTalk")
        {
            var story = house.DoDailyTalk(girl, today);
            var response = new JsonObject { ["GirlId"] = girl, ["EventId"] = story };
            HouseRequestScript.AddFavorFields(response, house);
            return HouseRequestScript.Reply(name, story != 0, response);
        }

        var ok = name switch
        {
            "GirlRegister" => house.Register(girl, HouseJson.UInt(request["FloorId"])),
            "SetBedroomGirlId" => house.Move(girl, bedroom),
            "GirlRoomChange" => house.Move(girl, room),
            "GirlLeaveRoom" => house.Leave(girl, bedroom),
            "ExchangeRoomGirl" => house.Swap(HouseJson.UInt(request["RoomId1"]), HouseJson.UInt(request["RoomId2"])),
            _ => false
        };
        if (ok)
        {
            house.RecordProgress();
            house.RefreshEvent(today);
        }
        if (name == "GirlRoomChange")
            return HouseRequestScript.Reply(name, ok, new JsonObject
            {
                ["GirlId"] = girl, ["OldRoomId"] = old, ["NewRoomId"] = house.Room(girl)
            });
        return ok ? HouseRequestScript.Synthesize(request) : HouseRequestScript.Reply(name, false);
    }
}
