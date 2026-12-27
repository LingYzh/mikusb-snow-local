using MikuSB.Database.Character;
using MikuSB.Database.Inventory;
using MikuSB.Enums.Item;
using MikuSB.Enums.Player;

namespace MikuSB.GameServer.Game.Player;

public static class ProfilePresentationPolicy
{
    public static bool IsValidFace(BaseGameItemInfo? item) =>
        item is { UniqueId: > 0, ItemType: ItemTypeEnum.TYPE_PROFILE };

    public static bool IsValidFrame(BaseGameItemInfo? item) =>
        item is { UniqueId: > 0, ItemType: ItemTypeEnum.TYPE_FRAME };

    public static bool ApplyDefaults(
        IList<ulong> showItems,
        IEnumerable<BaseGameItemInfo> items,
        IEnumerable<CharacterInfo> characters)
    {
        var ownedItems = items.Where(x => x.UniqueId > 0).ToList();
        var ownedCharacters = characters.Where(x => x.Guid > 0).ToList();
        var changed = false;

        var lobbySlot = (int)ProfileShowItemTypeEnum.SHOWITEM_GIRL;
        var currentLobbyId = GetSlot(showItems, lobbySlot);
        if (!ownedCharacters.Any(x => x.Guid == currentLobbyId))
        {
            var defaultCharacter = ownedCharacters.OrderBy(x => x.Guid).FirstOrDefault();
            if (defaultCharacter != null)
                changed |= SetSlot(showItems, lobbySlot, defaultCharacter.Guid);
        }

        var faceSlot = (int)ProfileShowItemTypeEnum.SHOWITEM_FACE;
        var currentFace = ownedItems.FirstOrDefault(x => x.UniqueId == GetSlot(showItems, faceSlot));
        if (!IsValidFace(currentFace))
        {
            var defaultFace = ownedItems
                .Where(IsValidFace)
                .OrderBy(x => x.UniqueId)
                .FirstOrDefault();
            if (defaultFace != null)
                changed |= SetSlot(showItems, faceSlot, defaultFace.UniqueId);
        }

        var frameSlot = (int)ProfileShowItemTypeEnum.SHOWITEM_FRAME;
        var currentFrame = ownedItems.FirstOrDefault(x => x.UniqueId == GetSlot(showItems, frameSlot));
        // An existing zero slot records a deliberately empty frame in the portrait selector.
        if (!IsValidFrame(currentFrame) && (showItems.Count < frameSlot || GetSlot(showItems, frameSlot) != 0))
        {
            var defaultFrame = ownedItems
                .Where(IsValidFrame)
                .OrderBy(x => x.UniqueId)
                .FirstOrDefault();
            if (defaultFrame != null)
                changed |= SetSlot(showItems, frameSlot, defaultFrame.UniqueId);
        }

        return changed;
    }

    private static ulong GetSlot(IList<ulong> showItems, int slot) =>
        slot > 0 && showItems.Count >= slot ? showItems[slot - 1] : 0;

    private static bool SetSlot(IList<ulong> showItems, int slot, ulong value)
    {
        while (showItems.Count < slot)
            showItems.Add(0);

        if (showItems[slot - 1] == value)
            return false;

        showItems[slot - 1] = value;
        return true;
    }
}
