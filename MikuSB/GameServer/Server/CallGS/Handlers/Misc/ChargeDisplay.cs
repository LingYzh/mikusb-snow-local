using System.Text.Json.Nodes;
using MikuSB.Database;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Misc;

[CallGSApi("PlayerCharge_Switch")]
[CallGSApi("PlayerCharge_GetAward")]
internal sealed class ChargeDisplay : OfflineImmediateAction
{
    internal override (JsonNode Payload, NtfSyncPlayer? Sync) Apply(PlayerInstance player, string api, JsonNode? args)
    {
        // The switch only controls the masked amount. The local account has no payment ledger.
        if (api == "PlayerCharge_GetAward") return (LocalTables.Error("ui.TxtNotOpen"), null);
        if (args is not JsonValue flag || !flag.TryGetValue<uint>(out var show) || show > 1)
            return (LocalTables.Error(), null);
        var attr = RewardGrant.GetOrCreateAttr(player, 0, 19);
        attr.Val = (attr.Val & 0x7fffffffu) | show << 31;
        var sync = new NtfSyncPlayer();
        RewardGrant.SyncAttr(player, sync, attr);
        DatabaseHelper.SaveDatabaseType(player.Data);
        return (new JsonObject(), sync);
    }
}
