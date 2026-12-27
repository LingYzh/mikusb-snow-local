using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Database;
using MikuSB.Database.Character;
using MikuSB.Database.Inventory;
using MikuSB.Database.Lineup;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.Girl;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Game.Activity;

internal sealed partial class OfflineLimitedTrial
{
    internal List<LineupDataInfo> ChangedTeams { get; } = [];

    internal async Task<Dictionary<string, JsonArray>> Recycle(long now)
    {
        if (Read(1) != 1 || Read(2) != 0) return [];
        var state = OfflineState.Read<Dictionary<uint, Trial>>(player, Ledger).GetValueOrDefault(id) ?? new Trial();
        var cards = TrialCards().Where(c => c.Expiration <= now).ToArray();
        var weapons = TrialWeapons(state).Where(i => InventoryExpiry.Expired(i, now)).ToArray();
        var logistics = TrialSupports().Where(i => InventoryExpiry.Expired(i, now)).ToArray();
        if (cards.Length + weapons.Length + logistics.Length == 0) return [];
        var payouts = new Dictionary<string, List<uint[]>>();
        if (cards.Length != 0)
        {
            var config = GameData.CardData.Values.FirstOrDefault(c => c.Detail == role[1] && c.Particular == role[2]);
            if (config == null) return [];
            var rewards = payouts["Limited_Back_Resource_Role"] = [];
            foreach (var card in cards)
            {
                if (card.Exp < 0 || !RefundGrowth(rewards, "Card", card.Level, (uint)card.Exp, config.Color == 5)) return [];
                if (!card.Spines.Any(n => (n & 511) != 0)) continue;
                if (!GameData.SpineData.TryGetValue(config.SpineId, out var spine)) return [];
                var copy = new CharacterInfo { Spines = [.. card.Spines] };
                var branch = SpineStrData.Read(player, role[1])?.GetValueOrDefault(role[2].ToString())?.Ns ?? 0;
                var reset = new SpineProgression(copy, spine, new SpineStrData { Ns = branch });
                if (!reset.TryReset(out var materials)) return [];
                foreach (var row in materials) rewards.Add([row[0], row[1], 1, row[3], row[4]]);
            }
        }
        if (weapons.Length != 0)
        {
            var rewards = payouts["Limited_Back_Resource_Weapon"] = [];
            foreach (var item in weapons)
            {
                var config = GameData.WeaponData.Values.FirstOrDefault(row =>
                    GameResourceTemplateId.FromGdpl(row.Genre, row.Detail, row.Particular, row.Level) == item.TemplateId);
                if (config == null || !RefundGrowth(rewards, "Weapon", item.Level, item.Exp, config.Color == 5)) return [];
                // The local weapon handler charges GetItems(nextBreak). Skip the initial
                // tier and price the corresponding paid tiers, not the previous ones.
                if (item.Break <= config.InitBreak) continue;
                if (rule["WeaponBreak"] is not JsonArray costs || item.Break > costs.Count) return [];
                for (var tier = config.InitBreak + 1; tier <= item.Break; tier++)
                {
                    if (item.UniqueId == state.DefaultWeapon)
                    {
                        // The ordinary starting weapon has its own materials, not the
                        // limited five-star weapon's refund bundle.
                        if (!GameData.BreakData.TryGetValue(config.BreakMatID, out var table)) return [];
                        rewards.AddRange(table.GetItems(tier).Select(row => row.Select(i => (uint)i).ToArray()));
                    }
                    else if (costs[(int)tier - 1] is JsonArray rows)
                        rewards.AddRange(rows.Select(Numbers));
                    else return [];
                }
            }
        }
        if (logistics.Length != 0)
        {
            var rewards = payouts["Limited_Back_Resource_Support"] = [];
            foreach (var item in logistics)
            {
                var config = GameData.SupportCardData.FirstOrDefault(row =>
                    GameResourceTemplateId.FromGdpl(row.Genre, row.Detail, row.Particular, row.Level) == item.TemplateId);
                if (config == null || !RefundGrowth(rewards, "Support", item.Level, item.Exp, config.Color == 5)) return [];
            }
        }

        // Finish pricing all refunds before deleting a single temporary object.
        if (payouts.Values.SelectMany(rows => rows).Any(row => row.Length is not (4 or 5) ||
            row[0] == 5 && !GameData.SuppliesData.ContainsKey(GameResourceTemplateId.FromGdpl(row)) ||
            row[0] == 4 && !GameData.OtherItemData.ContainsKey(GameResourceTemplateId.FromGdpl(row)))) return [];
        foreach (var card in cards)
        {
            Cards.Remove(card);
            card.Count = 0;
            sync.Items.Add(card.ToProto());
        }
        foreach (var item in weapons)
        {
            Inventory.Weapons.Remove(item.UniqueId);
            item.ItemCount = 0;
            sync.Items.Add(item.ToProto());
        }
        foreach (var item in logistics)
        {
            Inventory.SupportCards.Remove(item.UniqueId);
            item.ItemCount = 0;
            sync.Items.Add(item.ToProto());
        }
        RepairEquipment(cards, weapons, logistics);
        foreach (var items in payouts.Values) await RewardGrant.GrantManyAsync(player, sync, items);
        if (!TrialCards().Any() && !TrialWeapons(state).Any() && !TrialSupports().Any()) Flag(2);
        return payouts.ToDictionary(kv => kv.Key, kv => RewardGrant.ToAwardArray(kv.Value));
    }

