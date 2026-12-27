using System.Collections.Concurrent;
using MikuSB.Data;
using MikuSB.Database;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Community;

// Limit automatic claims to rewards whose exact credited amounts can be checked.
// Unsupported rewards stay in the inbox. Never mark a partially granted mail as received.
internal static class MailAward
{
    private static readonly ConcurrentDictionary<string, HashSet<ulong>> ClosedSupplies = new();

    internal static bool ValidItem(SimpleItem item) =>
        item.G is > 0 and <= ushort.MaxValue && item.D <= ushort.MaxValue &&
        item.P <= ushort.MaxValue && item.L <= ushort.MaxValue && item.Count > 0;

    private static SimpleItem FromRow(uint[] row) => new()
    {
        G = row[0], D = row[1], P = row[2], L = row[3], Count = row.Length == 5 ? row[4] : 1
    };

    private static bool Expand(PlayerInstance player, SimpleItem item, List<SimpleItem> rewards, Random roll, int depth = 0)
    {
        if (!ValidItem(item) || rewards.Count >= 512) return false;
        var template = GameResourceTemplateId.FromGdpl(item.G, item.D, item.P, item.L);
        if (item.G == 1)
        {
            var existing = player.CharacterManager.GetCharacter(template);
            if (item.Count != 1 || existing is { Expiration: > 0 }) return false;
            if (existing != null || rewards.Any(r => r.G == 1 && r.D == item.D && r.P == item.P && r.L == item.L))
            {
                if (MailEquipment.Character(item)?.SameConvert is not { Count: > 0 } conversions) return false;
                foreach (var row in conversions)
                {
                    if (row is not [5, > 0, > 0, > 0, > 0] ||
                        !Expand(player, FromRow(row.Select(n => (uint)n).ToArray()), rewards, roll, depth)) return false;
                }
                return true;
            }
        }
        if (item.G != 4 || !GameData.OtherItemData.TryGetValue(template, out var config) ||
            config is not { UseMode: 1, LuaType: "itembox" })
        {
            rewards.Add(item);
            return true;
        }
        if (config.IsClosed || depth >= 4 || !GameData.ItemBoxes.TryGetValue(config.Param1, out var rows) ||
            rows.Count == 0) return false;
        var expiry = InventoryExpiry.ExpiresAt(config.Expiration, DateTimeOffset.UtcNow);
        if (expiry != 0 && expiry <= DateTimeOffset.UtcNow.ToUnixTimeSeconds()) return false;
        var kind = rows[0].ObtainType;
        if (kind is not ("Fix" or "Random" or "Prob") || rows.Any(r => r.ObtainType != kind)) return false;
        if (kind is "Random" or "Prob")
        {
            // Only auto-open a weighted box when every possible result can be accounted for.
            if (item.Count > (config.GMnum > 0 ? config.GMnum : 99999u) ||
                rows.Any(r => r.Weight is null or < 0 or > 10000) || !rows.Any(r => r.Weight > 0)) return false;
            foreach (var option in rows.Where(r => r.Weight > 0))
            {
                var candidate = FromRow(option.GDPLN);
                if (!ValidItem(candidate) || !Check(player, candidate, out _, out _)) return false;
            }
        }
        var contents = ItemBoxRewards.Resolve(config.Param1, item.Count, random: roll);
        if (contents == null || contents.Count == 0 && kind != "Prob") return false;
        foreach (var row in contents)
            if (!Expand(player, FromRow(row), rewards, roll, depth + 1)) return false;
        return true;
    }

    private static uint Balance(PlayerInstance player, uint currency) => currency == 4
        ? player.Data.Vigor
        : player.Data.Attrs.FirstOrDefault(a => a.Gid == 1 && a.Sid == currency * 2 + 1)?.Val ?? 0;

