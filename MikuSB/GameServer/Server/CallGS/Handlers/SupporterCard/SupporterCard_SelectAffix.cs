namespace MikuSB.GameServer.Server.CallGS.Handlers.SupporterCard;

[CallGSApi("SupporterCard_SelectAffix")]
public class SupporterCard_SelectAffix : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        var sync = SupporterCardAffixShared.Select(connection.Player!, param, initial: false);
        return SupporterCardAffixShared.SendSelectResponse(connection, sync);
    }
}
