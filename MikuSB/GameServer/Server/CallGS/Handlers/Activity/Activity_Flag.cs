using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Activity;

[CallGSApi("Activity_Flag")]
public sealed class Activity_Flag : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var decision = ActivityRequestPolicy.Resolve(param, GameData.ActivityData);
        await CallGSRouter.SendScript(connection, "Activity_Flag", decision.ResponsePayload);
    }
}
