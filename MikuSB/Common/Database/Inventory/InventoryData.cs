using MikuSB.Enums.Item;
using MikuSB.Proto;
using SqlSugar;

namespace MikuSB.Database.Inventory;

[SugarTable("inventory_data")]
public class InventoryData : BaseDatabaseDataHelper
{
    public uint NextUniqueUid { get; set; } = 100000;

    [SugarColumn(IsJson = true)]
    public Dictionary<uint, BaseGameItemInfo> Items { get; set; } = [];

    [SugarColumn(IsJson = true)]
    public Dictionary<uint, GameWeaponInfo> Weapons { get; set; } = [];

    [SugarColumn(IsJson = true)]
    public Dictionary<uint, GameSkinInfo> Skins { get; set; } = [];

    [SugarColumn(IsJson = true)]
    public Dictionary<uint, GameSupportCardInfo> SupportCards { get; set; } = [];

    [SugarColumn(IsJson = true)]
    public Dictionary<uint, uint> SkinTypesBySkinId { get; set; } = [];
}

public class BaseGameItemInfo
{
    public uint UniqueId { get; set; }
    public ulong TemplateId { get; set; }
    public uint ItemCount { get; set; }
    public ItemTypeEnum ItemType { get; set; }
    public ItemFlagEnum Flag { get; set; } = ItemFlagEnum.FLAG_READED;
    public uint Level { get; set; }
    public uint Exp { get; set; }
    public List<uint>? MonsterAffixes { get; set; }
    public uint Expiration { get; set; }

    public virtual Item ToProto()
    {
        var proto = new Item
        {
            Id = UniqueId,
            Template = TemplateId,
            Count = ItemCount,
            Flag = (uint)Flag
        };
        proto.Expiration = Expiration;
        if (Level > 0 || Exp > 0)
            proto.Enhance = new Enhance { Level = Level, Exp = Exp };
        if (MonsterAffixes is { Count: > 0 })
        {
            proto.Enhance ??= new Enhance();
            proto.Enhance.Affixs.AddRange(MonsterAffixes);
        }
        return proto;
    }
}

public abstract class GrowableItemInfo : BaseGameItemInfo
{
    public bool IsLocked { get; set; }
    public new uint Level { get; set; }
    public new uint Exp { get; set; }
    public uint Break { get; set; }
    public uint Evolue { get; set; }
    public uint EquipAvatarId { get; set; }
}

public class GameWeaponInfo : GrowableItemInfo
{
    public uint ProjectedParts { get; set; }
    [SugarColumn(IsJson = true)] public Dictionary<uint, ulong> PartSlots { get; set; } = [];

    public override Item ToProto()
    {
        var proto = new Item
        {
            Id = UniqueId,
            Template = TemplateId,
            Count = ItemCount,
            Expiration = Expiration,
            Flag = (uint)Flag,
            Enhance = new Enhance
            {
                Level = Level,
                Exp = Exp,
                Break = Break,
                Evolue = Evolue
            }
        };
        if (ProjectedParts != 0) proto.Enhance.Affixs.AddRange([1u, ProjectedParts]);
        foreach (var (slot, uid) in PartSlots)
            proto.Slots[slot] = uid;
        return proto;
    }
}

public class GameSkinInfo : BaseGameItemInfo
{
    [SugarColumn(IsJson = true)] public Dictionary<uint, ulong> PartSlots { get; set; } = [];
    public uint SkinType { get; set; }

    public override Item ToProto()
    {
        var proto = new Item
        {
            Id = UniqueId,
            Template = TemplateId,
            Count = ItemCount,
            Expiration = Expiration,
            Flag = (uint)Flag,
        };
        proto.Slots[(uint)ItemSkinSlotTypeEnum.SLOT_CARD_SKIL_TYPE] = Math.Min(SkinType, 1);
        foreach (var (slot, uid) in PartSlots)
            proto.Slots[slot] = uid;
        return proto;
    }
}

public class GameSupportCardInfo : BaseGameItemInfo
{
    public uint AffixId { get; set; }
    [SugarColumn(IsJson = true)] public List<uint> Affixs { get; set; } = [];

    public override Item ToProto()
    {
        var proto = new Item
        {
            Id = UniqueId,
            Template = TemplateId,
            Count = ItemCount,
            Expiration = Expiration,
            Flag = (uint)Flag,
            Enhance = new Enhance
            {
                Level = Level,
                Exp = Exp
            }
        };
        proto.Enhance.Affixs.AddRange(Affixs);
        proto.Slots[(uint)ItemSupportCardSlotTypeEnum.SLOT_AFFIXINDEX] = AffixId;
        return proto;
    }
}
