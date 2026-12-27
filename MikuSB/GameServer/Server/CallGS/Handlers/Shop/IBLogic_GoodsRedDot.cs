using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Shop;

[CallGSApi("IBLogic_GoodsRedDot")]
public class IBLogic_GoodsRedDot : ICallGSHandler
{
    private const uint RedGroupId = 113;

    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        const string api = "IBLogic_GoodsRedDot";
        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        if (ScriptRequest.Parse(param)?["tbList"] is not JsonArray { Count: > 0 } ids)
            return CallGSRouter.SendScript(connection, api, "null");

        using var receipt = new ShopReceipt(player, inventory: false);
        var today = OfflineActivityState.SignDayNow();
        foreach (var id in ids.Select(ScriptRequest.UInt).Distinct())
            MarkViewed(player, sync, id, today);
        if (sync.Custom.Count > 0 && !receipt.Commit())
            return CallGSRouter.SendScript(connection, api, "null");
        return CallGSRouter.SendScript(connection, api, "null", sync);
    }

    internal static void MarkViewed(PlayerInstance player, NtfSyncPlayer sync, uint id, uint today)
    {
        if (id == 0 || !GameData.IbGoodsData.ContainsKey(id)) return;
        var attr = RewardGrant.GetOrCreateAttr(player, RedGroupId, id);
        if (attr.Val != 0) return;
        attr.Val = 1;
        // Date the view immediately, even when the next login is on a later day.
        if (id == OfflineDailySupply.GoodsId)
        {
            OfflineDailySupply.MarkPeriod(player, id, today);
        }
        RewardGrant.SyncAttr(player, sync, attr);
    }
}
