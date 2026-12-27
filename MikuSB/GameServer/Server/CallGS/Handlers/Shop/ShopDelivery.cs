using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Shop;

// Expand each automatic box exactly once, then validate the whole order before granting.
internal static class ShopDelivery
{
    internal static Task<bool> GrantAsync(PlayerInstance player, NtfSyncPlayer sync,
        IEnumerable<IReadOnlyList<uint>> rewards) => GrantAsync(player, sync, rewards, false);

    // The caller owns rollback when it already has a ShopReceipt covering this grant.
    internal static async Task<bool> GrantAsync(PlayerInstance player, NtfSyncPlayer sync,
        IEnumerable<IReadOnlyList<uint>> rewards, bool hasReceipt)
    {
        var rows = new List<uint[]>();
        foreach (var row in rewards)
            if (!Expand(row, rows, 0)) return false;
        if (!CanGrant(player, rows)) return false;

        // ShopReceipt also repairs the inventory cursor. It has no unmanaged resources;
        // dispose only on failure, since Commit would persist outside the caller's receipt.
        var rollback = hasReceipt ? null : new ShopReceipt(player);
        var pending = new NtfSyncPlayer();
        var accepted = false;
        try
        {
            var equipment = false;
            uint supports = 0;
            foreach (var row in rows)
            {
                if (row[0] is not (4 or 5))
                {
                    var item = Item(row);
                    if (!await MailEquipment.Grant(player, pending, item,
                            GameResourceTemplateId.FromGdpl(row), Random.Shared)) return false;
                    equipment |= row[0] is 1 or 2 or 3;
                    if (row[0] == 3) supports += row[4];
                }
                else await RewardGrant.GrantAsync(player, pending, row);
            }
            if (supports > 0) OfflineActivityQuests.RecordEvent(player, pending, 3, 3, supports);
            if (equipment) OfflineActivityQuests.RecordSevenDayInventory(player, pending);
            sync.MergeFrom(pending);
            accepted = true;
            return true;
        }
        finally
        {
            if (!accepted) rollback?.Dispose();
        }
    }

    private static SimpleItem Item(IReadOnlyList<uint> row) => new()
        { G = row[0], D = row[1], P = row[2], L = row[3], Count = row[4] };

    private static bool Expand(IReadOnlyList<uint> row, List<uint[]> output, int depth)
    {
        if (row.Count is < 4 or > 5 || row[0] is 0 or > ushort.MaxValue ||
            row[1] > ushort.MaxValue || row[2] > ushort.MaxValue || row[3] > ushort.MaxValue ||
            row.Count == 5 && row[4] == 0 || output.Count >= 512) return false;
        uint[] value = [row[0], row[1], row[2], row[3], row.Count == 5 ? row[4] : 1];
        var id = GameResourceTemplateId.FromGdpl(value);
        if (value[0] != 4 || !GameData.OtherItemData.TryGetValue(id, out var item) ||
            item is not { UseMode: 1, LuaType: "itembox" })
        {
            output.Add(value);
            return true;
        }
        if (item.IsClosed || depth >= 4) return false;
        var contents = ItemBoxRewards.Resolve(item.Param1, value[4]);
        if (contents == null) return false;
        foreach (var child in contents)
            if (!Expand(child, output, depth + 1)) return false;
        return true;
    }

