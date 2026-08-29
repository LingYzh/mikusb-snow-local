namespace MikuSB.GameServer.Server.CallGS.Handlers.Activity;

[CallGSApi("Online_FirstPop")]
public sealed class Online_FirstPop : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        // The client records this locally. It does not register an s2c callback
        // for the request, so an NtfScript reply produces a Lua dispatch error.
        return Task.CompletedTask;
    }
}
