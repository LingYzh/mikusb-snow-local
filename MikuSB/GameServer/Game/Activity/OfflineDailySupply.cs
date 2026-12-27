using MikuSB.Data;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Activity;

internal static class OfflineDailySupply
{
    public const uint GoodsId = 301;
    private const uint BuyGroup = 26;
    private const uint RedGroup = 113;
    private const uint CalendarGroup = 10009;
    private const uint LastDaySid = 20_301;

    public static bool Refresh(PlayerInstance player, NtfSyncPlayer? sync = null)
    {
        if (!GameData.IbGoodsData.TryGetValue(GoodsId, out var goods))
            return false;

        var today = OfflineActivityState.SignDayNow();
        var day = RewardGrant.GetOrCreateAttr(player, CalendarGroup, LastDaySid);
        if (day.Val == today)
            return false;

        var bought = RewardGrant.GetOrCreateAttr(player, BuyGroup, GoodsId);
        if (day.Val == 0 && bought.Val > 0)
        {
            // Earlier saves already granted this purchase without a date or a quest update.
            OfflineActivityQuests.RecordPurchasedItem(player, sync, goods.Item, bought.Val);
        }
        else
        {
            bought.Val = 0;
            var red = RewardGrant.GetOrCreateAttr(player, RedGroup, GoodsId);
            red.Val = 0;
            if (sync != null)
            {
                RewardGrant.SyncAttr(player, sync, bought);
                RewardGrant.SyncAttr(player, sync, red);
            }
        }
        day.Val = today;
        return true;
    }
}
