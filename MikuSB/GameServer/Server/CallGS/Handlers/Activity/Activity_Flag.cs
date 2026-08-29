namespace MikuSB.GameServer.Server.CallGS.Handlers.Activity;

[CallGSApi("Activity_Flag")]
public sealed class Activity_Flag : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        // Like Activity_Refresh, this is a fire-and-forget client state update;
        // there is intentionally no matching client s2c callback.
        return Task.CompletedTask;
    }
}
