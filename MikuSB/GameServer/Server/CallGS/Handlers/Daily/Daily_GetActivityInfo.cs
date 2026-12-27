using System.Text.Json;
using MikuSB.Data;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Daily;

[CallGSApi("Daily_GetActivityInfo")]
public sealed class Daily_GetActivityInfo : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        // Daily.IsInActivityOpenTime applies the time window on the client.
        var calendar = GameData.DailyCategories.ToDictionary(x => x.Key, x => x.Value.Activity);
        return CallGSRouter.SendScript(connection, "Daily_GetActivityInfo", JsonSerializer.Serialize(calendar));
    }
}
