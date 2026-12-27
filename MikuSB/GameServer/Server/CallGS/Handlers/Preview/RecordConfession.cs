using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;
using static MikuSB.GameServer.Server.CallGS.Handlers.Preview.PresentationScene;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Preview;

[CallGSApi("RecordConfession")]
public class RecordConfession : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        var order = ScriptRequest.UInt(ScriptRequest.Parse(param)?["nIdx"]);
        var rooms = Rows("manifestation/support_manifestation");
        var player = connection.Player!;
        if (order == 0 || order > rooms.Length || !CanEnter(player, Value(rooms[order - 1], "Id")))
            return Reject();

        var sync = new NtfSyncPlayer();
        if (!Save(player, sync, false, (SceneGroup, order + 10, 1))) return Reject();
        return CallGSRouter.SendScript(connection, nameof(RecordConfession), "{}", sync);

        Task Reject() => CallGSRouter.SendScript(connection, nameof(RecordConfession), """{"sErr":"error.BadParam"}""");
    }
}
