using MikuSB.Database;
using MikuSB.Enums.Player;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using System.Text.Json;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Misc;

[CallGSApi("PlayerSetting_ChangeAccountShowSkin")]
public sealed class PlayerSetting_ChangeAccountShowSkin : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var req = JsonSerializer.Deserialize<ChangeAccountShowItemParam>(param);
        var player = connection.Player!;
        if (req == null ||
            !AccountPresentationPolicy.TryGetSkinCollectionSlot(req.Index, out var slot))
        {
            await CallGSRouter.SendScript(connection, "PlayerSetting_ChangeAccountShowSkin", "{}");
            return;
        }

        var skin = player.InventoryManager.GetSkinItem(req.ItemId);
        if (skin == null)
        {
            await CallGSRouter.SendScript(connection, "PlayerSetting_ChangeAccountShowSkin", "{}");
            return;
        }

        player.SetShowItem((int)slot, skin.UniqueId);
        DatabaseHelper.SaveDatabaseType(player.Data);

        var sync = new NtfSyncPlayer();
        sync.ShowItems.AddRange(player.Data.ShowItems);
        await CallGSRouter.SendScript(
            connection,
            "PlayerSetting_ChangeAccountShowSkin",
            ProfileSettingResponsePolicy.SuccessPayload,
            sync);
    }
}
