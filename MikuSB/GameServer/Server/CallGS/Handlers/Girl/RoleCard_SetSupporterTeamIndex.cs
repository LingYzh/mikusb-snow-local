using MikuSB.Database;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Girl;

[CallGSApi("RoleCard_SetSupporterTeamIndex")]
public class RoleCard_SetSupporterTeamIndex : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        var request = ScriptRequest.Parse(param);
        var id = Value(request, "Id");
        var index = Value(request, "Index");
        var manager = connection.Player!.CharacterManager;
        if (id == 0 || index is < 1 or > 3 || manager.GetCharacterByGUID(id) is not { Count: > 0 } role ||
            role.Expiration != 0 && role.Expiration <= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            return CallGSRouter.RejectSupportRequest(connection);

        var prior = role.SupportTeamIndex;
        role.SupportTeamIndex = index;
        if (prior != index && !DatabaseHelper.TrySaveDatabaseType(manager.CharacterData))
        {
            role.SupportTeamIndex = prior;
            return CallGSRouter.RejectSupportRequest(connection);
        }
        return CallGSRouter.SendScript(connection, "RoleCard_SetSupporterTeamIndex", "null",
            new NtfSyncPlayer { Items = { role.ToProto() } });
    }
}