    private void RepairEquipment(CharacterInfo[] cards, GameWeaponInfo[] weapons, GameSupportCardInfo[] logistics)
    {
        if (cards.Length > 0)
        {
            foreach (var item in Inventory.Weapons.Values)
                if (cards.Any(c => c.Guid == item.EquipAvatarId)) item.EquipAvatarId = 0;
        }
        foreach (var card in Cards)
        {
            var changed = false;
            if (weapons.Any(i => i.UniqueId == card.WeaponUniqueId))
            {
                var config = GameData.CardData.Values.FirstOrDefault(c =>
                    GameResourceTemplateId.FromGdpl(c.Genre, c.Detail, c.Particular, c.Level) == card.TemplateId);
                var basic = config == null ? 0 : GameResourceTemplateId.FromGdpl(config.DefaultWeaponGPDL);
                var replacement = Inventory.Weapons.Values.FirstOrDefault(w => w.TemplateId == basic &&
                    w.Expiration == 0 && w.EquipAvatarId == 0 && Cards.All(c => c.WeaponUniqueId != w.UniqueId));
                card.WeaponUniqueId = replacement?.UniqueId ?? 0;
                if (replacement != null) replacement.EquipAvatarId = card.Guid;
                changed = true;
            }
            foreach (var (slot, uid) in card.SupportSlots.ToArray())
                if (logistics.Any(i => i.UniqueId == uid)) changed |= card.SupportSlots.Remove(slot);
            if (changed) sync.Items.Add(card.ToProto());
        }
        if (cards.Length == 0 || player.LineupManager == null) return;
        foreach (var team in player.LineupManager.LineupData.LineupInfo.Values)
        {
            uint[] before = [team.Member1, team.Member2, team.Member3];
            if (!cards.Any(c => before.Contains(c.Guid))) continue;
            var members = before.Where(uid => uid != 0 && !cards.Any(c => c.Guid == uid)).ToList();
            if (members.Count == 0 && Cards.FirstOrDefault(c => c.Expiration == 0) is { } fallback)
                members.Add(fallback.Guid);
            team.Member1 = members.ElementAtOrDefault(0);
            team.Member2 = members.ElementAtOrDefault(1);
            team.Member3 = members.ElementAtOrDefault(2);
            ChangedTeams.Add(team);
        }
        if (ChangedTeams.Count != 0) DatabaseHelper.SaveDatabaseType(player.LineupManager.LineupData);
    }

    private bool RefundGrowth(List<uint[]> rows, string type, uint level, uint exp, bool rare)
    {
        ulong total = exp;
        if (level > GameData.UpgradeExpData.Count + 1) return false;
        for (int i = 1; i < level; i++)
        {
            if (!GameData.UpgradeExpData.TryGetValue(i, out var table)) return false;
            total += type switch
            {
                "Card" => rare ? table.SSRCardNeedExp : table.CardNeedExp,
                "Support" => rare ? table.SSRSusNeedExp : table.SusNeedExp,
                _ => rare ? table.SSRWeaponNeedExp : table.WeaponNeedExp
            };
        }
        if (total == 0) return true;
        if (total > uint.MaxValue || rule["SilverBuck_" + type] is not JsonArray { Count: 2 } silver ||
            Numbers(silver[0]) is not [var g, var d, var p, var l] || silver[1] is not JsonValue cost ||
            !cost.TryGetValue<uint>(out var rate) || rate == 0 ||
            rule["Exp_" + type] is not JsonArray { Count: > 0 } materials) return false;
        var cash = (total + rate - 1) / rate;
        for (var index = 0; index < materials.Count && total > 0; index++)
        {
            var tuple = Numbers(materials[index]);
            if (tuple.Length != 4 || !GameData.SuppliesData.TryGetValue(GameResourceTemplateId.FromGdpl(tuple), out var item) ||
                item.ProvideExp == 0) return false;
            var amount = total / item.ProvideExp;
            total %= item.ProvideExp;
            if (index + 1 == materials.Count && total > 0)
            {
                amount++;
                cash += (item.ProvideExp - total + rate - 1) / rate;
            }
            if (amount != 0) rows.Add([.. tuple, (uint)amount]);
        }
        if (cash > uint.MaxValue) return false;
        rows.Add([g, d, p, l, (uint)cash]);
        return true;
    }
}
