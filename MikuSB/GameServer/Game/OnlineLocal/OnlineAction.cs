using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.Proto;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Game.OnlineLocal;

internal abstract class OnlineAction : OfflineActionHandler
{
    // Lua only sends these in one direction. An unsolicited script callback has no recipient.
    internal override string ResponseApi(string api) => api switch
    {
        "Online_FirstPop" or "Online_ClientLog" or "Online_RecordPartySpectateLog" or
        "PartyLogic_SetFirstSign" or "WorldBossLogic_CheckReward" or
        "OnlineBoss_LevelFail" or "OnlineTraining_LevelFail" => "",
        _ => api
    };

    internal sealed override async Task<(JsonNode Payload, NtfSyncPlayer? Sync)> Execute(
        PlayerInstance player, string api, JsonNode? args)
    {
        var sync = new NtfSyncPlayer();
        var p = new OnlineState(player, sync);
        var result = await Apply(p, api, args as JsonObject ?? new JsonObject(), args as JsonArray);
        p.SaveChanges();
        return (result, sync.Custom.Count + sync.CustomStr.Count + sync.Core.Count + sync.Items.Count + sync.Money.Count > 0
            ? sync : null);
    }

    internal abstract Task<JsonNode> Apply(OnlineState p, string api, JsonObject req, JsonArray? list);
}
