using MikuSB.GameServer.Game.Weapon;
using MikuSB.Proto;
using System.Text.Json;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Weapon;

[CallGSApi("Weapon_Break")]
public sealed class Weapon_Break : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var plan = WeaponUpgradePlan.Start(connection.Player!, ScriptRequest.UInt(ScriptRequest.Parse(param)?["Id"]));
        string? error = plan == null ? "error.BadParam" : plan.Break();
        NtfSyncPlayer? sync = null;
        if (error == null)
        {
            sync = await plan!.Commit();
            if (sync == null) error = "tip.gold_not_enough";
        }
        // Weapon.lua expects a string on failure and JSON null on success.
        await CallGSRouter.SendScript(connection, "Weapon_Break", JsonSerializer.Serialize(error), sync!);
    }
}
