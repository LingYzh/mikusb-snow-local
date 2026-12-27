using System.Text.Json.Nodes;
using MikuSB.Database;
using MikuSB.GameServer.Game.House;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.House;

[HouseFunc("CustomWallSave")]
[HouseFunc("SetBornArea")]
[HouseFunc("ChangeFurnitureFoldByTmpId")]
[HouseFunc("SetCharacterAttr")]
[HouseFunc("UpdateCharacterAttr")]
[HouseFunc("AddFurnitureInternel")]
internal sealed class HouseDecor : IHouseFuncHandler
{
    public async Task Handle(Connection connection, string param)
    {
        var sync = new NtfSyncPlayer();
        var reply = Process(connection.Player!, ScriptRequest.Parse(param) ?? new(), sync);
        await CallGSRouter.SendScript(connection, "House_Request", reply, sync);
    }

    internal static string Process(PlayerInstance player, JsonObject request, NtfSyncPlayer sync)
    {
        var house = new OfflineHouse(player, sync);
        var name = ScriptRequest.Text(request["FuncName"]) ?? "";
        var response = new JsonObject();
        bool ok;
        switch (name)
        {
            case "CustomWallSave":
                var wall = ScriptRequest.UInt(request["nWallId"]);
                ok = house.SaveWall(wall, request["tbLayout"],
                    request.ContainsKey("nColumns") ? ScriptRequest.UInt(request["nColumns"]) : null,
                    request.ContainsKey("nRows") ? ScriptRequest.UInt(request["nRows"]) : null);
                response["nWallId"] = wall;
                break;
            case "SetBornArea":
                ok = house.SetBornArea(HouseJson.UInt(request["BornArea"], uint.MaxValue),
                    HouseJson.UInt(request["BornArea_Girl"], uint.MaxValue));
                break;
            case "ChangeFurnitureFoldByTmpId":
                var area = ScriptRequest.UInt(request["AreaId"]);
                var id = ScriptRequest.UInt(request["TmpId"]);
                ok = request["IsFold"] is JsonValue value && value.TryGetValue<bool>(out var fold) &&
                     house.FoldFurniture(area, id, fold);
                response["AreaId"] = area;
                response["TmpId"] = id;
                if (ok) response["IsFold"] = request["IsFold"]!.DeepClone();
                break;
            case "AddFurnitureInternel":
                ok = house.AddOwnedFurniture(HouseJson.UInt(request["AreaID"], uint.MaxValue),
                    ScriptRequest.UInt(request["Index"]), ScriptRequest.UInt(request["Count"]));
                break;
            default:
                ok = name is "SetCharacterAttr" or "UpdateCharacterAttr" &&
                    request["Num"] is JsonValue num && num.TryGetValue<long>(out var number) &&
                    number is >= int.MinValue and <= uint.MaxValue &&
                    house.SetDecorAttribute(HouseJson.UInt(request["Detail"], uint.MaxValue),
                        ScriptRequest.UInt(request["Attr"]), number, name == "UpdateCharacterAttr");
                break;
        }
        if (house.Changed)
        {
            if (name == "AddFurnitureInternel")
                RewardGrant.Save(player);
            else
                DatabaseHelper.SaveDatabaseType(player.Data);
        }
        return HouseRequestScript.Reply(name, ok, response);
    }
}
