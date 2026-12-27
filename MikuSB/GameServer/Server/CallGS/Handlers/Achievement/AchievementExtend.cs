using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Database;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Achievement;

[CallGSApi("AchievementExtend_WeeklyRedDot")]
public sealed class AchievementExtend_WeeklyRedDot : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        Respond(connection, param, true);

    internal static Task Respond(Connection connection, string param, bool weekly)
    {
        var sync = Apply(connection.Player!, param, weekly);
        var api = weekly ? "AchievementExtend_WeeklyRedDot" : "AchievementExtend_RefreshPopFlag";
        return CallGSRouter.SendScript(connection, api, "{}", sync);
    }

    internal static NtfSyncPlayer Apply(PlayerInstance player, string param, bool weekly)
    {
        var sync = new NtfSyncPlayer();
        if (ScriptRequest.Parse(param)?["tbList"] is not JsonArray list)
            return sync;

        var changed = false;
        foreach (var id in list.Select(ScriptRequest.UInt).Distinct())
        {
            if (weekly ? id is < 200 or > 299 || GameData.AchievementTasks.GetValueOrDefault(id)?.Group != 2 :
                !GameData.DailyAchievements.ContainsKey(id) && !GameData.AchievementTasks.ContainsKey(id))
                continue;
            var attr = weekly ? RewardGrant.GetOrCreateAttr(player, 8, id) :
                RewardGrant.GetOrCreateAttr(player, 111, id / 30 + 1);
            var flag = weekly ? 1u : 1u << (int)(id % 30);
            if ((attr.Val & flag) == 0)
            {
                attr.Val |= flag;
                changed = true;
            }
            // A retry may be recovering a lost acknowledgement. Echo the current slot either way.
            RewardGrant.SyncAttr(player, sync, attr);
        }
        if (changed)
            DatabaseHelper.SaveDatabaseType(player.Data);
        return sync;
    }
}

[CallGSApi("AchievementExtend_RefreshPopFlag")]
public sealed class AchievementExtend_RefreshPopFlag : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        AchievementExtend_WeeklyRedDot.Respond(connection, param, false);
}
