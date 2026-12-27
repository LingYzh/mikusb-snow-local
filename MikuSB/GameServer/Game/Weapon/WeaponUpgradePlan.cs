using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database;
using MikuSB.Database.Inventory;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Weapon;

// Simulate the complete request before making any inventory, money or level changes.
internal sealed class WeaponUpgradePlan(PlayerInstance player, GameWeaponInfo target, WeaponExcel template)
{
    private readonly Dictionary<BaseGameItemInfo, uint> costs = [];
    private uint silver;
    private uint level = Math.Max(1u, target.Level);
    private uint exp = target.Exp;
    private uint tier = target.Break;
    private uint Limit => MaxLevel(template.BreakLimitID, tier);
    internal bool AtLimit => level >= Limit;

    internal static uint MaxLevel(int limitId, uint rank)
    {
        if (!GameData.BreakLevelLimitData.TryGetValue(limitId, out var row)) return 0;
        return rank switch
        {
            0 => row.Break0, 1 => row.Break1, 2 => row.Break2, 3 => row.Break3,
            4 => row.Break4, 5 => row.Break5, 6 => row.Break6, _ => 0
        };
    }

    private static WeaponExcel? Find(ulong id) => GameData.WeaponData.Values.FirstOrDefault(w =>
        GameResourceTemplateId.FromGdpl(w.Genre, w.Detail, w.Particular, w.Level) == id);

    internal static WeaponUpgradePlan? Start(PlayerInstance player, uint id)
    {
        if (id == 0 || player.InventoryManager.GetWeaponItem(id) is not { } weapon ||
            weapon.Expiration != 0 && weapon.Expiration <= DateTimeOffset.UtcNow.ToUnixTimeSeconds() ||
            Find(weapon.TemplateId) is not { } data || MaxLevel(data.BreakLimitID, weapon.Break) == 0)
            return null;
        return new WeaponUpgradePlan(player, weapon, data);
    }

    private bool Reserve(BaseGameItemInfo item, uint count, uint price)
    {
        var requested = (ulong)costs.GetValueOrDefault(item) + count;
        var total = silver + (ulong)price * count;
        if (item == target || count == 0 || requested > item.ItemCount || total > uint.MaxValue ||
            InventoryFlags.Protected(item) || InventoryExpiry.Expired(item, DateTimeOffset.UtcNow.ToUnixTimeSeconds()))
            return false;
        costs[item] = (uint)requested;
        silver = (uint)total;
        return true;
    }

    internal string? Upgrade(JsonNode? materials)
    {
        const string bad = "tip.material_not_enough";
        var limit = Limit;
        if (materials is not JsonArray { Count: > 0 } rows || level >= limit) return bad;
        var bag = player.InventoryManager.InventoryData;
        ulong gain = exp;
        foreach (var node in rows)
        {
            if (node is not JsonArray { Count: 2 } row) return bad;
            var id = ScriptRequest.UInt(row[0]);
            var count = ScriptRequest.UInt(row[1]);
            uint value;
            if (bag.Items.TryGetValue(id, out var item))
            {
                if (!GameData.SuppliesData.TryGetValue(item.TemplateId, out var data) ||
                    data.Detail != 2 || !Reserve(item, count, data.ConsumeGold)) return bad;
                value = data.ProvideExp;
            }
            else if (bag.Weapons.TryGetValue(id, out var weapon))
            {
                // Weapon.GetSecgradeByGDPL only offers weapons with no accumulated experience.
                if (weapon.Level > 1 || weapon.Exp != 0 || InventoryFlags.Equipped(player, id) ||
                    Find(weapon.TemplateId) is not { } data || !Reserve(weapon, count, data.ConsumeGold)) return bad;
                value = data.ProvideExp;
            }
            else return bad;
            if (value == 0 || (ulong)value * count > uint.MaxValue - gain) return bad;
            gain += (ulong)value * count;
        }

        while (level < limit)
        {
            if (!GameData.UpgradeExpData.TryGetValue((int)level, out var row)) return "error.BadParam";
            var need = template.Color == 5 ? row.SSRWeaponNeedExp : row.WeaponNeedExp;
            if (need == 0) return "error.BadParam";
            if (gain < need) break;
            gain -= need;
            ++level;
        }
        exp = level == limit ? 0 : (uint)gain;
        return null;
    }

