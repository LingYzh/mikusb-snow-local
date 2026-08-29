using MikuSB.Database.Character;
using MikuSB.Database.Inventory;
using MikuSB.Enums.Item;
using MikuSB.Enums.Player;
using MikuSB.GameServer.Game.Player;
using Xunit;

namespace MikuSB.GameServer.Tests.Player;

public sealed class ProfilePresentationPolicyTests
{
    [Fact]
    public void ApplyDefaults_populates_missing_lobby_face_and_frame_slots()
    {
        var showItems = new List<ulong>();
        var items = new[]
        {
            Item(101, ItemTypeEnum.TYPE_PROFILE),
            Item(102, ItemTypeEnum.TYPE_FRAME)
        };
        var characters = new[] { new CharacterInfo { Guid = 88 } };

        var changed = ProfilePresentationPolicy.ApplyDefaults(showItems, items, characters);

        Assert.True(changed);
        Assert.Equal((ulong)88, showItems[(int)ProfileShowItemTypeEnum.SHOWITEM_GIRL - 1]);
        Assert.Equal((ulong)101, showItems[(int)ProfileShowItemTypeEnum.SHOWITEM_FACE - 1]);
        Assert.Equal((ulong)102, showItems[(int)ProfileShowItemTypeEnum.SHOWITEM_FRAME - 1]);
    }

    [Fact]
    public void ApplyDefaults_preserves_existing_valid_selections()
    {
        var showItems = new List<ulong> { 0, 0, 0, 88, 101, 102 };
        var items = new[]
        {
            Item(101, ItemTypeEnum.TYPE_PROFILE),
            Item(102, ItemTypeEnum.TYPE_FRAME)
        };
        var characters = new[] { new CharacterInfo { Guid = 88 } };

        var changed = ProfilePresentationPolicy.ApplyDefaults(showItems, items, characters);

        Assert.False(changed);
        Assert.Equal(new ulong[] { 88, 101, 102 }, showItems.Skip(3).Take(3));
    }

    [Fact]
    public void IsValidFace_and_IsValidFrame_reject_the_other_profile_kind()
    {
        Assert.True(ProfilePresentationPolicy.IsValidFace(Item(1, ItemTypeEnum.TYPE_PROFILE)));
        Assert.False(ProfilePresentationPolicy.IsValidFace(Item(2, ItemTypeEnum.TYPE_FRAME)));
        Assert.True(ProfilePresentationPolicy.IsValidFrame(Item(2, ItemTypeEnum.TYPE_FRAME)));
        Assert.False(ProfilePresentationPolicy.IsValidFrame(Item(1, ItemTypeEnum.TYPE_PROFILE)));
    }

    private static BaseGameItemInfo Item(uint id, ItemTypeEnum itemType) => new()
    {
        UniqueId = id,
        ItemType = itemType,
        ItemCount = 1
    };
}
