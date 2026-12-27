using System.Text.Json.Nodes;
using MikuSB.Data;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Chapter;

[CallGSApi("Chapter_NewPrologueEnterLevel")]
public sealed class Chapter_NewPrologueEnterLevel : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        var level = StageSettlement.ReadLevelId(ScriptRequest.ParseNode(param));
        var reply = GameData.PrologueLevels.Contains(level) ? "{}" : """{"sErr":"error.BadParam"}""";
        return CallGSRouter.SendScript(connection, "Chapter_NewPrologueEnterLevel", reply);
    }
}

[CallGSApi("Chapter_NewPrologueSettlement")]
public sealed class Chapter_NewPrologueSettlement : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        const string api = "Chapter_NewPrologueSettlement";
        var (payload, sync) = await StageAttempt.Settle(connection.Player!, api, ScriptRequest.ParseNode(param));
        await CallGSRouter.SendScript(connection, api, payload.ToJsonString(), sync);
    }
}
