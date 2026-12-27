namespace MikuSB.GameServer.Server.CallGS.Handlers.Chapter;

[CallGSApi("Chapter_LevelFail")]
public sealed class Chapter_LevelFail : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        StageAttempt.Fail(connection.Player!, ScriptRequest.ParseNode(param), "Chapter_LevelFail");
        return Task.CompletedTask;
    }
}

[CallGSApi("Daily_LevelFail")]
public sealed class Daily_LevelFail : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        StageAttempt.Fail(connection.Player!, ScriptRequest.ParseNode(param), "Daily_LevelFail");
        return Task.CompletedTask;
    }
}
