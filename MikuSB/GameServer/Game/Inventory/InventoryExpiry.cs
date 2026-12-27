using System.Globalization;
using MikuSB.Data;
using MikuSB.Database.Inventory;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using Newtonsoft.Json.Linq;

namespace MikuSB.GameServer.Game.Inventory;

internal static class InventoryExpiry
{
    internal static uint ExpiresAt(string? value, DateTimeOffset received)
    {
        if (string.IsNullOrWhiteSpace(value)) return 0;
        var expiry = uint.TryParse(value, out var days) && days <= 3650
            ? received.AddDays(days)
            : DateTime.TryParseExact(value, "yyyy/M/d H:mm:ss", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date) ? new DateTimeOffset(date, TimeSpan.FromHours(8)) : default;
        var stamp = expiry.ToUnixTimeSeconds();
        return stamp is > 0 and <= uint.MaxValue ? (uint)stamp : 0;
    }

    internal static bool Expired(BaseGameItemInfo item, long now) =>
        item.Expiration > 0 && item.Expiration <= now;

    // The client previews the removed items. Only the server's expiry and recycle tables
    // decide which stacks to clear and what to credit. Old stacks with no timestamp stay intact.
    internal static uint[][] Recycle(PlayerInstance player, NtfSyncPlayer sync, IEnumerable<uint[]> rows, long now)
    {
        var credits = new Dictionary<uint, ulong>();
        var items = new List<BaseGameItemInfo>();
        var seen = new HashSet<uint>();
        foreach (var row in rows)
        {
            if (row.Length != 2 || row[1] == 0 || !seen.Add(row[0]) ||
                player.InventoryManager.GetNormalItem(row[0]) is not { } item || item.ItemCount != row[1] ||
                !Expired(item, now) || !GameData.OtherItemData.TryGetValue(item.TemplateId, out var config)) continue;
            if (config.RecycleId != 0)
            {
                if (!GameData.RecycleData.TryGetValue((int)config.RecycleId, out var recipe) ||
                    recipe.RecycleReward is not JObject rewards) continue;
                foreach (var pair in rewards.Properties())
                {
                    if (!uint.TryParse(pair.Name, out var currency) || currency == 0 ||
                        !uint.TryParse(pair.Value.ToString(), out var unit) || unit == 0) return [];
                    var total = credits.GetValueOrDefault(currency) + (ulong)unit * item.ItemCount;
                    var balance = player.Data.Attrs.FirstOrDefault(a => a.Gid == 1 && a.Sid == currency * 2 + 1)?.Val ?? 0;
                    if (total > uint.MaxValue - balance) return [];
                    credits[currency] = total;
                }
            }
            items.Add(item);
        }
        foreach (var item in items)
            RewardGrant.TryConsumeItem(player, sync, item, item.ItemCount, recordSpend: false);
        foreach (var (currency, amount) in credits)
            RewardGrant.GrantCash(player, sync, currency, (uint)amount);
        return credits.Select(entry => new[] { entry.Key, (uint)entry.Value }).ToArray();
    }
}