    private static bool Check(PlayerInstance player, SimpleItem item, out uint currency, out uint units)
    {
        currency = units = 0;
        var template = GameResourceTemplateId.FromGdpl(item.G, item.D, item.P, item.L);
        if (item.G == 5 && GameData.SuppliesData.TryGetValue(template, out var supplies))
            return item.Count <= InventoryManager.GetSuppliesMaxCount(supplies) &&
                !ClosedSupplies.GetOrAdd(OfflineActivityState.ResourceRoot, static _ =>
                    LocalTables.Rows("item/templates/suplies").Where(r => LocalTables.Value(r, "Close") > 0)
                        .Select(r => GameResourceTemplateId.FromGdpl(LocalTables.Value(r, "Genre"),
                            LocalTables.Value(r, "Detail"), LocalTables.Value(r, "Particular"), LocalTables.Value(r, "Level")))
                        .ToHashSet()).Contains(template);
        if (item.G != 4) return MailEquipment.CanGrant(item, template);
        if (!GameData.OtherItemData.TryGetValue(template, out var config))
        {
            currency = RewardGrant.CashId(template);
            units = item.Count;
            return currency != 0 && units <= uint.MaxValue - Balance(player, currency);
        }
        if (config.IsClosed) return false;
        var expiry = InventoryExpiry.ExpiresAt(config.Expiration, DateTimeOffset.UtcNow);
        if (expiry != 0 && expiry <= DateTimeOffset.UtcNow.ToUnixTimeSeconds()) return false;
        if (config.UseMode == 2 || config.LuaType == "riki_souvenir_box")
            return item.Count <= (config.GMnum > 0 ? config.GMnum : 99999u);
        if (config is { UseMode: 1, LuaType: "playerexp_box" or "fishexp_box", Param1: > 0 })
        {
            var exp = (ulong)config.Param1 * item.Count;
            var current = config.LuaType == "fishexp_box"
                ? player.Data.Attrs.FirstOrDefault(a => a.Gid == 32 && a.Sid == 1)?.Val ?? 0
                : 0;
            return exp <= uint.MaxValue - current;
        }
        currency = config.LuaType switch
        {
            "money_box" => 1,
            "gold_box" => 2,
            "silver_box" => 3,
            "vigor_box" => 4,
            "cashbox" => config.Param1,
            "sevenDay_Box1" => OfflineSevenDay.PointCurrency,
            _ => 0
        };
        if (currency is 0 or > ushort.MaxValue || config.Param1 == 0) return false;
        var unit = config.LuaType == "cashbox" ? Math.Max(1u, config.Param2) : config.Param1;
        var quantity = (ulong)unit * item.Count;
        if (quantity > uint.MaxValue - Balance(player, currency)) return false;
        units = (uint)quantity;
        return true;
    }

    private static Random Roll(Mail mail) =>
        new(unchecked((int)(mail.Mid * 397 ^ (mail.Mid >> 32) ^ mail.Pid * 31 ^ mail.Time)));

    internal static bool CanDeliver(PlayerInstance player, Mail mail)
    {
        var rewards = new List<SimpleItem>();
        var roll = Roll(mail);
        return mail.Attachments.All(item => Expand(player, item, rewards, roll)) &&
            rewards.Where(item => item.G is not (4 or 5)).Sum(item => (long)item.Count) <= 64 &&
            rewards.All(item => Check(player, item, out _, out _));
    }

