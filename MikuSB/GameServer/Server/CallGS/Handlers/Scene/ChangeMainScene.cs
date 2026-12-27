using System.Text.Json.Nodes;
using MikuSB.Proto;
using static MikuSB.GameServer.Server.CallGS.Handlers.Preview.PresentationScene;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Scene;

[CallGSApi("ChangeMainScene")]
public class ChangeMainScene : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        var request = ScriptRequest.Parse(param);
        var player = connection.Player!;
        var id = ScriptRequest.UInt(request?["nId"]);
        var clear = false;
        if (!Available(player, id) || request!.ContainsKey("bClearRandom") &&
            (request["bClearRandom"] is not JsonValue flag || !flag.TryGetValue(out clear)))
            return Reject();
        var sync = new NtfSyncPlayer();
        if (!Save(player, sync, clear, (SceneGroup, MainScene, id), (RandomGroup, Mode, 0))) return Reject();
        return CallGSRouter.SendScript(connection, nameof(ChangeMainScene), """{"sErr":false}""", sync);

        Task Reject() => CallGSRouter.SendScript(connection, nameof(ChangeMainScene), """{"sErr":"error.BadParam"}""");
    }
}
