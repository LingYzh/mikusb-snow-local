using MikuSB.Database;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Misc;

[CallGSApi("GuideLogic_SetBeginner")]
public sealed class GuideLogic_SetBeginner : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var choice = ScriptRequest.UInt(ScriptRequest.Parse(param)?["nType"]);
        var player = connection.Player!;
        var sync = new NtfSyncPlayer();
        if (choice is 1 or 2)
        {
            var flag = RewardGrant.GetOrCreateAttr(player, 187, 1);
            if (flag.Val != choice)
            {
                flag.Val = choice;
                DatabaseHelper.SaveDatabaseType(player.Data);
            }
            RewardGrant.SyncAttr(player, sync, flag);
        }
        var reply = choice is 1 or 2 ? "{}" : """{"sError":"error.BadParam"}""";
        await CallGSRouter.SendScript(connection, "GuideLogic_SetBeginner", reply, sync);
    }
}
