using MikuSB.Data;
using MikuSB.GameServer.Game.Festival;
using MikuSB.Proto;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Tower;

[CallGSApi("TowerEventChapter_EnterLevel")]
public class TowerEventChapter_EnterLevel : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var req = ScriptRequest.Parse(param);
        var p = new FestivalPlayer(connection.Player!, new NtfSyncPlayer());
        var response = Start(p, req);
        await CallGSRouter.SendScript(connection, "TowerEventChapter_EnterLevel", response.ToJsonString());
    }

    internal static JsonObject Start(FestivalPlayer p, JsonObject? req)
    {
        var id = req.U("nID");
        return req.U("nTeamID") is > 0 and <= int.MaxValue && GameData.TowerEventLevelData.ContainsKey(id)
            ? new JsonObject { ["nSeed"] = p.Begin(TowerActions.EventSlot, id) }
            : FestivalData.Error();
    }
}
