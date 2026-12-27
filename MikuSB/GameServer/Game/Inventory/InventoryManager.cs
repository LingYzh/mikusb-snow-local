using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database;
using MikuSB.Database.Inventory;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Weapon;
using MikuSB.GameServer.Game.Support;
using MikuSB.GameServer.Server.Packet.Send.Misc;

namespace MikuSB.GameServer.Game.Inventory;

public class InventoryManager(PlayerInstance player) : BasePlayerManager(player)
{
    public InventoryData InventoryData { get; } = DatabaseHelper.GetInstanceOrCreateNew<InventoryData>(player.Uid);

    public async ValueTask<GameWeaponInfo?> AddWeaponItem(ItemTypeEnum genre, uint detail, uint particular, uint level = 1, uint weaponLevel = 1, bool sendPacket = true)
    {
        if (genre != ItemTypeEnum.TYPE_WEAPON) return null;
        var weaponData = GameData.WeaponData.Values.FirstOrDefault(x => x.Genre == (int)genre && x.Detail == detail && x.Particular == particular && x.Level == level);
        if (weaponData == null || weaponData.IsClosed) return null;

        var templateId = GameResourceTemplateId.FromGdpl((uint)genre,detail,particular,level);
        var weaponInfo = new GameWeaponInfo
        {
            TemplateId = templateId,
            UniqueId = InventoryData.NextUniqueUid++,
            Level = weaponLevel,
            Break = GetWeaponBreak(weaponData, weaponLevel),
            ItemType = genre,
            ItemCount = 1
        };
        InventoryData.Weapons[weaponInfo.UniqueId] = weaponInfo;

        if (sendPacket) await Player.SendPacket(new PacketNtfCallScript([weaponInfo]));

        return weaponInfo;
    }

    private static uint GetWeaponBreak(WeaponExcel template, uint level)
    {
        uint rank = template.InitBreak;
        while (rank < 6 && WeaponUpgradePlan.MaxLevel(template.BreakLimitID, rank) is > 0 and var limit && level > limit)
            ++rank;
        return rank;
    }

    public GameWeaponInfo? GetWeaponItem(uint uniqueId)
    {
        return InventoryData.Weapons.GetValueOrDefault(uniqueId);
    }

    public GameWeaponInfo? GetWeaponItemByTemplateId(ulong templateId)
    {
        return InventoryData.Weapons.Values.FirstOrDefault(x => x.TemplateId == templateId);
    }

    public GameWeaponInfo? GetWeaponItemGDPL(ItemTypeEnum genre, uint detail, uint particular, uint level)
    {
        var templateId = GameResourceTemplateId.FromGdpl((uint)genre,detail,particular, level);
        return InventoryData.Weapons.Values.FirstOrDefault(x => x.TemplateId == templateId);
    }

    public async ValueTask<GameSkinInfo?> AddSkinItem(ItemTypeEnum genre, uint detail, uint particular, uint level = 1, bool sendPacket = true)
    {
        if (genre != ItemTypeEnum.TYPE_CARD_SKIN) return null;
        var skinData = GameData.CardSkinData.Values.FirstOrDefault(x => x.Genre == (int)genre && x.Detail == detail && x.Particular == particular && x.Level == level);
        if (skinData == null) return null;
        var templateId = GameResourceTemplateId.FromGdpl((uint)genre,detail,particular,level);
        if (InventoryData.Skins.Values.Any(x => x.TemplateId == templateId)) return null;
        var skinInfo = new GameSkinInfo
        {
            TemplateId = templateId,
            UniqueId = InventoryData.NextUniqueUid++,
            ItemType = genre,
            ItemCount = 1
        };
        InventoryData.Skins[skinInfo.UniqueId] = skinInfo;

        if (sendPacket) await Player.SendPacket(new PacketNtfCallScript([skinInfo]));

        return skinInfo;
    }

    public GameSkinInfo? GetSkinItem(uint uniqueId)
    {
        return InventoryData.Skins.GetValueOrDefault(uniqueId);
    }

