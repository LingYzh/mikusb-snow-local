using MikuSB.Database;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.Data;
using MikuSB.Database.Inventory;
using MikuSB.GameServer.Game.Activity;
using System.Text.Json.Nodes;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Weapon;

// s2c: function(sErr) — send "null" on success
// Id      = target weapon UniqueId
// nItemId = material item UniqueId (weapon or supply item to consume)
[CallGSApi("Weapon_Evolution")]
public class Weapon_Evolution : ICallGSHandler
{
    internal static bool Permitted(GameWeaponInfo weapon, BaseGameItemInfo material)
    {
        var template = WeaponSettings.Template(weapon);
        if (template == null || weapon.Evolue >= 5) return false;
        var costs = LocalTables.Rows("item/weapon/skill_upgrade")
            .FirstOrDefault(row => LocalTables.Value(row, "ID") == template.EvolutionMatID);
        if (costs?[$"Items{weapon.Evolue + 1}"] is not JsonArray choices) return false;
        foreach (var choice in choices.Select(LocalTables.Numbers))
        {
            if (choice is [1] && material is GameWeaponInfo && weapon.TemplateId == material.TemplateId) return true;
            if (choice.Length == 5 && choice[4] == 1 && GameResourceTemplateId.FromGdpl(choice) == material.TemplateId)
                return true;
        }
        return false;
    }

    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var player = connection.Player!;
        var request = ScriptRequest.Parse(param);
        var bag = player.InventoryManager.InventoryData;
        var weapon = bag.Weapons.GetValueOrDefault(LocalTables.Value(request, "Id"));
        var id = LocalTables.Value(request, "nItemId");
        var material = InventoryFlags.Find(bag, id);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (weapon == null || weapon.ItemCount != 1 || material == null || material.ItemCount == 0 ||
            weapon.UniqueId == material.UniqueId || material.UniqueId != id ||
            InventoryExpiry.Expired(weapon, now) || InventoryExpiry.Expired(material, now) ||
            InventoryFlags.Protected(material) || InventoryFlags.Equipped(player, material.UniqueId) ||
            !Permitted(weapon, material))
        {
            await CallGSRouter.SendScript(connection, "Weapon_Evolution", "\"error.BadParam\"");
            return;
        }

        var syncItems = new List<Item>();
        var priorCount = material.ItemCount;

        // Material can be a weapon or a regular item
        if (material is GameWeaponInfo matWeapon)
        {
            bag.Weapons.Remove(id);
            var removed = matWeapon.ToProto();
            removed.Count = 0;
            syncItems.Add(removed);
        }
        else if (bag.Items.TryGetValue(id, out var matItem))
        {
            matItem.ItemCount--;
            var proto = matItem.ToProto();
            if (matItem.ItemCount == 0)
            {
                player.InventoryManager.InventoryData.Items.Remove(matItem.UniqueId);
                proto.Count = 0;
            }
            syncItems.Add(proto);
        }
        else
        {
            await CallGSRouter.SendScript(connection, "Weapon_Evolution", "\"tip.not_material\"");
            return;
        }

        weapon.Evolue++;
        syncItems.Add(bag.VisibleWeapon(weapon));

        if (!DatabaseHelper.TrySaveDatabaseType(bag))
        {
            weapon.Evolue--;
            if (material is GameWeaponInfo donor) bag.Weapons[id] = donor;
            else
            {
                material.ItemCount = priorCount;
                bag.Items[id] = material;
            }
            await CallGSRouter.SendScript(connection, "Weapon_Evolution", "\"error.BadParam\"");
            return;
        }

        var sync = new NtfSyncPlayer();
        sync.Items.AddRange(syncItems);

        await CallGSRouter.SendScript(connection, "Weapon_Evolution", "null", sync);
    }
}
