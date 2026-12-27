using MikuSB.Database;
using MikuSB.GameServer.Game.Character;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Weapon;

[CallGSApi("Weapon_Replace")]
public class Weapon_Replace : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        var player = connection.Player!;
        var request = ScriptRequest.Parse(param);
        var card = player.CharacterManager.GetCharacterByGUID(Value(request, "CardId"));
        var next = player.InventoryManager.GetWeaponItem(Value(request, "Id"));
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        // Weapon_Replace always animates success. Use the existing localized item-error callback
        // on failure. A weapon already mounted on another role uses Weapon_Exchange instead.
        if (card == null || card.Guid == 0 || card.Expiration != 0 && card.Expiration <= now ||
            next == null || next.ItemCount != 1 || InventoryExpiry.Expired(next, now) ||
            WeaponSettings.Template(next) is not { IsClosed: false } template ||
            CardBreakCosts.Template(card)?.DefaultWeaponGPDL is not [2, var detail, _, _] ||
            template.Detail != detail || next.EquipAvatarId != 0 && next.EquipAvatarId != card.Guid ||
            player.CharacterManager.CharacterData.Characters.Any(c => c != card && c.WeaponUniqueId == next.UniqueId))
            return CallGSRouter.RejectSupportRequest(connection);

        var oldId = card.WeaponUniqueId;
        var old = player.InventoryManager.GetWeaponItem(oldId);
        var oldOwner = old?.EquipAvatarId;
        var nextOwner = next.EquipAvatarId;
        if (oldId != next.UniqueId || nextOwner != card.Guid)
        {
            card.WeaponUniqueId = next.UniqueId;
            if (old != null && old != next && oldOwner == card.Guid)
                old.EquipAvatarId = player.CharacterManager.CharacterData.Characters
                    .FirstOrDefault(c => c.WeaponUniqueId == oldId)?.Guid ?? 0;
            next.EquipAvatarId = card.Guid;
            if (!CommunityStore.Transaction(() =>
                    DatabaseHelper.TrySaveDatabaseType(player.CharacterManager.CharacterData) &&
                    DatabaseHelper.TrySaveDatabaseType(player.InventoryManager.InventoryData)))
            {
                card.WeaponUniqueId = oldId;
                if (old != null) old.EquipAvatarId = oldOwner!.Value;
                next.EquipAvatarId = nextOwner;
                return CallGSRouter.RejectSupportRequest(connection);
            }
        }
        return CallGSRouter.SendScript(connection, "Weapon_Replace", "{}",
            new NtfSyncPlayer { Items = { card.ToProto() } });
    }
}
