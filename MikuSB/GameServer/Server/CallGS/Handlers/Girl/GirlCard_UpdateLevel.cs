using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.Database.Inventory;
using MikuSB.Enums.Item;
using MikuSB.Proto;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Girl;

[CallGSApi("GirlCard_UpdateLevel")]
public class GirlCard_UpdateLevel : ICallGSHandler
{
    private const uint CashGroupId = 1;
    private const uint SilverMoneyType = 3;
    private const uint SilverSid = SilverMoneyType * 2 + 1;
    private const uint RoleMaxLevel = 80;

    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var player = connection.Player!;
        GirlCardUpdateLevelParam? req;
        try { req = JsonSerializer.Deserialize<GirlCardUpdateLevelParam>(param); }
        catch (JsonException) { req = null; }
        if (req == null || req.Id <= 0 || req.Materials == null || req.Materials.Count == 0)
        {
            await CallGSRouter.SendScript(connection, "GirlCard_UpdateLevel", "{\"sErr\":\"error.BadParam\"}");
            return;
        }

        var card = PresentationChange.Card(player, (uint)req.Id);
        if (card == null || (req.BeforeLevel != null || req.BeforeExp != null) &&
            (req.BeforeLevel != card.Level || req.BeforeExp != Math.Max(0, card.Exp)))
        {
            await CallGSRouter.SendScript(connection, "GirlCard_UpdateLevel", "{\"sErr\":\"error.BadParam\"}");
            return;
        }

        var cardTemplate = GameData.CardData.Values.FirstOrDefault(x =>
            GameResourceTemplateId.FromGdpl(x.Genre, x.Detail, x.Particular, x.Level) == card.TemplateId);
        if (cardTemplate == null)
        {
            await CallGSRouter.SendScript(connection, "GirlCard_UpdateLevel", "{\"sErr\":\"error.BadParam\"}");
            return;
        }

        var levelCap = GetCardLevelCap(player.Data.Level, cardTemplate.LevelLimitID);
        if (levelCap == 0)
        {
            levelCap = card.Level;
        }

        if (card.Level >= levelCap || card.Level >= RoleMaxLevel)
        {
            await CallGSRouter.SendScript(connection, "GirlCard_UpdateLevel", "{\"sErr\":\"tip.card_max_level\"}");
            return;
        }

        var requestedMaterials = new Dictionary<uint, uint>();
        foreach (var row in req.Materials)
        {
            if (row == null || row.Id <= 0 || row.Num == 0 ||
                row.Num > uint.MaxValue - requestedMaterials.GetValueOrDefault((uint)row.Id))
            {
                await CallGSRouter.SendScript(connection, "GirlCard_UpdateLevel", """{"sErr":"error.BadParam"}""");
                return;
            }
            requestedMaterials[(uint)row.Id] = requestedMaterials.GetValueOrDefault((uint)row.Id) + row.Num;
        }

        ulong totalExp = 0;
        ulong totalSilverCost = 0;
        foreach (var (itemId, count) in requestedMaterials)
        {
            var item = player.InventoryManager.GetNormalItem(itemId);
            if (!PresentationChange.Owns(item, ItemTypeEnum.TYPE_SUPPLIES) || item!.ItemCount < count || InventoryFlags.Protected(item))
            {
                await CallGSRouter.SendScript(connection, "GirlCard_UpdateLevel", "{\"sErr\":\"tip.material_not_enough\"}");
                return;
            }

            if (!GameData.SuppliesData.TryGetValue(item.TemplateId, out var supplies) ||
                supplies is not { Genre: 5, Detail: 1, Particular: 1, Level: >= 1 and <= 4, ProvideExp: > 0 })
            {
                await CallGSRouter.SendScript(connection, "GirlCard_UpdateLevel", "{\"sErr\":\"error.BadParam\"}");
                return;
            }

            totalExp += (ulong)supplies.ProvideExp * count;
            totalSilverCost += (ulong)supplies.ConsumeGold * count;
        }

        var silverAttr = player.Data.Attrs.FirstOrDefault(x => x.Gid == CashGroupId && x.Sid == SilverSid);
        if (silverAttr == null || silverAttr.Val < totalSilverCost)
        {
            await CallGSRouter.SendScript(connection, "GirlCard_UpdateLevel", "{\"sErr\":\"tip.material_not_enough\"}");
            return;
        }

        var oldLevel = card.Level;
        var (newLevel, newExp) = ApplyCardExp(card.Level, card.Exp, totalExp, levelCap);
        if (newExp > int.MaxValue)
        {
            await CallGSRouter.SendScript(connection, "GirlCard_UpdateLevel", """{"sErr":"error.BadParam"}""");
            return;
        }
        var syncItems = new List<Item>();
        using var receipt = new CardProgressReceipt(player, card);
        foreach (var (itemId, count) in requestedMaterials)
        {
            var item = player.InventoryManager.GetNormalItem(itemId)!;
            receipt.Watch(item);
            item.ItemCount -= count;

            if (item.ItemCount == 0)
            {
                player.InventoryManager.InventoryData.Items.Remove(item.UniqueId);
                syncItems.Add(BuildRemovedProto(item));
            }
            else
            {
                syncItems.Add(item.ToProto());
            }
        }

