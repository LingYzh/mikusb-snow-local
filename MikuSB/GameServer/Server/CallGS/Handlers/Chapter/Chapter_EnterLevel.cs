namespace MikuSB.GameServer.Server.CallGS.Handlers.Chapter;

[CallGSApi("Chapter_EnterLevel")]
public sealed class Chapter_EnterLevel : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        StageAttempt.Enter(connection, "Chapter_EnterLevel", param);
}
