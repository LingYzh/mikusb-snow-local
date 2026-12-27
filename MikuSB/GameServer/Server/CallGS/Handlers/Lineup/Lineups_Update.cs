using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Lineup;

[CallGSApi("Lineups_Update")]
public class Lineups_Update : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        Lineup_Update.Save(connection, ScriptRequest.ParseNode(param) as JsonArray);
}
