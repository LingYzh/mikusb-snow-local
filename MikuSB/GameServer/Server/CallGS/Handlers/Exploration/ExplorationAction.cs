using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Exploration.ExplorationTables;

namespace MikuSB.GameServer.Server.CallGS;

internal abstract class ExplorationAction : OfflineActionHandler
{
    internal override string ResponseApi(string api) => api switch
    {
        "DLC_Chapter_LevelFail" or "VirCaptureTrial_LevelFail" or "VirCaptureTower_LevelFail" or
        "DarkZone_LeaveLevel" or "AlienDefense_LevelFail" or "AlienDefense_SaveFightGirl" or
        "AlienDefense_SaveFightPal" or "ElementLogic_LevelFail" or "FarmWarLogic_LevelFail" or
        "Repression_Chapter_LevelFail" or "Repression_Chapter_FirstEnter" => "",
        _ => api
    };

    internal sealed override async Task<(JsonNode Payload, NtfSyncPlayer? Sync)> Execute(
        PlayerInstance player, string api, JsonNode? args)
    {
        var state = new Expedition(player);
        var request = args as JsonObject ?? new JsonObject();
        var slot = Settlement && request.U("nSeed") != 0 ? SettlementReceipt.Slot(api) : 0;
        if (slot != 0 && SettlementReceipt.Replay(player, slot, request) is { } receipt)
            return (receipt, null);
        var payload = await Run(state, api, request, args);
        if (slot != 0 && state.Cleared)
            SettlementReceipt.Store(player, slot, request, payload);
        return (payload, state.Sync);
    }

    internal abstract Task<JsonNode> Run(Expedition e, string api, JsonObject p, JsonNode? raw);
}

[CallGSApi("AchievementDLC_GetReward")]
[CallGSApi("AchievementDLC_QuickGetReward")]
[CallGSApi("AchievementVirCapture_GetReward")]
[CallGSApi("AchievementVirCapture_QuickGetReward")]
internal sealed class ExplorationAchievement : ExplorationAction
{
    internal override async Task<JsonNode> Run(Expedition e, string api, JsonObject p, JsonNode? raw) =>
        await ExplorationMissions.Claim(e, api.StartsWith("AchievementVirCapture_", StringComparison.Ordinal),
            api.EndsWith("_QuickGetReward", StringComparison.Ordinal), p);
}
