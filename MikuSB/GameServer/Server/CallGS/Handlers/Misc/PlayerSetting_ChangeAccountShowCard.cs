using MikuSB.Database;
using MikuSB.Enums.Player;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Misc;

[CallGSApi("PlayerSetting_ChangeAccountShowCard")]
public sealed class PlayerSetting_ChangeAccountShowCard : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var req = JsonSerializer.Deserialize<ChangeAccountShowItemParam>(param);
        var player = connection.Player!;
        if (req == null ||
            !AccountPresentationPolicy.TryGetCharacterCollectionSlot(req.Index, out var slot))
        {
            await CallGSRouter.SendScript(connection, "PlayerSetting_ChangeAccountShowCard", "{}");
            return;
        }

        var character = player.CharacterManager.GetCharacterByGUID(req.ItemId);
        if (character == null)
        {
            await CallGSRouter.SendScript(connection, "PlayerSetting_ChangeAccountShowCard", "{}");
            return;
        }

        player.SetShowItem((int)slot, character.Guid);
        DatabaseHelper.SaveDatabaseType(player.Data);

        var sync = new NtfSyncPlayer();
        sync.ShowItems.AddRange(player.Data.ShowItems);
        await CallGSRouter.SendScript(
            connection,
            "PlayerSetting_ChangeAccountShowCard",
            ProfileSettingResponsePolicy.SuccessPayload,
            sync);
    }
}

internal sealed class ChangeAccountShowItemParam
{
    [JsonPropertyName("nIndex")]
    public uint Index { get; set; }

    [JsonPropertyName("nItemID")]
    public uint ItemId { get; set; }
}
