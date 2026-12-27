using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using Newtonsoft.Json.Linq;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Game.Activity;

// Local entitlement only. The caller owns the purchase receipt and delivery.
internal static class OfflineMonthCard
{
    private const uint ReceiptGroup = 10015;
    private const uint GoodsId = 201;
    private const uint SignId = 1;
    private const uint ActivityId = 51;
    private static readonly uint[] Product = [5, 11, 1, 4, 1];
    private static readonly uint[] Card = [4, 3, 4, 1, 1];
    private static uint Read(PlayerInstance player, uint gid, uint sid) =>
        player.Data.Attrs.FirstOrDefault(a => a.Gid == gid && a.Sid == sid)?.Val ?? 0;

    private static OtherItemExcel? Template() =>
        GameData.OtherItemData.GetValueOrDefault(GameResourceTemplateId.FromGdpl(Card));

    private static List<IReadOnlyList<uint>>? Daily()
    {
        var card = Template();
        if (card is not { LuaType: "monthcard_box", Param1: > 0, Param2: > 0, Param3: > 0 }) return null;
        return [[4, 3, 2, 1, card.Param2], [4, 2, 1, 6, card.Param3], [5, 28, 1, 1, 1]];
    }

    internal static string? PreparePurchase(PlayerInstance player, NtfSyncPlayer sync, IbGoodsExcel goods,
        List<List<uint>> rewards, long now)
    {
        if (goods.GoodsId != GoodsId || goods.Type != 2 || !goods.Item.SequenceEqual(Product) ||
            rewards.Count != 1 || !rewards[0].SequenceEqual(Product) || goods.Parameters is not [> 0, > 0] ||
            now < 0 || now > uint.MaxValue || Daily() is not { } daily || Template() is not { } card ||
            goods.Parameters[1] != card.Param1 ||
            !GameData.ItemBoxes.TryGetValue(99, out var box) || box.Any(x => x.ObtainType != "Fix"))
            return "error.BadParam";
        var contents = ItemBoxRewards.Resolve(99, 1);
        var immediate = contents?.FirstOrDefault(x => !x.SequenceEqual(Card));
        if (contents is not { Count: 2 } || contents.Count(x => x.SequenceEqual(Card)) != 1 ||
            immediate is not [4, 3, 2, 1, > 0])
            return "error.BadParam";
        var expiry = Read(player, 26, 0);
        var remaining = Math.Max(0L, (long)expiry - now);
        var owned = (remaining + card.Param1 * 86400L - 1) / (card.Param1 * 86400L);
        if (owned >= goods.Parameters[0]) return "tip.Mall_Limit_MonthCard";
        var boundary = ((now + 4 * 3600) / 86400) * 86400 - 4 * 3600;
        var next = (expiry > now ? (long)expiry : boundary) + card.Param1 * 86400L;
        if (next > uint.MaxValue || next <= now) return "error.BadParam";
        var today = OfflineActivityState.SignDay(now);
        var last = Read(player, 10009, SignId);
        var status = Read(player, OfflineActivityState.GroupId, SignId * 10 + 4);
        var signed = last == today || (last == 0 && status >= 2);
        var marker = Read(player, ReceiptGroup, GoodsId);
        var grantNow = signed && marker < today && expiry <= now;
        // Existing active legacy cards may already have paid today's bonus.
        if (signed && marker == 0 && expiry > now) marker = today;
        rewards.Clear();
        rewards.Add(immediate.ToList());
        if (grantNow) rewards.AddRange(daily.Select(x => x.ToList()));
        var end = RewardGrant.GetOrCreateAttr(player, 26, 0);
        end.Val = (uint)next;
        RewardGrant.SyncAttr(player, sync, end);
        if (grantNow || marker == today)
        {
            var paid = RewardGrant.GetOrCreateAttr(player, ReceiptGroup, GoodsId);
            paid.Val = today;
            RewardGrant.SyncAttr(player, sync, paid);
        }
        return null;
    }

    internal static bool AddDaily(PlayerInstance player, NtfSyncPlayer sync, long now,
        List<IReadOnlyList<uint>> rewards)
    {
        if (now < 0 || now > uint.MaxValue) return false;
        if (Read(player, 26, 0) <= now) return true;
        if (Daily() is not { } daily) return false;
        var today = OfflineActivityState.SignDay(now);
        if (Read(player, ReceiptGroup, GoodsId) >= today) return true;
        var paid = RewardGrant.GetOrCreateAttr(player, ReceiptGroup, GoodsId);
        paid.Val = today;
        RewardGrant.SyncAttr(player, sync, paid);
        rewards.AddRange(daily);
        return true;
    }

    internal static async Task<(JsonObject Result, NtfSyncPlayer Sync)> ClaimActivity(PlayerInstance player, ActivityExcel activity, long now)
    {
        (JsonObject, NtfSyncPlayer) Error(string code) => (new() { ["nId"] = ActivityId, ["sErr"] = code }, new());
        if (activity.Id != ActivityId || activity.Class != "monthcard_reward" ||
            !OfflineActivityState.IsPublished(ActivityId) || now < 0 || Read(player, 26, 0) <= now)
            return Error("ui.TxtNotOpen");
        if (Read(player, OfflineActivityState.GroupId, 513) != 0) return Error("ui.TxtNotOpen");
        if (activity.CustomData is not JArray { Count: > 0 } data) return Error("error.BadParam");
        var rows = new List<uint[]>();
        foreach (var entry in data)
        {
            if (entry is not JArray { Count: 5 } fields) return Error("error.BadParam");
            var row = new uint[5];
            for (var i = 0; i < row.Length; i++)
                if (fields[i].Type != JTokenType.Integer || !uint.TryParse(fields[i].ToString(), out row[i]))
                    return Error("error.BadParam");
            if (row is not [7, > 0 and <= ushort.MaxValue, > 0 and <= ushort.MaxValue, > 0 and <= ushort.MaxValue, 1] ||
                rows.Any(existing => existing.SequenceEqual(row))) return Error("error.BadParam");
            rows.Add(row);
        }
        using var receipt = new ActivityReceipt(player);
        var state = RewardGrant.GetOrCreateAttr(player, OfflineActivityState.GroupId, 513);
        state.Val = 1;
        RewardGrant.SyncAttr(player, receipt.Sync, state);
        var actual = rows.Where(r => !LocalEventRewards.Owned(player, r)).Cast<IReadOnlyList<uint>>().ToArray();
        if (!await receipt.Commit(ActivityId, 1, actual)) return Error("ui.TxtNotOpen");
        return (new JsonObject { ["nId"] = ActivityId, ["tbRewards"] = RewardGrant.ToAwardArray(actual) }, receipt.Sync);
    }
}
