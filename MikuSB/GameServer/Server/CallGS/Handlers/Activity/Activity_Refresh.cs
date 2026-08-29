namespace MikuSB.GameServer.Server.CallGS.Handlers.Activity;

[CallGSApi("Activity_Refresh")]
public class Activity_Refresh : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        // The client has no s2c.Activity_Refresh callback. Activity state is
        // populated from its local activity data and this call is one-way.
        // Sending a same-named NtfScript makes the client discard all refreshes.
        return Task.CompletedTask;
    }
}
