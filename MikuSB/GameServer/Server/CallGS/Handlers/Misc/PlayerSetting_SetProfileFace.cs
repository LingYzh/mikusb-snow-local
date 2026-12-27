using MikuSB.Enums.Item;
using MikuSB.Enums.Player;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Misc;

[CallGSApi("PlayerSetting_SetProfileFace")]
public class PlayerSetting_SetProfileFace : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        const string api = nameof(PlayerSetting_SetProfileFace);
        var request = ScriptRequest.Parse(param);
        var bag = connection.Player!.InventoryManager;
        var head = ScriptRequest.UInt(request?["nHeadItemID"]);
        var frame = ScriptRequest.UInt(request?["nFrameItemID"]);
        // Portrait always sends a head. Selecting the empty frame omits nFrameItemID.
        if (head == 0 || !PresentationChange.Owns(bag.GetNormalItem(head), ItemTypeEnum.TYPE_PROFILE) ||
            request!.ContainsKey("nFrameItemID") &&
            (frame == 0 || !PresentationChange.Owns(bag.GetNormalItem(frame), ItemTypeEnum.TYPE_FRAME)))
            return PresentationChange.Reject(connection, api);

        return PresentationChange.Show(connection, api,
            (ProfileShowItemTypeEnum.SHOWITEM_FACE, head), (ProfileShowItemTypeEnum.SHOWITEM_FRAME, frame));
    }
}
