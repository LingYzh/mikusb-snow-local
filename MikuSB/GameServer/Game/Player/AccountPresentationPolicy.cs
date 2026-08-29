using MikuSB.Enums.Player;

namespace MikuSB.GameServer.Game.Player;

public static class AccountPresentationPolicy
{
    private static readonly ProfileShowItemTypeEnum[] CharacterCollectionSlots =
    [
        ProfileShowItemTypeEnum.SHOWITEM_CARD1,
        ProfileShowItemTypeEnum.SHOWITEM_CARD2,
        ProfileShowItemTypeEnum.SHOWITEM_CARD3,
        ProfileShowItemTypeEnum.SHOWITEM_CARD4,
        ProfileShowItemTypeEnum.SHOWITEM_CARD5
    ];

    private static readonly ProfileShowItemTypeEnum[] SkinCollectionSlots =
    [
        ProfileShowItemTypeEnum.SHOWITEM_SKIN1,
        ProfileShowItemTypeEnum.SHOWITEM_SKIN2,
        ProfileShowItemTypeEnum.SHOWITEM_SKIN3,
        ProfileShowItemTypeEnum.SHOWITEM_SKIN4,
        ProfileShowItemTypeEnum.SHOWITEM_SKIN5
    ];

    public static bool TryGetCharacterCollectionSlot(uint index, out ProfileShowItemTypeEnum slot) =>
        TryGetSlot(CharacterCollectionSlots, index, out slot);

    public static bool TryGetSkinCollectionSlot(uint index, out ProfileShowItemTypeEnum slot) =>
        TryGetSlot(SkinCollectionSlots, index, out slot);

    private static bool TryGetSlot(
        IReadOnlyList<ProfileShowItemTypeEnum> slots,
        uint index,
        out ProfileShowItemTypeEnum slot)
    {
        if (index == 0 || index > slots.Count)
        {
            slot = default;
            return false;
        }

        slot = slots[(int)index - 1];
        return true;
    }
}
