using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.SupporterCard;

[CallGSApi("SupporterCard_ResetInitialAffix")]
public class SupporterCard_ResetInitialAffix : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        Reset(connection, param, fixedMode: false);

    internal static Task Reset(Connection connection, string param, bool fixedMode)
    {
        var req = ScriptRequest.Parse(param);
        var index = ScriptRequest.UInt(req?["Index"]);
        uint fixedId = 0;
        if (index is not (1 or 2) || req?["FixedId"] != null &&
                (req["FixedId"] is not JsonValue value || !value.TryGetValue(out fixedId)) ||
            fixedMode != (fixedId > 0)) return SupporterCardAffixShared.SendResetResponse(connection);
        var sync = SupporterCardAffixShared.Reset(connection.Player!, ScriptRequest.UInt(req?["Id"]), (int)index, fixedId);
        return SupporterCardAffixShared.SendResetResponse(connection, sync);
    }
}
