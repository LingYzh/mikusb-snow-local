using System.Text.Json.Nodes;
using MikuSB.Enums.Item;
using MikuSB.Enums.Player;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Misc;

[CallGSApi("PlayerSetting_SetShowBadge")]
public class PlayerSetting_SetShowBadge : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        const string api = nameof(PlayerSetting_SetShowBadge);
        if (ScriptRequest.Parse(param)?["tbBadge"] is not JsonArray { Count: 3 } badges)
            return PresentationChange.Reject(connection, api);

        var ids = new uint[3];
        for (int i = 0; i < ids.Length; i++)
        {
            if (badges[i] is not JsonValue value || !value.TryGetValue(out ids[i]))
                return PresentationChange.Reject(connection, api);
            if (ids[i] != 0 && (Array.IndexOf(ids, ids[i]) != i ||
                !PresentationChange.Owns(connection.Player!.InventoryManager.GetNormalItem(ids[i]), ItemTypeEnum.TYPE_BADGE)))
                return PresentationChange.Reject(connection, api);
        }
        return PresentationChange.Show(connection, api,
            (ProfileShowItemTypeEnum.SHOWITEM_BADGE1, ids[0]), (ProfileShowItemTypeEnum.SHOWITEM_BADGE2, ids[1]),
            (ProfileShowItemTypeEnum.SHOWITEM_BADGE3, ids[2]));
    }
}
