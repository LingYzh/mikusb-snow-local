using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Player;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Misc;

[CallGSApi("PlayerSetting_ChangeAccountShowCard")]
public sealed class PlayerSetting_ChangeAccountShowCard : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        const string api = nameof(PlayerSetting_ChangeAccountShowCard);
        var request = ScriptRequest.Parse(param);
        if (!AccountPresentationPolicy.TryGetCharacterCollectionSlot(ScriptRequest.UInt(request?["nIndex"]), out var slot) ||
            request?["nItemID"] is not JsonValue item || !item.TryGetValue<long>(out var value))
            return PresentationChange.Reject(connection, api);

        // SelectRole sends -1 when the player clicks the selected entry again.
        if (value == -1) return PresentationChange.Show(connection, api, (slot, 0));
        if (value is <= 0 or > uint.MaxValue || PresentationChange.Card(connection.Player!, (uint)value) == null)
            return PresentationChange.Reject(connection, api);
        return PresentationChange.Show(connection, api, (slot, (uint)value));
    }
}
