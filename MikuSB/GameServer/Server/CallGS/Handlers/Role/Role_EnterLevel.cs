using MikuSB.GameServer.Server.CallGS.Handlers.Chapter;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Role;

[CallGSApi("Role_EnterLevel")]
public sealed class Role_EnterLevel : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        StageAttempt.Enter(connection, "Role_EnterLevel", param);
}
