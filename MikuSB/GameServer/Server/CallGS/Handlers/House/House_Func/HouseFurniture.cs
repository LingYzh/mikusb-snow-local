using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.House;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.House;

[HouseFunc("SetGroupFurIndex")]
public sealed class SetGroupFurIndex : IHouseFuncHandler
{
    public Task Handle(Connection connection, string param)
    {
        var root = HouseJson.ParseObject(param);
        var area = HouseJson.UInt(root?["AreaId"]);
        var group = HouseJson.UInt(root?["GroupId"]);
        var index = HouseJson.UInt(root?["Index"]);
        var reply = new JsonObject { ["AreaId"] = area, ["GroupId"] = group, ["Index"] = index };
        var choices = new Dictionary<uint, uint>();
        if (area is > 0 and <= 50 && group is >= 1 and <= 10 && index is >= 1 and <= 7)
        {
            var row = LocalTables.Rows("house/FurniturePos").FirstOrDefault(r =>
                LocalTables.Value(r, "AreaId") == area && LocalTables.Value(r, "GroupId") == group);
            if (row != null)
            {
                var ids = LocalTables.Numbers(row["FurnitureTmpId"]);
                var player = connection.Player!;
                var house = new OfflineHouse(player, null);
                if (index <= ids.Length && GameData.HouseFurniture.TryGetValue(ids[index - 1], out var selected) &&
                    selected.AreaId == area && ids.All(house.HasFurniture) &&
                    (selected.Index > 30 || (HouseAttr.Read(player, area * 50 + 23) & (1u << (int)selected.Index)) == 0))
                {
                    var sid = area * 50 + 20;
                    var shift = ((int)group - 1) * 3;
                    choices[sid] = (HouseAttr.Read(player, sid) & ~(7u << shift)) | (index << shift);
                }
            }
        }
        return HouseAttr.CommitChoice(connection, "SetGroupFurIndex", reply, choices);
    }
}
