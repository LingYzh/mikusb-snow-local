using MikuSB.GameServer.Server.CallGS.Handlers.Chapter;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Daily;

[CallGSApi("Daily_EnterLevel")]
public sealed class Daily_EnterLevel : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        StageAttempt.Enter(connection, "Daily_EnterLevel", param);
}