    public GameSkinInfo? GetSkinItemByTemplateId(ulong templateId)
    {
        return InventoryData.Skins.Values.FirstOrDefault(x => x.TemplateId == templateId);
    }

    public GameSkinInfo? GetSkinItemGDPL(ItemTypeEnum genre, uint detail, uint particular, uint level)
    {
        var templateId = GameResourceTemplateId.FromGdpl((uint)genre, detail, particular, level);
        return InventoryData.Skins.Values.FirstOrDefault(x => x.TemplateId == templateId);
    }

    public async ValueTask<BaseGameItemInfo?> AddArItem(ItemTypeEnum genre, uint detail, uint particular, uint level = 1, bool sendPacket = true)
    {
        if (genre != ItemTypeEnum.TYPE_AR) return null;
        var arData = GameData.ArItemData.Values.FirstOrDefault(x => x.Genre == (int)genre && x.Detail == detail && x.Particular == particular && x.Level == level);
        if (arData == null) return null;

        var templateId = GameResourceTemplateId.FromGdpl((uint)genre, detail, particular, level);
        if (InventoryData.Items.Values.Any(x => x.TemplateId == templateId)) return null;
        var arInfo = new BaseGameItemInfo
        {
            TemplateId = templateId,
            UniqueId = InventoryData.NextUniqueUid++,
            ItemType = genre,
            ItemCount = 1
        };
        InventoryData.Items[arInfo.UniqueId] = arInfo;

        if (sendPacket) await Player.SendPacket(new PacketNtfCallScript([arInfo]));

        return arInfo;
    }

    public async ValueTask<GameSupportCardInfo?> AddSupportCardItem(uint detail, uint particular, uint level = 1,
        uint cardLevel = 1, bool sendPacket = true, Random? random = null)
    {
        const ItemTypeEnum genre = ItemTypeEnum.TYPE_SUPPORT;
        var spCard = GameData.SupportCardData.FirstOrDefault(x => x.Genre == (int)genre && x.Detail == detail && x.Particular == particular && x.Level == level);
        if (spCard == null || spCard.IsClosed) return null;
        var templateId = GameResourceTemplateId.FromGdpl((uint)genre, detail, particular, level);
        cardLevel = Math.Clamp(cardLevel, 1, spCard.MaxLevel);
        var info = new GameSupportCardInfo
        {
            TemplateId = templateId,
            UniqueId = InventoryData.NextUniqueUid++,
            ItemType = genre,
            ItemCount = 1,
            Level = cardLevel,
            AffixId = 0,
        };

        var affixCount = cardLevel >= spCard.MaxLevel ? spCard.TotalAffixCount : spCard.InitialAffixCount;
        for (int i = 0; i < affixCount && i < spCard.AffixPool.Count; i++)
        {
            var (affixId, tier) = SupportAffixService.GenerateRandomAffix(spCard.AffixPool[i], random: random);
            if (affixId == 0) continue;
            SupportAffixStateService.SetAffix(info, i + 1, affixId, tier);
        }

        InventoryData.SupportCards[info.UniqueId] = info;

        if (sendPacket) await Player.SendPacket(new PacketNtfCallScript([info]));

        return info;
    }

    public GameSupportCardInfo? GetSupportCardItem(uint uniqueId)
    {
        return InventoryData.SupportCards.GetValueOrDefault(uniqueId);
    }

    public GameSupportCardInfo? GetSupportCardByTemplateId(ulong templateId)
    {
        return InventoryData.SupportCards.Values.FirstOrDefault(x => x.TemplateId == templateId);
    }

    public GameSupportCardInfo? GetSupportCardItemGDPL(ItemTypeEnum genre, uint detail, uint particular, uint level)
    {
        var templateId = GameResourceTemplateId.FromGdpl((uint)genre, detail, particular, level);
        return InventoryData.SupportCards.Values.FirstOrDefault(x => x.TemplateId == templateId);
    }

