using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Database;
using MikuSB.Database.Player;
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

        // Only a known item can have a red dot. Reading a red dot never buys anything.
        var attrs = player.Data.Attrs;
        var count = attrs.Count;
        var changed = new List<PlayerAttr>();
        foreach (var id in ids.Select(ScriptRequest.UInt).Distinct())
        {
            if (id == 0 || !GameData.IbGoodsData.ContainsKey(id)) continue;
            var attr = RewardGrant.GetOrCreateAttr(player, RedGroupId, id);
            if (attr.Val != 0) continue;
            changed.Add(attr);
            attr.Val = 1;
            RewardGrant.SyncAttr(player, sync, attr);
        }
        if (changed.Count > 0 && !DatabaseHelper.TrySaveDatabaseType(player.Data))
        {
            foreach (var entry in changed) entry.Val = 0;
            attrs.RemoveRange(count, attrs.Count - count);
            return CallGSRouter.SendScript(connection, api, "null");
        }
        return CallGSRouter.SendScript(connection, api, "null", sync);
    }
}
