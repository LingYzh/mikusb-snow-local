using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Character;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Girl;

[CallGSApi("GirlCard_UpByBreak")]
internal class GirlCard_UpByBreak : OfflineImmediateAction
{
    internal override (JsonNode Payload, NtfSyncPlayer? Sync) Apply(PlayerInstance player, string api, JsonNode? args)
    {
        var special = api == "GirlCard_UpBySpecialBreak";
        var id = Value(args, special ? "nCardId" : "pId");
        if (id == 0 || player.CharacterManager.GetCharacterByGUID(id) is not { Count: > 0 } card ||
            card.Expiration != 0 && card.Expiration <= DateTimeOffset.UtcNow.ToUnixTimeSeconds() ||
            CardBreakCosts.Template(card) is not { } template || special && template.BreakMatID <= 10000)
            return (Error(), null);
        if (card.Break >= CardBreakCosts.Limit(template)) return (Error("tip.already_max_break"), null);
        var next = card.Break + 1;
        if (special && args is JsonObject request && request.ContainsKey("nBreakLv") &&
            Value(request, "nBreakLv") != next) return (Error(), null);
        var cost = CardBreakCosts.Cost(template, next);
        if (cost == null || !special && (Value(args, "nBreakLv") != next ||
            args?["tbMaterials"] is not JsonArray { Count: 1 } list || !Numbers(list[0]).SequenceEqual(cost)))
            return (Error(), null);

        var item = player.InventoryManager.GetNormalItemByTemplateId(GameResourceTemplateId.FromGdpl(cost));
        var sync = new NtfSyncPlayer();
        using var receipt = new CardProgressReceipt(player, card);
        receipt.Watch(item);
        if (item == null || InventoryFlags.Protected(item) ||
            item.Expiration != 0 && item.Expiration <= DateTimeOffset.UtcNow.ToUnixTimeSeconds() ||
            !RewardGrant.TryConsumeItem(player, sync, item, cost[4]))
            return (Error("tip.not_material_for_break"), null);
        card.Break = next;
        sync.Items.Add(card.ToProto());
        OfflineActivityQuests.RecordSevenDayInventory(player, sync);
        if (!receipt.Commit()) return (Error(), null);
        return (new JsonObject(), sync);
    }
}