        silverAttr.Val -= checked((uint)totalSilverCost);

        card.Level = newLevel;
        card.Exp = checked((int)newExp);
        syncItems.Add(card.ToProto());

        var sync = new NtfSyncPlayer();
        if (newLevel > oldLevel)
        {
            OfflineActivityQuests.RecordEvent(player, sync, 21, 0, newLevel - oldLevel);
            OfflineActivityQuests.RecordSevenDayInventory(player, sync);
        }
        OfflineActivityQuests.RecordEvent(player, sync, 4, 3, (uint)totalSilverCost);
        if (!receipt.Commit())
        {
            await CallGSRouter.SendScript(connection, "GirlCard_UpdateLevel", """{"sErr":"error.BadParam"}""");
            return;
        }
        sync.Items.AddRange(syncItems);
        sync.Custom[player.ToPackedAttrKey(CashGroupId, SilverSid)] = silverAttr.Val;
        sync.Custom[player.ToShiftedAttrKey(CashGroupId, SilverSid)] = silverAttr.Val;

        await CallGSRouter.SendScript(connection, "GirlCard_UpdateLevel", "null", sync);
    }

    private static Item BuildRemovedProto(BaseGameItemInfo item)
    {
        var proto = item.ToProto();
        proto.Count = 0;
        return proto;
    }

    private static uint GetCardLevelCap(uint playerLevel, int levelLimitId)
    {
        var limits = LoadCardLevelLimit(levelLimitId);
        if (limits.Count == 0)
            return 0;

        uint nearestAccountLevel = 0;
        uint nearestCardLevel = 0;

        foreach (var (accountLevel, cardLevel) in limits)
        {
            if (accountLevel < playerLevel)
            {
                nearestAccountLevel = accountLevel;
                nearestCardLevel = cardLevel;
                continue;
            }

            if (accountLevel == playerLevel)
                return Math.Min(cardLevel, RoleMaxLevel);

            var distance = accountLevel - nearestAccountLevel;
            if (distance == 0)
                return Math.Min(cardLevel, RoleMaxLevel);

            var percent = (playerLevel - nearestAccountLevel) / (double)distance;
            var interpolated = (uint)Math.Floor(nearestCardLevel + ((cardLevel - nearestCardLevel) * percent));
            return Math.Min(interpolated, RoleMaxLevel);
        }

        return Math.Min(nearestCardLevel, RoleMaxLevel);
    }

    private static List<(uint AccountLevel, uint CardLevel)> LoadCardLevelLimit(int levelLimitId)
    {
        var row = LocalTables.Rows("item/level_limit").FirstOrDefault(x =>
            LocalTables.Value(x, "ID") == levelLimitId && LocalTables.Value(x, "Type") == 1);
        var result = new List<(uint AccountLevel, uint CardLevel)>();
        if (row?["Limit"] is JsonObject limits)
            foreach (var (key, value) in limits)
                if (uint.TryParse(key, out var account) && uint.TryParse(value?.ToString(), out var level))
                    result.Add((account, level));
        result.Sort((a, b) => a.AccountLevel.CompareTo(b.AccountLevel));
        return result;
    }

    private static (uint Level, ulong Exp) ApplyCardExp(uint level, int currentExp, ulong addedExp, uint levelCap)
    {
        var destLevel = level == 0 ? 1u : level;
        var destExp = (ulong)Math.Max(0, currentExp) + addedExp;

        if (levelCap > 0 && destLevel >= levelCap)
            return (destLevel, destExp);

        while (destLevel < RoleMaxLevel)
        {
            var needExp = GetCardNeedExp(destLevel);
            if (needExp == 0 || destExp < needExp)
                break;

            destExp -= needExp;
            destLevel++;

            if (levelCap > 0 && destLevel >= levelCap)
                return (levelCap, destExp);
        }

        return (destLevel, destExp);
    }

    private static uint GetCardNeedExp(uint currentLevel)
    {
        if (GameData.UpgradeExpData.TryGetValue((int)currentLevel, out var row))
            return row.CardNeedExp;

        return 0;
    }
}

internal sealed class GirlCardUpdateLevelParam
{
    // Optional for unmodified clients. A retry can otherwise consume another batch without levelling up.
    [JsonPropertyName("nBeforeLevel")]
    public uint? BeforeLevel { get; set; }

    [JsonPropertyName("nBeforeExp")]
    public int? BeforeExp { get; set; }

    [JsonPropertyName("Id")]
    public int Id { get; set; }

    [JsonPropertyName("tbMaterials")]
    public List<GirlCardLevelMaterial> Materials { get; set; } = [];
}

internal sealed class GirlCardLevelMaterial
{
    [JsonPropertyName("Id")]
    public int Id { get; set; }

    [JsonPropertyName("Num")]
    public uint Num { get; set; }
}
