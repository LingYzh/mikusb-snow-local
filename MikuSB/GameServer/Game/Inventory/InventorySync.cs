using Google.Protobuf.Collections;
using MikuSB.Data;
using MikuSB.Database.Inventory;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Inventory;

internal static class InventorySync
{
    // Only filter the wire representation. The saved stock, flags, slots and UID cursor
    // stay intact if a subsequent client version enables these parts.
    internal static void AddVisibleItems(this InventoryData inventory, RepeatedField<Item> items)
    {
        foreach (var item in inventory.Items.Values)
            if (!GameData.WeaponParts.IsDisabled(item.TemplateId)) items.Add(item.ToProto());
        foreach (var skin in inventory.Skins.Values) items.Add(skin.ToProto());
        foreach (var weapon in inventory.Weapons.Values) items.Add(inventory.VisibleWeapon(weapon));
    }

    internal static Item VisibleWeapon(this InventoryData inventory, GameWeaponInfo weapon)
    {
        var proto = weapon.ToProto();
        foreach (var (slot, uid) in weapon.PartSlots)
            if (uid is > 0 and <= uint.MaxValue &&
                inventory.Items.TryGetValue((uint)uid, out var part) &&
                GameData.WeaponParts.IsDisabled(part.TemplateId))
                proto.Slots.Remove(slot);
        return proto;
    }

    internal static bool HideAttribute(uint group, uint id) =>
        group == 112 && GameData.WeaponParts.IsDisabledAttribute(id);
}
