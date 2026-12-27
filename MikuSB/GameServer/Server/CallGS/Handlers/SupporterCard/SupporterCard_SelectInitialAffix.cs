namespace MikuSB.GameServer.Server.CallGS.Handlers.SupporterCard;

[CallGSApi("SupporterCard_SelectInitialAffix")]
public class SupporterCard_SelectInitialAffix : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        var sync = SupporterCardAffixShared.Select(connection.Player!, param, initial: true);
        return SupporterCardAffixShared.SendSelectResponse(connection, sync);
    }
}
