using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using MikuSB.Util;

namespace MikuSB.GameServer.Server.CallGS.Handlers.SupporterCard;

// The current client retains the callbacks but does not send a target for evolution/refinement.
// Current support templates do not carry BreakMatID or EvolutionMatID. Never charge a client-supplied cost.
[CallGSApi("Logistics_Evolution")]
[CallGSApi("SupportCard_Refine")]
[CallGSApi("SupporterCard_Break")]
[CallGSApi("SupporterSkill_Evolut")]
internal sealed class LegacySupport : OfflineImmediateAction
{
    private static readonly Logger Log = new("Support");

    internal override string ResponseApi(string api) => api switch
    {
        "SupporterCard_Break" => "Logistics_Break",
        "SupporterSkill_Evolut" => "LogiSkill_Evolut",
        _ => api
    };

    internal override (JsonNode Payload, NtfSyncPlayer? Sync) Apply(PlayerInstance player, string api, JsonNode? args)
    {
        if (api is "SupporterCard_Break" or "SupporterSkill_Evolut" &&
            !player.InventoryManager.InventoryData.SupportCards.ContainsKey(LocalTables.Value(args, "Id")))
            return (LocalTables.Error(), null);
        Log.Info($"旧后勤操作 {api} 缺少可核验的目标或消耗表，未扣材料。");
        return (LocalTables.Error("ui.TxtNotOpen"), null);
    }
}