    internal string? Break()
    {
        if (tier >= 6) return "tip.already_max_break";
        var next = tier + 1;
        if (level < Limit || !GameData.BreakData.TryGetValue(template.BreakMatID, out var costsTable) ||
            costsTable.GetItems(next) is not { Count: > 0 } materials) return "error.BadParam";
        var limits = LocalTables.Rows("item/level_limit").FirstOrDefault(r =>
            LocalTables.Value(r, "Type") == 2 && LocalTables.Value(r, "ID") == template.LevelLimitID);
        if (limits?["Limit"] is not JsonObject byLevel ||
            !byLevel.Any(pair => ScriptRequest.UInt(pair.Value) == next &&
                uint.TryParse(pair.Key, out var required) && player.Data.Level >= required))
            return "tip.lv_lower";

        foreach (var row in materials)
        {
            if (row is not [5, > 0, > 0, > 0, > 0]) return "error.BadParam";
            var id = GameResourceTemplateId.FromGdpl(5, (uint)row[1], (uint)row[2], (uint)row[3]);
            var item = player.InventoryManager.GetNormalItemByTemplateId(id);
            if (item == null || !GameData.SuppliesData.TryGetValue(id, out var data) ||
                !Reserve(item, (uint)row[4], data.ConsumeGold)) return "tip.not_material_for_break";
        }
        tier = next;
        return null;
    }

    internal string? UpgradeMany(JsonNode? input)
    {
        const string invalid = "error.BadParam";
        if (input is not JsonArray { Count: > 0 and <= 7 } rows ||
            rows.Any(row => row is not JsonArray { Count: 3 })) return invalid;

        // Lua iterates the stage map with pairs, so its output need not be sorted.
        var done = false;
        foreach (var stage in rows.Cast<JsonArray>().OrderBy(r => ScriptRequest.UInt(r[0])))
        {
            if (done || ScriptRequest.UInt(stage[0]) != tier + 1 ||
                stage[2] is not JsonValue flag || !flag.TryGetValue<uint>(out var advance) || advance > 1)
                return invalid;
            if (Upgrade(stage[1]) is { } error) return error;
            done = advance == 0;
            if (!done && Break() is { } reason) return reason;
        }
        return null;
    }


    internal async Task<NtfSyncPlayer?> Commit()
    {
        if (silver > 0 && !player.Data.Attrs.Any(a =>
                a.Gid == RewardGrant.CashGroupId && a.Sid == 7 && a.Val >= silver)) return null;

        var bag = player.InventoryManager.InventoryData;
        var attrs = player.Data.Attrs;
        var values = attrs.Select(a => a.Val).ToArray();
        var stock = costs.Keys.Select(item => (Item: item, Count: item.ItemCount)).ToArray();
        var prior = (target.Level, target.Exp, target.Break, bag.NextUniqueUid);
        BaseGameItemInfo? unlocked = null;
        var saved = false;
        try
        {
            var sync = new NtfSyncPlayer();
            if (!RewardGrant.TryConsumeCash(player, sync, 3, silver)) return null;
            foreach (var (item, amount) in costs)
            {
                if (item is GameWeaponInfo)
                {
                    if (!bag.Weapons.Remove(item.UniqueId)) return null;
                    item.ItemCount = 0;
                    sync.Items.Add(item.ToProto());
                }
                else if (!RewardGrant.TryConsumeItem(player, sync, item, amount)) return null;
            }
            // A multi-stage enhancement is one action, and breaking alone is not an upgrade.
            if (level > Math.Max(1u, target.Level))
                OfflineActivityQuests.RecordEvent(player, sync, 38, 0, 1);
            target.Level = level;
            target.Exp = exp;
            target.Break = tier;
            if (level >= 50)
            {
                InventoryFlags.RepairNextUniqueUid(player);
                unlocked = await WeaponPartUnlockService.GrantForWeaponAsync(player, target);
                if (unlocked != null)
                {
                    WeaponPartUnlockService.RecordOwned(player, unlocked.TemplateId, sync);
                    sync.Items.Add(unlocked.ToProto());
                }
            }
            sync.Items.Add(bag.VisibleWeapon(target));
            // An entirely detached model can be used for an in-memory simulation.
            saved = player.Connection == null && DatabaseHelper.sqlSugarScope == null ||
                CommunityStore.Transaction(() => DatabaseHelper.TrySaveDatabaseType(bag) &&
                DatabaseHelper.TrySaveDatabaseType(player.Data));
            return saved ? sync : null;
        }
        finally
        {
            if (!saved)
            {
                if (unlocked != null) bag.Items.Remove(unlocked.UniqueId);
                (target.Level, target.Exp, target.Break, bag.NextUniqueUid) = prior;
                foreach (var (item, count) in stock)
                {
                    item.ItemCount = count;
                    if (item is GameWeaponInfo gun) bag.Weapons[item.UniqueId] = gun;
                    else bag.Items[item.UniqueId] = item;
                }
                attrs.RemoveRange(values.Length, attrs.Count - values.Length);
                for (var i = 0; i < values.Length; i++) attrs[i].Val = values[i];
            }
        }
    }
}