    public async ValueTask<BaseGameItemInfo?> AddManifestationItem(ItemTypeEnum genre, uint detail, uint particular, uint level = 1, bool sendPacket = true)
    {
        if (genre != ItemTypeEnum.TYPE_MANIFESTATION) return null;
        var manifestData = GameData.ManifestationData.Values.FirstOrDefault(x => x.Genre == (int)genre && x.Detail == detail && x.Particular == particular && x.Level == level);
        if (manifestData == null) return null;

        var templateId = GameResourceTemplateId.FromGdpl((uint)genre, detail, particular, level);
        if (InventoryData.Items.Values.Any(x => x.TemplateId == templateId)) return null;
        var manifestInfo = new BaseGameItemInfo
        {
            TemplateId = templateId,
            UniqueId = InventoryData.NextUniqueUid++,
            ItemType = genre,
            ItemCount = 1
        };
        InventoryData.Items[manifestInfo.UniqueId] = manifestInfo;

        if (sendPacket) await Player.SendPacket(new PacketNtfCallScript([manifestInfo]));

        return manifestInfo;
    }

    public BaseGameItemInfo? GetNormalItem(uint uniqueId)
    {
        return InventoryData.Items.GetValueOrDefault(uniqueId);
    }

    public BaseGameItemInfo? GetNormalItemByTemplateId(ulong templateId)
    {
        return InventoryData.Items.Values.FirstOrDefault(x => x.TemplateId == templateId);
    }

    public BaseGameItemInfo? GetNormalItemGDPL(ItemTypeEnum genre, uint detail, uint particular, uint level)
    {
        var templateId = GameResourceTemplateId.FromGdpl((uint)genre, detail, particular, level);
        return InventoryData.Items.Values.FirstOrDefault(x => x.TemplateId == templateId);
    }

    public async ValueTask<BaseGameItemInfo?> AddMonsterCardItem(uint detail, uint particular, uint level = 1, bool sendPacket = true)
    {
        const ItemTypeEnum genre = ItemTypeEnum.TYPE_MONSTER_CARD;
        var templateId = GameResourceTemplateId.FromGdpl((uint)genre, detail, particular, level);
        if (!GameData.MonsterCardData.ContainsKey(templateId))
            return null;

        var monsterInfo = new BaseGameItemInfo
        {
            TemplateId = templateId,
            UniqueId = InventoryData.NextUniqueUid++,
            ItemType = genre,
            ItemCount = 1
        };
        InventoryData.Items[monsterInfo.UniqueId] = monsterInfo;

        if (sendPacket) await Player.SendPacket(new PacketNtfCallScript([monsterInfo]));

        return monsterInfo;
    }

    internal static uint GetSuppliesMaxCount(SuppliesExcel suppliesData) =>
        // Character fragments and the fragment-exchange extracts both use the
        // client-side 999,999 cap.  Keeping extracts at the generic 99,999
        // cap made a valid full-stack conversion silently lose most rewards.
        suppliesData.Genre == 5 && suppliesData.Detail is 4 or 19 ? 999999u : 99999u;

    public async ValueTask<BaseGameItemInfo?> AddSuppliesItem(SuppliesExcel suppliesData, uint count, bool sendPacket = true)
    {
        var templateId = GameResourceTemplateId.FromGdpl(suppliesData.Genre, suppliesData.Detail, suppliesData.Particular, suppliesData.Level);

        uint maxCount = GetSuppliesMaxCount(suppliesData);
        uint giveCount = Math.Min(count, maxCount);

        var existing = InventoryData.Items.Values.FirstOrDefault(x => x.TemplateId == templateId);
        if (existing != null)
        {
            existing.ItemCount = Math.Min(existing.ItemCount + giveCount, maxCount);
            return existing;
        }

        var itemInfo = new BaseGameItemInfo
        {
            TemplateId = templateId,
            UniqueId = InventoryData.NextUniqueUid++,
            ItemType = ItemTypeEnum.TYPE_SUPPLIES,
            ItemCount = giveCount
        };
        InventoryData.Items[itemInfo.UniqueId] = itemInfo;

        if (sendPacket) await Player.SendPacket(new PacketNtfCallScript([itemInfo]));

        return itemInfo;
    }

