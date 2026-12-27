using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Activity;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Shop;

internal readonly record struct MallPrice(int Index, uint Currency, uint Amount)
{
    private static bool InWindow(long now, string? start, string? end) =>
        (string.IsNullOrEmpty(start) || OfflineActivityState.Timestamp(start) is > 0 and var from && now >= from) &&
        (string.IsNullOrEmpty(end) || now < OfflineActivityState.Timestamp(end));

    internal static bool Available(IbGoodsExcel goods, long now) =>
        InWindow(now, goods.StartTime, goods.EndTime);

    // Domestic IB rows use Cost for cash and Cost2 for an in-game price.
    // The server derives the amount from its own table, including fractional rates.
    internal static MallPrice? Quote(IbGoodsExcel goods, long now)
    {
        var alternate = goods.Cost2;
        var index = alternate.Count == 0 ? 1 : 2;
        var cost = index == 1 ? goods.Cost : alternate;
        if (cost is [100, _] && index == 1) return new(1, 0, 0);
        if (cost is not [1 or 2, var amount]) return null;
        if (goods.OffRate is > 0 and var rate && InWindow(now, goods.OffStartTime, goods.OffEndTime))
        {
            if (rate > 100) return null;
            amount = (uint)decimal.Floor(amount * rate / 100m);
        }
        return new(index, cost[0], amount);
    }
}
