namespace MikuSB.GameServer.Server.CallGS.Handlers.Activity;

// The client currently sends this request without parameters. Keep the response successful so
// it can load the locally configured activity view; later captures can extend the payload shape.
[CallGSApi("OnlineActivity_Request")]
public sealed class OnlineActivity_Request : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        return CallGSRouter.SendScript(connection, "OnlineActivity_Request", "{}");
    }
}
