using MikuSB.Enums.Item;
using MikuSB.Enums.Player;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Misc;

[CallGSApi("PlayerSetting_SetShowBubble")]
public class PlayerSetting_SetShowBubble : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        PresentationChange.SetCosmetic(connection, nameof(PlayerSetting_SetShowBubble), param,
            ItemTypeEnum.TYPE_BUBBLE, ProfileShowItemTypeEnum.SHOWITEM_BUBBLE);
}
