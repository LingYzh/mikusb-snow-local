using MikuSB.GameServer.Game.Festival;
using MikuSB.Proto;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.DreamCard;

[CallGSApi("DreamCard_EnterLevel")]
public class DreamCard_EnterLevel : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var p = new FestivalPlayer(connection.Player!, new NtfSyncPlayer());
        var req = ScriptRequest.Parse(param);
        var response = DreamCardActions.Unlocked(p, req) ? Start(p, req) :
            new JsonObject { ["sErr"] = "tip.LevelLocked" };
        await CallGSRouter.SendScript(connection, "DreamCard_EnterLevel", (response ?? FestivalData.Error()).ToJsonString());
    }

    internal static JsonObject? Start(FestivalPlayer p, JsonObject? req)
    {
        var id = req.U("nID");
        var type = req.U("nType");
        var diff = type == 3 ? 1u : req.U("nDiff");
        if (DreamCardActions.Level(id, type, diff) == null) return null;
        if (type == 3) DreamCardActions.ClearReceipt(p);
        var seed = p.Begin(DreamCardActions.Slot, id, type, diff);
        return new JsonObject { ["nSeed"] = seed, ["nID"] = id, ["nDiff"] = diff, ["nType"] = type };
    }
}
