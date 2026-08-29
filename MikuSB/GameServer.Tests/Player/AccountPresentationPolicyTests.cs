using MikuSB.Database.Player;
using MikuSB.Enums.Player;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using Xunit;

namespace MikuSB.GameServer.Tests.Player;

public sealed class AccountPresentationPolicyTests
{
    [Theory]
    [InlineData(1, ProfileShowItemTypeEnum.SHOWITEM_CARD1)]
    [InlineData(2, ProfileShowItemTypeEnum.SHOWITEM_CARD2)]
    [InlineData(3, ProfileShowItemTypeEnum.SHOWITEM_CARD3)]
    [InlineData(4, ProfileShowItemTypeEnum.SHOWITEM_CARD4)]
    [InlineData(5, ProfileShowItemTypeEnum.SHOWITEM_CARD5)]
    public void TryGetCharacterCollectionSlot_maps_all_supported_indices(uint index, ProfileShowItemTypeEnum expected)
    {
        var found = AccountPresentationPolicy.TryGetCharacterCollectionSlot(index, out var slot);

        Assert.True(found);
        Assert.Equal(expected, slot);
    }

    [Theory]
    [InlineData(1, ProfileShowItemTypeEnum.SHOWITEM_SKIN1)]
    [InlineData(2, ProfileShowItemTypeEnum.SHOWITEM_SKIN2)]
    [InlineData(3, ProfileShowItemTypeEnum.SHOWITEM_SKIN3)]
    [InlineData(4, ProfileShowItemTypeEnum.SHOWITEM_SKIN4)]
    [InlineData(5, ProfileShowItemTypeEnum.SHOWITEM_SKIN5)]
    public void TryGetSkinCollectionSlot_maps_all_supported_indices(uint index, ProfileShowItemTypeEnum expected)
    {
        var found = AccountPresentationPolicy.TryGetSkinCollectionSlot(index, out var slot);

        Assert.True(found);
        Assert.Equal(expected, slot);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public void CollectionSlots_reject_unsupported_indices(uint index)
    {
        Assert.False(AccountPresentationPolicy.TryGetCharacterCollectionSlot(index, out _));
        Assert.False(AccountPresentationPolicy.TryGetSkinCollectionSlot(index, out _));
    }

    [Theory]
    [InlineData(6, 10, 610)]
    [InlineData(2, 29, 229)]
    [InlineData(12, 31, 1231)]
    public void TryPackBirthday_accepts_valid_calendar_days(uint month, uint day, uint expected)
    {
        var valid = BirthdayPolicy.TryPack(month, day, out var packed);

        Assert.True(valid);
        Assert.Equal(expected, packed);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(13, 1)]
    [InlineData(4, 31)]
    [InlineData(2, 30)]
    public void TryPackBirthday_rejects_invalid_calendar_days(uint month, uint day)
    {
        Assert.False(BirthdayPolicy.TryPack(month, day, out _));
    }

    [Fact]
    public void ProfileSettingSuccessPayload_is_json_null_for_void_setting_callbacks()
    {
        Assert.Equal("null", ProfileSettingResponsePolicy.SuccessPayload);
    }

    [Fact]
    public void FriendProfile_push_uses_the_current_players_presentation_data()
    {
        var player = new PlayerInstance(new PlayerGameData
        {
            Uid = 24680,
            Name = "Renamed operative",
            Level = 77,
            Gender = Sex.Male,
            Signature = "Updated signature"
        });

        var profile = player.ToServerFriendProto();

        Assert.Equal(24680u, profile.Pid);
        Assert.Equal("Renamed operative", profile.Account);
        Assert.Equal("Renamed operative", profile.Name);
        Assert.Equal(77u, profile.Level);
        Assert.Equal(Sex.Male, profile.Sex);
        Assert.Equal("Updated signature", profile.Sign);
    }
}
