using MikuSB.Enums.Item;
using MikuSB.Enums.Player;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Misc;

[CallGSApi("PlayerSetting_SetShowNameCard")]
public class PlayerSetting_SetShowNameCard : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        PresentationChange.SetCosmetic(connection, nameof(PlayerSetting_SetShowNameCard), param,
            ItemTypeEnum.TYPE_NAMECARD, ProfileShowItemTypeEnum.SHOWITEM_NAMECARD);
}
