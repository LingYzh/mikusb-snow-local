using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Collection;

[CallGSApi("Handbook_GetAward")]
internal sealed class HandbookRewards : OfflineActionHandler
{
    internal override async Task<(JsonNode Payload, NtfSyncPlayer? Sync)> Execute(
        PlayerInstance player, string api, JsonNode? args)
    {
        var index = Value(args, "nIndex");
        var act = player.Data.Attrs.FirstOrDefault(x => x.Gid == 16 && x.Sid == 1)?.Val;
        if (index is 0 or >= 300 || act is null or 0) return (Error(), null);
        var reward = Rows("dlc/darkzone/activity/handbook").FirstOrDefault(r =>
            Value(r, "ID") == act && Value(r, "Index") == index);
        if (reward?["NeedItems"] is not JsonArray { Count: > 0 } needs ||
            reward["AwardItems"] is not JsonArray { Count: > 0 } items) return (Error(), null);

        var sid = 1 + index / 30;
        var bit = 1u << (int)(index % 30);
        if (player.Data.Attrs.Any(x => x.Gid == 108 && x.Sid == sid && (x.Val & bit) != 0))
            return (Error(), null);
        foreach (var row in needs)
        {
            var need = Numbers(row);
            if (need.Length < 4 || player.InventoryManager.GetNormalItemByTemplateId(
                    GameResourceTemplateId.FromGdpl(need)) is not { } item ||
                item.ItemCount < (need.Length >= 5 ? need[4] : 1)) return (Error("tip.not_material"), null);
        }
        var rewards = items.Select(Numbers).ToArray();
        if (rewards.Any(row => row.Length < 5 || row[4] == 0)) return (Error(), null);
        var sync = new NtfSyncPlayer();
        await RewardGrant.GrantManyAsync(player, sync, rewards);
        var flag = RewardGrant.GetOrCreateAttr(player, 108, sid);
        flag.Val |= bit;
        RewardGrant.SyncAttr(player, sync, flag);
        RewardGrant.Save(player);
        return (new JsonObject { ["tbRewards"] = RewardGrant.ToAwardArray(rewards) }, sync);
    }
}
