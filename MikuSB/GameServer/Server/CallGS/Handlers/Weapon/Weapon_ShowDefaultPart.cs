using MikuSB.Database;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Weapon;

[CallGSApi("Weapon_ShowDefaultPart")]
public class Weapon_ShowDefaultPart : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        const string api = "Weapon_ShowDefaultPart";
        var manager = connection.Player!.InventoryManager;
        var request = ScriptRequest.Parse(param);
        var weapon = manager.GetWeaponItem(Value(request, "Id"));
        var flag = Value(request, "nFlag");
        if (flag is not (1 or 2) || weapon == null || weapon.ItemCount != 1 ||
            InventoryExpiry.Expired(weapon, DateTimeOffset.UtcNow.ToUnixTimeSeconds()))
            return CallGSRouter.SendScript(connection, api, "\"error.BadParam\"");

        var prior = weapon.Flag;
        weapon.Flag = flag == 1 ? prior | ItemFlagEnum.FLAG_WEAPON_DEFAULT : prior & ~ItemFlagEnum.FLAG_WEAPON_DEFAULT;
        if (prior != weapon.Flag && !DatabaseHelper.TrySaveDatabaseType(manager.InventoryData))
        {
            weapon.Flag = prior;
            return CallGSRouter.SendScript(connection, api, "\"error.BadParam\"");
        }
        return CallGSRouter.SendScript(connection, api, "null",
            new NtfSyncPlayer { Items = { manager.InventoryData.VisibleWeapon(weapon) } });
    }
}
