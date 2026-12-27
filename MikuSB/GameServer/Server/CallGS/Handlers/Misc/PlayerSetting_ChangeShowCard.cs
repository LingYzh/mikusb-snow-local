using MikuSB.Enums.Player;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Misc;

[CallGSApi("PlayerSetting_ChangeShowCard")]
public class PlayerSetting_ChangeShowCard : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        const string api = nameof(PlayerSetting_ChangeShowCard);
        var id = ScriptRequest.UInt(ScriptRequest.Parse(param)?["nID"]);
        return PresentationChange.Card(connection.Player!, id) == null
            ? PresentationChange.Reject(connection, api)
            : PresentationChange.Show(connection, api, (ProfileShowItemTypeEnum.SHOWITEM_GIRL, id));
    }
}