    private static bool CanGrant(PlayerInstance player, List<uint[]> rows)
    {
        var bag = player.InventoryManager.InventoryData;
        var stack = new Dictionary<(ulong Id, uint Expiry), ulong>();
        var cash = new Dictionary<uint, ulong>();
        var unique = new HashSet<ulong>();
        var now = DateTimeOffset.UtcNow;
        ulong fishExperience = player.Data.Attrs.FirstOrDefault(a => a.Gid == 32 && a.Sid == 1)?.Val ?? 0;
        foreach (var row in rows)
        {
            var id = GameResourceTemplateId.FromGdpl(row);
            var count = row[4];
            if (row[0] == 5)
            {
                if (!GameData.SuppliesData.TryGetValue(id, out var supplies)) return false;
                var key = (id, 0u);
                var have = bag.Items.Values.FirstOrDefault(i => i.TemplateId == id)?.ItemCount ?? 0;
                var total = stack.GetValueOrDefault(key) + count;
                if ((ulong)have + total > InventoryManager.GetSuppliesMaxCount(supplies)) return false;
                stack[key] = total;
                continue;
            }
            if (row[0] != 4)
            {
                var item = Item(row);
                // Repeated equipment has no per-template uniqueness restriction.
                var templateCheck = row[0] is 2 or 3 ? Item([row[0], row[1], row[2], row[3], 1]) : item;
                if (!MailEquipment.CanGrant(templateCheck, id)) return false;
                // A selected part can depend on a skin contained in an automatic
                // box, even if the box appears later in the same shopping cart.
                if (row[0] == 20)
                {
                    var skin = SkinPartCatalog.Entries().FirstOrDefault(entry => entry.Part == id).Skin;
                    if (skin == 0 || player.InventoryManager.GetSkinItemByTemplateId(skin) == null &&
                        !rows.Any(r => r[0] == 7 && GameResourceTemplateId.FromGdpl(r) == skin))
                        return false;
                }
                if (row[0] is not (2 or 3) &&
                    (!unique.Add(id) || bag.Items.Values.Any(i => i.TemplateId == id) ||
                     bag.Skins.Values.Any(i => i.TemplateId == id) ||
                     row[0] == 1 && player.CharacterManager.GetCharacter(id) != null)) return false;
                continue;
            }
            if (!GameData.OtherItemData.TryGetValue(id, out var config))
            {
                if (!AddCash(RewardGrant.CashId(id), count)) return false;
                continue;
            }
            if (config.IsClosed) return false;
            var expiry = InventoryExpiry.ExpiresAt(config.Expiration, now);
            if (expiry != 0 && expiry <= now.ToUnixTimeSeconds()) return false;
            if (config.UseMode == 1 && config.LuaType is "assaultops_chip_item" or "assaultops_chip_box" or "speedscore_buff_box")
            {
                if (!OnlineItems.CanOpen(config)) return false;
                continue;
            }
            if (config.UseMode == 1 && config.LuaType == "fishexp_box" && config.Param1 > 0)
            {
                fishExperience += (ulong)config.Param1 * count;
                if (fishExperience > uint.MaxValue) return false;
                continue;
            }
            if (config.UseMode != 2 && config.LuaType == "playerexp_box" && config.Param1 > 0)
            {
                if ((ulong)config.Param1 * count > uint.MaxValue) return false;
                continue;
            }
            uint currency = config.UseMode == 2 ? 0 : config.LuaType switch
            {
                "money_box" => 1, "gold_box" => 2, "silver_box" => 3, "vigor_box" => 4,
                "cashbox" => config.Param1, "sevenDay_Box1" => OfflineSevenDay.PointCurrency, _ => 0
            };
            if (currency != 0 && config.Param1 != 0)
            {
                var unit = config.LuaType == "cashbox" ? Math.Max(1u, config.Param2) : config.Param1;
                if (!AddCash(currency, (ulong)unit * count)) return false;
                continue;
            }
            var stackKey = (id, expiry);
            var haveOther = bag.Items.Values.FirstOrDefault(i => i.TemplateId == id && i.Expiration == expiry)?.ItemCount ?? 0;
            var totalOther = stack.GetValueOrDefault(stackKey) + count;
            if ((ulong)haveOther + totalOther > (config.GMnum > 0 ? config.GMnum : 99999u)) return false;
            stack[stackKey] = totalOther;
        }
        return true;

        bool AddCash(uint currency, ulong amount)
        {
            if (currency == 0 || currency > ushort.MaxValue) return false;
            var have = currency == 4 ? player.Data.Vigor : player.Data.Attrs.FirstOrDefault(a =>
                a.Gid == RewardGrant.CashGroupId && a.Sid == currency * 2 + 1)?.Val ?? 0;
            var total = cash.GetValueOrDefault(currency) + amount;
            if (total > uint.MaxValue - (ulong)have) return false;
            cash[currency] = total;
            return true;
        }
    }
}
