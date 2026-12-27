using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Shop;

[CallGSApi("IBLogic_ShoppingCart")]
internal sealed class IBLogic_ShoppingCart : OfflineActionHandler
{
    internal override Task<(JsonNode Payload, NtfSyncPlayer? Sync)> Execute(
        PlayerInstance player, string api, JsonNode? args) =>
        IBLogic_BuyGoods.Checkout(player, args, true, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
}