    public async ValueTask<BaseGameItemInfo?> AddOtherItem(OtherItemExcel otherItemData, uint count, bool sendPacket = true)
    {
        var templateId = GameResourceTemplateId.FromGdpl(
            otherItemData.Genre,
            otherItemData.Detail,
            otherItemData.Particular,
            otherItemData.Level);
        var maxCount = otherItemData.GMnum > 0 ? otherItemData.GMnum : 99999u;
        var giveCount = Math.Min(Math.Max(1u, count), maxCount);

        var existing = InventoryData.Items.Values.FirstOrDefault(x => x.TemplateId == templateId);
        if (existing != null)
        {
            existing.ItemCount = Math.Min(existing.ItemCount + giveCount, maxCount);
            return existing;
        }

        var itemInfo = new BaseGameItemInfo
        {
            TemplateId = templateId,
            UniqueId = InventoryData.NextUniqueUid++,
            ItemType = (ItemTypeEnum)otherItemData.Genre,
            ItemCount = giveCount
        };
        InventoryData.Items[itemInfo.UniqueId] = itemInfo;

        if (sendPacket) await Player.SendPacket(new PacketNtfCallScript([itemInfo]));

        return itemInfo;
    }

    public async ValueTask<BaseGameItemInfo?> AddWeaponSkinItem(ItemTypeEnum genre, uint detail, uint particular, uint level = 1, bool sendPacket = true)
    {
        if (genre != ItemTypeEnum.TYPE_WEAPON_SKIN) return null;
        var skinData = GameData.WeaponSkinData.Values.FirstOrDefault(x => x.Genre == (int)genre && x.Detail == detail && x.Particular == particular && x.Level == level);
        if (skinData == null) return null;

        var templateId = GameResourceTemplateId.FromGdpl((uint)genre, detail, particular, level);
        if (InventoryData.Items.Values.Any(x => x.TemplateId == templateId)) return null;
        var skinInfo = new BaseGameItemInfo
        {
            TemplateId = templateId,
            UniqueId = InventoryData.NextUniqueUid++,
            ItemType = genre,
            ItemCount = 1
        };
        InventoryData.Items[skinInfo.UniqueId] = skinInfo;

        if (sendPacket) await Player.SendPacket(new PacketNtfCallScript([skinInfo]));

        return skinInfo;
    }

    public async ValueTask<BaseGameItemInfo?> AddProfileItem(ItemTypeEnum genre, uint detail, uint particular, uint level = 1, bool sendPacket = true)
    {
        if (genre < ItemTypeEnum.TYPE_PROFILE || genre > ItemTypeEnum.TYPE_ANALYST) return null;
        var profileData = GameData.ProfileData.Values.FirstOrDefault(x => x.Genre == (int)genre && x.Detail == detail && x.Particular == particular && x.Level == level);
        if (profileData == null) return null;
        var templateId = GameResourceTemplateId.FromGdpl((uint)genre, detail, particular, level);
        if (InventoryData.Items.Values.Any(x => x.TemplateId == templateId)) return null;
        var profileInfo = new BaseGameItemInfo
        {
            TemplateId = templateId,
            UniqueId = InventoryData.NextUniqueUid++,
            ItemType = genre,
            ItemCount = 1
        };
        InventoryData.Items[profileInfo.UniqueId] = profileInfo;

        if (sendPacket) await Player.SendPacket(new PacketNtfCallScript([profileInfo]));

        return profileInfo;
    }

