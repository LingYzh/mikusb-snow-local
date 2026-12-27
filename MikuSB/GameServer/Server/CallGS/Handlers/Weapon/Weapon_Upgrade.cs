using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Weapon;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Weapon;

[CallGSApi("Weapon_Upgrade")]
internal class Weapon_Upgrade : OfflineActionHandler
{
    internal override async Task<(JsonNode Payload, NtfSyncPlayer? Sync)> Execute(
        PlayerInstance player, string api, JsonNode? args)
    {
        if (args is not JsonObject request ||
            WeaponUpgradePlan.Start(player, ScriptRequest.UInt(request["Id"])) is not { } plan)
            return (LocalTables.Error(), null);
        var error = api == "Weapon_OneKeyToMax"
            ? plan.UpgradeMany(request["tbBreakUpgradeMat"])
            : plan.Upgrade(request["tbMat"]);
        if (error != null) return (LocalTables.Error(error), null);
        if (await plan.Commit() is not { } sync) return (LocalTables.Error("tip.gold_not_enough"), null);
        return (new JsonObject { ["bMaxUnLock"] = plan.AtLimit }, sync);
    }
}
