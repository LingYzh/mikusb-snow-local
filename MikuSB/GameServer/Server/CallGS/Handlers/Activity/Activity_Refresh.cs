namespace MikuSB.GameServer.Server.CallGS.Handlers.Activity;

using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;

[CallGSApi("Activity_Refresh")]
public class Activity_Refresh : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var decision = ActivityRequestPolicy.Resolve(param, GameData.ActivityData);
        await CallGSRouter.SendScript(connection, "Activity_Refresh", decision.ResponsePayload);
    }
}