    public async ValueTask<BaseGameItemInfo?> AddSkinPartItem(ItemTypeEnum genre, uint detail, uint particular, uint level = 1, bool sendPacket = true)
    {
        if (genre != ItemTypeEnum.TYPE_CARD_SKIN_PART) return null;
        var skinPartData = GameData.CardSkinPartsData.Values.FirstOrDefault(x => x.Genre == (int)genre && x.Detail == detail && x.Particular == particular && x.Level == level);
        if (skinPartData == null) return null;
        var templateId = GameResourceTemplateId.FromGdpl((uint)genre, detail, particular, level);
        if (InventoryData.Items.Values.Any(x => x.TemplateId == templateId)) return null;
        var skinPartInfo = new BaseGameItemInfo
        {
            TemplateId = templateId,
            UniqueId = InventoryData.NextUniqueUid++,
            ItemType = genre,
            ItemCount = 1
        };
        InventoryData.Items[skinPartInfo.UniqueId] = skinPartInfo;

        if (sendPacket) await Player.SendPacket(new PacketNtfCallScript([skinPartInfo]));

        return skinPartInfo;
    }

    public async ValueTask<BaseGameItemInfo?> AddCallItem(ItemTypeEnum genre, uint detail, uint particular, uint level = 1, bool sendPacket = true)
    {
        if (genre != ItemTypeEnum.TYPE_CALL) return null;
        var callData = GameData.CallItemData.Values.FirstOrDefault(x => x.Genre == (int)genre && x.Detail == detail && x.Particular == particular && x.Level == level);
        if (callData == null) return null;
        var templateId = GameResourceTemplateId.FromGdpl((uint)genre, detail, particular, level);
        if (InventoryData.Items.Values.Any(x => x.TemplateId == templateId)) return null;
        var callInfo = new BaseGameItemInfo
        {
            TemplateId = templateId,
            UniqueId = InventoryData.NextUniqueUid++,
            ItemType = genre,
            ItemCount = 1
        };
        InventoryData.Items[callInfo.UniqueId] = callInfo;

        if (sendPacket) await Player.SendPacket(new PacketNtfCallScript([callInfo]));

        return callInfo;
    }

    public async ValueTask<BaseGameItemInfo?> AddWeaponPartItem(ItemTypeEnum genre, uint detail, uint particular, uint level = 1, bool sendPacket = true)
    {
        if (genre != ItemTypeEnum.TYPE_WEAPON_PART) return null;
        var templateId = GameResourceTemplateId.FromGdpl((uint)genre, detail, particular, level);
        if (detail > ushort.MaxValue || particular > ushort.MaxValue || level > ushort.MaxValue ||
            !GameData.WeaponParts.CanGrant(templateId)) return null;
        if (InventoryData.Items.Values.Any(x => x.TemplateId == templateId)) return null;
        var weaponPartInfo = new BaseGameItemInfo
        {
            TemplateId = templateId,
            UniqueId = InventoryData.NextUniqueUid++,
            ItemType = genre,
            ItemCount = 1
        };
        InventoryData.Items[weaponPartInfo.UniqueId] = weaponPartInfo;

        if (sendPacket) await Player.SendPacket(new PacketNtfCallScript([weaponPartInfo]));

        return weaponPartInfo;
    }

    public async ValueTask<BaseGameItemInfo?> AddHouseFurnitureItem(ItemTypeEnum genre, uint detail, uint particular, uint level = 1, bool sendPacket = true)
    {
        if (genre != ItemTypeEnum.TYPE_HOUSE) return null;
        if (detail > 255 || particular > 255 || level > 255 ||
            !GameData.DormGiftData.ContainsKey(DormGiftExcel.Key((uint)genre, detail, particular, level))) return null;
        var templateId = GameResourceTemplateId.FromGdpl((uint)genre, detail, particular, level);
        if (InventoryData.Items.Values.Any(x => x.TemplateId == templateId)) return null;
        var furnitureInfo = new BaseGameItemInfo
        {
            TemplateId = templateId,
            UniqueId = InventoryData.NextUniqueUid++,
            ItemType = genre,
            ItemCount = 1
        };
        InventoryData.Items[furnitureInfo.UniqueId] = furnitureInfo;

        if (sendPacket) await Player.SendPacket(new PacketNtfCallScript([furnitureInfo]));

        return furnitureInfo;
    }
}
