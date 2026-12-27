using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Database;
using MikuSB.Database.Inventory;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Weapon;

[CallGSApi("Weapon_ReplacePart")]
public class Weapon_ReplacePart : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        const string api = "Weapon_ReplacePart";
        Task Invalid() => CallGSRouter.SendScript(connection, api, "\"error.BadParam\"");
        var manager = connection.Player!.InventoryManager;
        var request = ScriptRequest.Parse(param);
        var weapon = manager.GetWeaponItem(Value(request, "Id"));
        var slot = Value(request, "Type");
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (weapon == null || weapon.ItemCount != 1 || InventoryExpiry.Expired(weapon, now) ||
            WeaponSettings.Template(weapon) is not { IsClosed: false } cfg ||
            slot == 0 || slot > cfg.WeaponPartsLimit.Count || cfg.WeaponPartsLimit[(int)slot - 1] == 0 ||
            request?["PartId"] is not JsonValue raw || !raw.TryGetValue<long>(out var key) ||
            key != -1 && key is <= 0 or > uint.MaxValue)
            return Invalid();

        // Only -1 means remove. An unknown positive ID must leave the current part in place.
        var partId = key == -1 ? 0u : (uint)key;
        if (partId != 0 && (manager.GetNormalItem(partId) is not { ItemType: ItemTypeEnum.TYPE_WEAPON_PART, ItemCount: > 0 } part ||
            !GameData.WeaponParts.CanGrant(part.TemplateId) ||
            InventoryExpiry.Expired(part, now) || !Fits(part, slot, cfg.Detail, (uint)cfg.Class)))
            return Invalid();

        var hadSlot = weapon.PartSlots.TryGetValue(slot, out var prior);
        if (prior != partId)
        {
            weapon.PartSlots[slot] = partId;
            if (!DatabaseHelper.TrySaveDatabaseType(manager.InventoryData))
            {
                if (hadSlot) weapon.PartSlots[slot] = prior;
                else weapon.PartSlots.Remove(slot);
                return Invalid();
            }
        }
        return CallGSRouter.SendScript(connection, api, "null",
            new NtfSyncPlayer { Items = { manager.InventoryData.VisibleWeapon(weapon) } });
    }

    // Mirrors WeaponPart.GetPartsByType and Weapon.CanEquipPartByCfg. Parts are shared unlocks.
    private static bool Fits(BaseGameItemInfo part, uint slot, uint detail, uint weaponClass)
    {
        var row = Rows("item/templates/weapon_parts").FirstOrDefault(r =>
            Value(r, "Detail") == slot && Value(r, "Close") == 0 &&
            GameResourceTemplateId.FromGdpl(Value(r, "Genre"), slot, Value(r, "Particular"), Value(r, "Level")) == part.TemplateId);
        return row != null && Numbers(row["WeaponAllow"]).Contains(detail) && Numbers(row["ClassAllow"]).Contains(weaponClass);
    }
}
