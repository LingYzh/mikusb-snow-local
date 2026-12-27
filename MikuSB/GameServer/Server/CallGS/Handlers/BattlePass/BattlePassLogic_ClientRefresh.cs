using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.BattlePass;

[CallGSApi("BattlePassLogic_ClientRefresh")]
public sealed class BattlePassLogic_ClientRefresh : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        Respond(connection, "BattlePassLogic_ClientRefresh", param);

    internal static async Task Respond(Connection connection, string api, string param)
    {
        var (reply, sync) = await Process(connection.Player!, api, param, DateTimeOffset.UtcNow);
        await CallGSRouter.SendScript(connection, api, reply.ToJsonString(), sync);
    }

    internal static async Task<(JsonObject Reply, NtfSyncPlayer Sync)> Process(PlayerInstance player,
        string api, string param, DateTimeOffset now)
    {
        using var change = api is "BattlePassLogic_GetPassAward" or "BattlePassLogic_QuickGetReward" or
            "BattlePassLogic_BuyLevel" ? new OfflineBattlePass.Change(player) : null;
        var sync = new NtfSyncPlayer();
        var reply = new JsonObject();
        var refreshed = OfflineBattlePass.Refresh(player, sync, OfflineActivityState.SignDay(now.ToUnixTimeSeconds()));
        switch (api)
        {
            case "BattlePassLogic_ClientRefresh":
                if (OfflineBattlePass.Current is { } pass)
                {
                    reply["nId"] = pass.Id;
                    reply["nStartTime"] = OfflineActivityState.Timestamp(pass.StartTime);
                    reply["nEndTime"] = OfflineActivityState.Timestamp(pass.EndTime);
                }
                break;
            case "BattlePassLogic_FirstOpen":
                OfflineBattlePass.FirstOpen(player, sync);
                break;
            case "BattlePassLogic_BuyLevel":
                reply = OfflineSeasonProgress.BuyLevels(player, sync,
                    ScriptRequest.UInt(ScriptRequest.Parse(param)?["nLevel"]), now);
                break;
            case "BattlePassLogic_QuickGetReward":
                reply["tbAwards"] = OfflineBattlePass.ClaimTasks(player, sync, ScriptRequest.Parse(param)?["tbIdList"] as JsonArray);
                break;
            case "BattlePassLogic_GetPassAward":
                reply["tbAwards"] = await OfflineBattlePass.ClaimLevels(player, sync, change);
                break;
        }
        if (refreshed || sync.Custom.Count != 0)
        {
            if (change == null) RewardGrant.Save(player);
            else if (!change.Save(sync))
            {
                var error = LocalTables.Error("ui.TxtNotOpen");
                if (api != "BattlePassLogic_BuyLevel") error["tbAwards"] = new JsonArray();
                return (error, new());
            }
        }
        return (reply, sync);
    }
}

[CallGSApi("BattlePassLogic_FirstOpen")]
public sealed class BattlePassLogic_FirstOpen : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        BattlePassLogic_ClientRefresh.Respond(connection, "BattlePassLogic_FirstOpen", param);
}

[CallGSApi("BattlePassLogic_BuyLevel")]
public sealed class BattlePassLogic_BuyLevel : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        BattlePassLogic_ClientRefresh.Respond(connection, "BattlePassLogic_BuyLevel", param);
}

[CallGSApi("BattlePassLogic_QuickGetReward")]
public sealed class BattlePassLogic_QuickGetReward : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        BattlePassLogic_ClientRefresh.Respond(connection, "BattlePassLogic_QuickGetReward", param);
}

[CallGSApi("BattlePassLogic_GetPassAward")]
public sealed class BattlePassLogic_GetPassAward : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo) =>
        BattlePassLogic_ClientRefresh.Respond(connection, "BattlePassLogic_GetPassAward", param);
}
