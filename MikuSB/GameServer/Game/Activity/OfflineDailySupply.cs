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
    // Private per-goods purchase dates. The older 301-only date is migrated once.
    private const uint DateGroup = 10014;
    private const uint LegacyGroup = 10009;
    private const uint LegacySid = 20_301;

    public static bool Refresh(PlayerInstance player, NtfSyncPlayer? sync = null, uint? dayOverride = null)
    {
        var today = dayOverride ?? OfflineActivityState.SignDayNow();
        var attrs = player.Data.Attrs;
        // Snapshot only purchased goods: resets and quest bookkeeping can append attributes.
        var purchases = attrs.Where(a => a.Gid == BuyGroup && a.Val > 0 &&
            GameData.IbGoodsData.TryGetValue(a.Sid, out var g) && g.LimitType is >= 1 and <= 3).ToArray();
        var changed = false;
        foreach (var bought in purchases)
        {
            var date = attrs.FirstOrDefault(a => a.Gid == DateGroup && a.Sid == bought.Sid);
            if (date == null || date.Val == 0)
            {
                var legacy = bought.Sid == GoodsId
                    ? attrs.FirstOrDefault(a => a.Gid == LegacyGroup && a.Sid == LegacySid)?.Val ?? 0 : 0;
                date ??= RewardGrant.GetOrCreateAttr(player, DateGroup, bought.Sid);
                date.Val = legacy == 0 ? today : legacy;
                changed = true;
                if (bought.Sid == GoodsId && legacy == 0)
                    OfflineActivityQuests.RecordPurchasedItem(player, sync, GameData.IbGoodsData[GoodsId].Item, bought.Val);
            }

            if (today <= date.Val || SamePeriod(date.Val, today, GameData.IbGoodsData[bought.Sid].LimitType))
                continue;
            bought.Val = 0;
            var red = RewardGrant.GetOrCreateAttr(player, RedGroup, bought.Sid);
            red.Val = 0;
            date.Val = today;
            if (sync != null)
            {
                RewardGrant.SyncAttr(player, sync, bought);
                RewardGrant.SyncAttr(player, sync, red);
            }
            changed = true;
        }
        // The free daily supply also becomes unseen again when a player only
        // viewed it, without buying it. Do not allocate a red flag just to reset it.
        var dailyRed = attrs.FirstOrDefault(a => a.Gid == RedGroup && a.Sid == GoodsId && a.Val > 0);
        if (dailyRed != null && !purchases.Any(a => a.Sid == GoodsId) &&
            GameData.IbGoodsData.TryGetValue(GoodsId, out var daily) && daily.LimitType == 1)
        {
            var date = attrs.FirstOrDefault(a => a.Gid == DateGroup && a.Sid == GoodsId);
            if (date == null || date.Val == 0)
            {
                var legacy = attrs.FirstOrDefault(a => a.Gid == LegacyGroup && a.Sid == LegacySid)?.Val ?? 0;
                date ??= RewardGrant.GetOrCreateAttr(player, DateGroup, GoodsId);
                date.Val = legacy == 0 ? today : legacy;
                changed = true;
            }
            if (today > date.Val)
            {
                dailyRed.Val = 0;
                date.Val = today;
                if (sync != null) RewardGrant.SyncAttr(player, sync, dailyRed);
                changed = true;
            }
        }
        return changed;
    }

    // Persist alongside a purchase or a viewed daily supply, in the same receipt.
    public static void MarkPeriod(PlayerInstance player, uint goodsId, uint today)
    {
        if (!GameData.IbGoodsData.TryGetValue(goodsId, out var goods) || goods.LimitType is < 1 or > 3)
            return;
        var date = RewardGrant.GetOrCreateAttr(player, DateGroup, goodsId);
        if (date.Val < today) date.Val = today;
    }

    internal static bool SamePeriod(uint previous, uint today, uint type) => type switch
    {
        1 => previous == today,
        // SignDay zero is Thursday 1970-01-01; Monday starts a week.
        2 => ((ulong)previous + 3) / 7 == ((ulong)today + 3) / 7,
        3 => Month(previous) == Month(today),
        _ => true
    };

    private static (int Year, int Month) Month(uint day)
    {
        var date = DateOnly.FromDateTime(DateTime.UnixEpoch).AddDays((int)day);
        return (date.Year, date.Month);
    }
}
