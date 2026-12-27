using System.Text.Json.Nodes;
using MikuSB.Database;
using MikuSB.Enums.Item;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Girl;

[CallGSApi("GirlWeaponSkin_Change")]
public class GirlWeaponSkin_Change : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        var request = ScriptRequest.Parse(param);
        var player = connection.Player!;
        var card = PresentationChange.Card(player, ScriptRequest.UInt(request?["nCardId"]));
        if (card == null || request?["nSkinId"] is not JsonValue entry || !entry.TryGetValue<uint>(out var id))
            return Reject();

        // Both the wardrobe and weapon switch pages send 0 to restore the original appearance.
        if (id != 0)
        {
            var weapon = player.InventoryManager.GetWeaponItem(card.WeaponUniqueId);
            var skin = player.InventoryManager.GetNormalItem(id);
            if (!PresentationChange.Owns(weapon, ItemTypeEnum.TYPE_WEAPON) ||
                !PresentationChange.Owns(skin, ItemTypeEnum.TYPE_WEAPON_SKIN) ||
                (ushort)(weapon!.TemplateId >> 16) != (ushort)(skin!.TemplateId >> 16))
                return Reject();
        }

        var old = card.WeaponSkinId;
        card.WeaponSkinId = id;
        if (old != id && !DatabaseHelper.TrySaveDatabaseType(player.CharacterManager.CharacterData))
        {
            card.WeaponSkinId = old;
            return Reject();
        }
        return CallGSRouter.SendScript(connection, nameof(GirlWeaponSkin_Change), "null",
            new NtfSyncPlayer { Items = { card.ToProto() } });

        Task Reject() => CallGSRouter.SendScript(connection, nameof(GirlWeaponSkin_Change), "\"error.BadParam\"");
    }
}
