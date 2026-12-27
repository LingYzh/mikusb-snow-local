using MikuSB.Enums.Item;

namespace MikuSB.GameServer.Game.Player;

internal static class ProfileAttributes
{
    // Friend/Profile.lua uses one-based ordinals. Do not publish a hidden birthday to other profiles.
    internal const uint BirthdayVisibilitySid = 13;

    internal static uint[] Build(PlayerInstance player, bool publicProfile = false)
    {
        var result = new uint[25];
        if (player.CharacterManager != null)
            result[0] = (uint)player.CharacterManager.CharacterData.Characters.Count(c => c.Expiration == 0);
        if (player.InventoryManager?.InventoryData is { } bag)
        {
            result[18] = (uint)bag.Skins.Values.Count(x => x.Expiration == 0);
            result[19] = (uint)bag.Weapons.Values.Where(x => x.Expiration == 0).Select(x => x.TemplateId).Distinct().Count();
            result[20] = (uint)bag.Items.Values.Count(x => x.ItemType == ItemTypeEnum.TYPE_HOUSE && x.ItemCount > 0);
        }
        var visibility = player.Data.Attrs.FirstOrDefault(a =>
            a.Gid == BirthdayPolicy.StorageGroupId && a.Sid == BirthdayVisibilitySid)?.Val ?? 0;
        result[23] = visibility;
        if (publicProfile && visibility >= 2) return result;
        var birthday = player.Data.Attrs.FirstOrDefault(a =>
            a.Gid == BirthdayPolicy.StorageGroupId && a.Sid == BirthdayPolicy.StorageSid)?.Val ?? 0;
        if (BirthdayPolicy.TryPack(birthday / 100, birthday % 100, out _))
        {
            result[21] = birthday / 100;
            result[22] = birthday % 100;
        }
        return result;
    }
}
