using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database.Inventory;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Game.Support;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.SupporterCard;

[CallGSApi("SupporterCard_Upgrade")]
internal sealed class SupporterCard_Upgrade : OfflineImmediateAction
{
    internal override string ResponseApi(string api) => "Logistics_Upgrade";

    internal override (JsonNode Payload, NtfSyncPlayer? Sync) Apply(PlayerInstance player, string api, JsonNode? args)
    {
        var bag = player.InventoryManager.InventoryData;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var targetId = Value(args, "Id");
        if (args is not JsonObject request || request["tbMaterials"] is not JsonArray { Count: > 0 } materials ||
            targetId == 0 || !bag.SupportCards.TryGetValue(targetId, out var target) || target.UniqueId != targetId ||
            target.ItemCount != 1 || InventoryExpiry.Expired(target, now) ||
            Template(target) is not { IsClosed: false } template || target.Level >= template.MaxLevel)
            return (Error(), null);

        var chosen = new Dictionary<BaseGameItemInfo, uint>();
        ulong experience = target.Exp, silver = 0;
        foreach (var row in materials)
        {
            var id = Value(row, "Id");
            var count = Value(row, "Num");
            if (id == 0 || count == 0 || id == target.UniqueId ||
                InventoryFlags.Find(bag, id) is not { } item || item.UniqueId != id || InventoryFlags.Protected(item) ||
                InventoryExpiry.Expired(item, now) || (ulong)chosen.GetValueOrDefault(item) + count > item.ItemCount)
                return (Error("tip.material_not_enough"), null);

            // LogisUp:GetCostExp includes the selected card's accumulated and current experience.
            if (item is GameSupportCardInfo card)
            {
                if (count != 1 || card.ItemCount != 1 || bag.SupportCards.GetValueOrDefault(id) != card ||
                    chosen.ContainsKey(card) || InventoryFlags.Equipped(player, id) ||
                    SupportAffixStateService.HasAffix(card, SupportAffixStateService.PendingInitialAffixSlot) ||
                    SupportAffixStateService.HasAffix(card, SupportAffixStateService.PendingMaxAffixSlot) ||
                    Template(card) is not { IsClosed: false } source || card.Level > source.MaxLevel ||
                    !GameData.RecycleData.TryGetValue(source.RecycleID, out var recycle) ||
                    !decimal.TryParse(recycle.RecycleRatio?.ToString(), out var ratio) || ratio < 0)
                    return (Error(), null);
                uint.TryParse(recycle.RecycleBase?.ToString(), out var baseExp);
                ulong past = baseExp;
                for (uint l = 1; l < card.Level; l++) past += Need(source, l);
                experience += (ulong)source.ProvideExp + card.Exp + (ulong)decimal.Floor(past * ratio);
                silver += source.ConsumeGold;
            }
            else
            {
                if (bag.Items.GetValueOrDefault(id) != item || !GameData.SuppliesData.TryGetValue(item.TemplateId, out var supply) ||
                    supply.Detail != 3 || supply.ProvideExp == 0) return (Error(), null);
                experience += (ulong)supply.ProvideExp * count;
                silver += (ulong)supply.ConsumeGold * count;
            }
            if (experience > uint.MaxValue || silver > uint.MaxValue) return (Error(), null);
            chosen[item] = chosen.GetValueOrDefault(item) + count;
        }

        var old = Math.Max(1u, target.Level);
        var level = old;
        while (level < template.MaxLevel)
        {
            var need = Need(template, level);
            if (need == 0) return (Error(), null);
            if (experience < need) break;
            experience -= need;
            level++;
        }

        // Resolve the last affix before spending, including older cards with a missing initial slot.
        var finalSlot = template.TotalAffixCount;
        (uint AffixId, uint Tier) unlocked = default;
        if (level == template.MaxLevel && !SupportAffixStateService.HasAffix(target, finalSlot))
        {
            if (template.AffixPool.Count < finalSlot) return (Error(), null);
            unlocked = SupportAffixService.GenerateRandomAffix(template.AffixPool[finalSlot - 1]);
            if (unlocked.AffixId == 0 || unlocked.Tier == 0) return (Error(), null);
        }

        // Spending and leveling also update daily, season and achievement counters. These
        // paths edit values in place or append new attributes. Preserve their existing objects.
        var attrs = player.Data.Attrs;
        var values = attrs.Select(a => a.Val).ToArray();
        var stock = chosen.Keys.Select(item => (Item: item, Count: item.ItemCount)).ToArray();
        var prior = (target.Level, target.Exp, Affixes: target.Affixs.ToList());
        var saved = false;
        try
        {
            var sync = new NtfSyncPlayer();
            if (!RewardGrant.TryConsumeCash(player, sync, 3, (uint)silver)) return (Error("tip.gold_not_enough"), null);
            foreach (var (item, count) in chosen)
            {
                if (item is GameSupportCardInfo)
                {
                    bag.SupportCards.Remove(item.UniqueId);
                    item.ItemCount = 0;
                    sync.Items.Add(item.ToProto());
                }
                else if (!RewardGrant.TryConsumeItem(player, sync, item, count)) return (Error(), null);
            }

            target.Level = level;
            target.Exp = level == template.MaxLevel ? 0 : (uint)experience;
            if (unlocked.AffixId != 0)
                SupportAffixStateService.SetAffix(target, finalSlot, unlocked.AffixId, unlocked.Tier);
            sync.Items.Add(target.ToProto());
            if (level > old)
            {
                OfflineActivityQuests.RecordEvent(player, sync, 44, 0, level - old);
                OfflineActivityQuests.RecordSevenDayInventory(player, sync);
            }
            saved = SupporterCardAffixShared.Commit(player, changedPlayer: true);
            return saved ? (new JsonObject(), sync) : (Error(), null);
        }
        finally
        {
            if (!saved)
            {
                (target.Level, target.Exp, target.Affixs) = prior;
                foreach (var (item, count) in stock)
                {
                    item.ItemCount = count;
                    if (item is GameSupportCardInfo card) bag.SupportCards[item.UniqueId] = card;
                    else bag.Items[item.UniqueId] = item;
                }
                attrs.RemoveRange(values.Length, attrs.Count - values.Length);
                for (var i = 0; i < values.Length; i++) attrs[i].Val = values[i];
            }
        }
    }

    private static SupportCardExcel? Template(GameSupportCardInfo card) =>
        GameData.SupportCardData.FirstOrDefault(x => x.TemplateId == card.TemplateId);

    private static uint Need(SupportCardExcel template, uint level) =>
        !GameData.UpgradeExpData.TryGetValue((int)level, out var row) ? 0 :
            template.Color == 5 ? row.SSRSusNeedExp : row.SusNeedExp;
}
