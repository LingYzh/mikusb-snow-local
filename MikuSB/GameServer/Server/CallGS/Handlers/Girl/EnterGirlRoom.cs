using System.Text.Json;
using MikuSB.GameServer.Server.CallGS.Handlers.Preview;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Girl;

[CallGSApi("EnterGirlRoom")]
public class EnterGirlRoom : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        var request = ScriptRequest.Parse(param);
        var card = ScriptRequest.UInt(request?["nCardId"]);
        var skin = ScriptRequest.UInt(request?["nSkinId"]);
        var open = card != 0 && skin != 0 && PresentationScene.CanEnter(connection.Player!, cardId: card, skinId: skin);
        return CallGSRouter.SendScript(connection, nameof(EnterGirlRoom), JsonSerializer.Serialize(new
        {
            nCardId = open ? card : 0, nSkinId = open ? skin : 0, bOpen = open
        }));
    }
}