    internal static async Task<NtfSyncPlayer?> Grant(PlayerInstance player, Mail mail,
        Action markReceived, uint? slot)
    {
        if (mail.Attachments.Count == 0) return null;
        // A full bag or a failed commit must not let the same letter reroll on retry.
        var roll = Roll(mail);
        var rewards = new List<SimpleItem>();
        foreach (var attachment in mail.Attachments)
            if (!Expand(player, attachment, rewards, roll)) return null;
        // A valid Prob box can legitimately have no drops. Still commit its one receipt.
        var bag = player.InventoryManager.InventoryData;
        var next = bag.NextUniqueUid;
        var roster = player.CharacterManager.CharacterData;
        var nextCharacter = roster.NextCharacterGuid;
        var oldCharacterCount = roster.Characters.Count;
        var (oldVigor, oldLevel, oldExp) = (player.Data.Vigor, player.Data.Level, player.Data.Exp);
        var oldLedger = slot is { } index ? CommunityStore.GetSlot(player, index) : null;
        var equipment = rewards.Any(i => i.G is 1 or 2 or 3);
        // Equipment and player levels may advance quests or cross a daily boundary. Capture
        // their previous values as well as cash, fishing experience and souvenir flags.
        bool Tracked(uint group) => equipment || group is 1 or 2 or 7 or 32 or 103;
        var oldAttrs = new Dictionary<(uint, uint), uint>();
        foreach (var attr in player.Data.Attrs)
            if (Tracked(attr.Gid) && !oldAttrs.TryAdd((attr.Gid, attr.Sid), attr.Val)) return null;
        var oldCounts = new Dictionary<uint, uint>();
        var sync = new NtfSyncPlayer();
        uint gear = 0, supports = 0;
        var saved = false;
        try
        {
            foreach (var item in rewards)
            {
                if (!Check(player, item, out var currency, out var amount)) return null;
                if (currency > 0)
                {
                    RewardGrant.GrantCash(player, sync, currency, amount);
                    continue;
                }

                var id = GameResourceTemplateId.FromGdpl(item.G, item.D, item.P, item.L);
                if (item.G is not (4 or 5))
                {
                    gear += item.Count;
                    if (gear > 64 || !await MailEquipment.Grant(player, sync, item, id, roll)) return null;
                    if (item.G == 3) supports += item.Count;
                    continue;
                }
                if (item.G == 4 && GameData.OtherItemData.TryGetValue(id, out var box) &&
                    box is { UseMode: 1, LuaType: "playerexp_box" or "fishexp_box" })
                {
                    var level = player.Data.Level;
                    var exp = player.Data.Exp;
                    await RewardGrant.GrantAsync(player, sync, [item.G, item.D, item.P, item.L, item.Count]);
                    if (box.LuaType == "playerexp_box" && player.Data.Level == level && player.Data.Exp == exp)
                        return null;
                    continue;
                }
                if (bag.NextUniqueUid is 0 or uint.MaxValue || InventoryFlags.Find(bag, bag.NextUniqueUid) != null ||
                    player.CharacterManager.GetCharacterByGUID(bag.NextUniqueUid) != null)
                    return null;
                var before = new Dictionary<uint, uint>();
                foreach (var (uid, stack) in bag.Items)
                {
                    if (stack.TemplateId != id) continue;
                    // A legacy stack with a mismatched ID cannot be credited or rolled back by its wire ID.
                    if (uid == 0 || uid != stack.UniqueId) return null;
                    before.Add(uid, stack.ItemCount);
                    oldCounts.TryAdd(uid, stack.ItemCount);
                }
                var previousItems = sync.Items.Count;
                await RewardGrant.GrantAsync(player, sync, [item.G, item.D, item.P, item.L, item.Count]);
                if (sync.Items.Count != previousItems + 1 ||
                    !bag.Items.TryGetValue((uint)sync.Items[^1].Id, out var awarded) || awarded.TemplateId != id ||
                    awarded.ItemCount != (ulong)before.GetValueOrDefault(awarded.UniqueId) + item.Count) return null;
            }
            if (supports > 0) OfflineActivityQuests.RecordEvent(player, sync, 3, 3, supports);
            if (equipment) OfflineActivityQuests.RecordSevenDayInventory(player, sync);
            markReceived();
            saved = CommunityStore.Transaction(() => DatabaseHelper.TrySaveDatabaseType(player.Data) &&
                (sync.Items.Count == 0 || DatabaseHelper.TrySaveDatabaseType(bag)) &&
                (roster.Characters.Count == oldCharacterCount || DatabaseHelper.TrySaveDatabaseType(roster)));
            return saved ? sync : null;
        }
        finally
        {
            if (!saved)
            {
                if (slot is { } rollbackSlot) CommunityStore.Restore(player, rollbackSlot, oldLedger);
                (player.Data.Vigor, player.Data.Level, player.Data.Exp) = (oldVigor, oldLevel, oldExp);
                player.Data.Attrs.RemoveAll(a => Tracked(a.Gid) && !oldAttrs.ContainsKey((a.Gid, a.Sid)));
                foreach (var a in player.Data.Attrs)
                    if (oldAttrs.TryGetValue((a.Gid, a.Sid), out var old)) a.Val = old;
                foreach (var (uid, count) in oldCounts) bag.Items[uid].ItemCount = count;
                for (var uid = next; uid < bag.NextUniqueUid; uid++)
                {
                    bag.Items.Remove(uid);
                    bag.Weapons.Remove(uid);
                    bag.SupportCards.Remove(uid);
                    bag.Skins.Remove(uid);
                }
                bag.NextUniqueUid = next;
                roster.Characters.RemoveRange(oldCharacterCount, roster.Characters.Count - oldCharacterCount);
                roster.NextCharacterGuid = nextCharacter;
            }
        }
    }
}
