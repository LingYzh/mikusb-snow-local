using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.Packet.Send.Lineup;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Activity;

[CallGSApi("LimitedTime_CheckLimitedRoleGet")]
[CallGSApi("LimitedTime_CheckLimitedWeaponGet")]
[CallGSApi("LimitedTime_CheckLimitedSupportGet")]
[CallGSApi("LimitedTime_CheckLimitedItemUpdate")]
internal sealed class LimitedTimeClaim : OfflineActionHandler
{
    internal override string ResponseApi(string api) => api == "LimitedTime_CheckLimitedItemUpdate" ? "" : api;

    internal override async Task<(JsonNode Payload, NtfSyncPlayer? Sync)> Execute(
        PlayerInstance player, string api, JsonNode? args)
    {
        var sync = new NtfSyncPlayer();
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (api == "LimitedTime_CheckLimitedItemUpdate")
        {
            if (args is null or JsonObject { Count: 0 } or JsonArray { Count: 0 })
                foreach (var row in LocalTables.Rows("item/card/limited_time"))
                    new OfflineLimitedTrial(player, sync, row).Update(now);
            else if (OfflineLimitedTrial.Find(args) is { } rule)
                new OfflineLimitedTrial(player, sync, rule).Update(now);
            if (sync.Items.Count == 0) return (new JsonObject(), null);
            RewardGrant.Save(player);
            return (new JsonObject(), sync);
        }
        var kind = api switch
        {
            "LimitedTime_CheckLimitedRoleGet" => 0,
            "LimitedTime_CheckLimitedWeaponGet" => 1,
            _ => 2
        };
        if (OfflineLimitedTrial.Find(args) is not { } config) return (new JsonArray(), null);
        var result = await new OfflineLimitedTrial(player, sync, config).Claim(kind, now);
        if (result.Count == 0) return (result, null);
        RewardGrant.Save(player);
        return (result, sync);
    }
}

[CallGSApi("LimitedTime_CheckLimitedItemRecycle")]
internal sealed class LimitedTimeRecycle : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        if (ScriptRequest.ParseNode(param) is not (JsonObject { Count: 0 } or JsonArray { Count: 0 })) return;
        var player = connection.Player!;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (var rule in LocalTables.Rows("item/card/limited_time"))
        {
            var sync = new NtfSyncPlayer();
            var trial = new OfflineLimitedTrial(player, sync, rule);
            var refunds = await trial.Recycle(now);
            if (refunds.Count == 0) continue;
            RewardGrant.Save(player);
            await connection.SendPacket(CmdIds.NtfSyncAttr, sync);
            foreach (var team in trial.ChangedTeams) await player.SendPacket(new PacketNtfSyncLineup(team));
            foreach (var (api, items) in refunds)
                await CallGSRouter.SendScript(connection, api, items.ToJsonString());
        }
    }
}
