using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Database.Inventory;
using MikuSB.GameServer.Game.Character;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Shop;

[CallGSApi("ShopLogic_ConvertGirlPieces")]
internal sealed class ShopLogic_ConvertGirlPieces : OfflineActionHandler
{
    // The shop sends the request, but Item.lua owns the reward popup.
    internal override string ResponseApi(string api) => "Item_ConvertGirlPieces";

    internal override async Task<(JsonNode Payload, NtfSyncPlayer? Sync)> Execute(
        PlayerInstance player, string api, JsonNode? args)
    {
        if (args is not JsonArray { Count: > 0 } requests || requests.Count > GameData.CardData.Count)
            return (Error(), null);

        var debits = new Dictionary<BaseGameItemInfo, uint>();
        var credits = new Dictionary<ulong, uint[]>();
        var cards = player.CharacterManager.CharacterData.Characters;
        foreach (var request in requests)
        {
            if (request is not JsonObject row ||
                !TryRead(row["sGirlGDPL"], 4, out var girl) || !TryRead(row["sPieceGDPLN"], 5, out var pieces) ||
                girl[0] != 1 || pieces[0] != 5 || pieces[1] != 4)
                return (Error(), null);

            var id = GameResourceTemplateId.FromGdpl(girl);
            var card = cards.FirstOrDefault(c => c.TemplateId == id && c.Expiration == 0);
            if (card == null || CardBreakCosts.Template(card) is not { } template ||
                card.Break < CardBreakCosts.Limit(template) ||
                !template.Pieces.Any(p => p.Count >= 4 && p[0] == pieces[0] && p[1] == pieces[1] &&
                    p[2] == pieces[2] && p[3] == pieces[3]))
                return (Error(), null);

            var stack = player.InventoryManager.GetNormalItemByTemplateId(GameResourceTemplateId.FromGdpl(pieces));
            if (stack == null || InventoryFlags.Protected(stack) || stack.ItemCount < pieces[4] ||
                stack.Expiration != 0 && stack.Expiration <= DateTimeOffset.UtcNow.ToUnixTimeSeconds() ||
                !debits.TryAdd(stack, pieces[4]))
                return (Error(), null);

            var conversion = Rows("item/pieces_convert").FirstOrDefault(r => Value(r, "Color") == template.Color);
            if (conversion?["Item"] is not JsonArray { Count: > 0 } outputs) return (Error(), null);
            foreach (var item in outputs)
            {
                var reward = Numbers(item);
                if (reward is not [5, 19, > 0, > 0, > 0]) return (Error(), null);
                var key = GameResourceTemplateId.FromGdpl(reward);
                if (!GameData.SuppliesData.TryGetValue(key, out var supply)) return (Error(), null);
                var have = player.InventoryManager.GetNormalItemByTemplateId(key)?.ItemCount ?? 0;
                var amount = (ulong)reward[4] * pieces[4] + (credits.GetValueOrDefault(key)?[4] ?? 0);
                // uw_shop_pieceexchange.lua treats the exact limit as already full.
                if (have + amount >= InventoryManager.GetSuppliesMaxCount(supply)) return (Error(), null);
                reward[4] = (uint)amount;
                credits[key] = reward;
            }
        }

        var sync = new NtfSyncPlayer();
        using var receipt = new ShopReceipt(player);
        foreach (var (stack, count) in debits)
            if (!RewardGrant.TryConsumeItem(player, sync, stack, count)) return (Error(), null);
        await RewardGrant.GrantManyAsync(player, sync, credits.Values);
        if (!receipt.Commit()) return (Error(), null);
        return (new JsonObject { ["tbAward"] = RewardGrant.ToAwardArray(credits.Values) }, sync);
    }

    private static bool TryRead(JsonNode? node, int length, out uint[] values)
    {
        values = [];
        if (ScriptRequest.Text(node) is not { Length: > 0 and <= 40 } text) return false;
        var parts = text.Split('-');
        if (parts.Length != length) return false;
        values = new uint[length];
        for (var i = 0; i < length; i++)
            if (!uint.TryParse(parts[i], out values[i]) || values[i] == 0 || (i < 4 && values[i] > ushort.MaxValue))
                return false;
        return true;
    }
}
