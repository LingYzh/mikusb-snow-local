namespace MikuSB.GameServer.Server.CallGS.Handlers.SupporterCard;

[CallGSApi("SupporterCard_ResetAffix")]
public class SupporterCard_ResetAffix : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        var uid = ScriptRequest.UInt(ScriptRequest.Parse(param)?["Id"]);
        var sync = SupporterCardAffixShared.Reset(connection.Player!, uid, 3);
        return SupporterCardAffixShared.SendResetResponse(connection, sync);
    }
}
