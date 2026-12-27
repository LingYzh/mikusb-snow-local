using MikuSB.Database;
using MikuSB.GameServer.Game.House;
using MikuSB.Proto;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.House;

[HouseFunc("UnLockWaterGunGameItem")]
public sealed class UnLockWaterGunGameItem : IHouseFuncHandler
{
    public async Task Handle(Connection connection, string param)
    {
        var root = HouseJson.ParseObject(param);
        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        var house = new OfflineHouse(player, sync);
        var ok = root?["tbItem"] is JsonArray items && house.CollectWaterGunItems(items.Select(x => HouseJson.UInt(x)));
        if (house.Changed)
            DatabaseHelper.SaveDatabaseType(player.Data);
        await CallGSRouter.SendScript(connection, "House_Request",
            HouseRequestScript.Reply("UnLockWaterGunGameItem", ok), sync);
    }
}
