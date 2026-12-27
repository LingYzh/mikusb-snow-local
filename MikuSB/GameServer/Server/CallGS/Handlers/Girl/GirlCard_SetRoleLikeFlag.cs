using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Database;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Girl;

[CallGSApi("GirlCard_SetRoleLikeFlag")]
[CallGSApi("GirlCard_SetRoleLeave")]
[CallGSApi("GirlCard_UnLockCharacter")]
internal sealed class GirlCard_SetRoleLikeFlag : OfflineActionHandler
{
    internal override async Task<(JsonNode Payload, NtfSyncPlayer? Sync)> Execute(
        PlayerInstance player, string api, JsonNode? args)
    {
        if (args is not JsonObject request) return (Error(), null);
        var sync = new NtfSyncPlayer();
        if (api == "GirlCard_UnLockCharacter")
        {
            var (g, d, p, l) = (Value(args, "g"), Value(args, "d"), Value(args, "p"), Value(args, "l"));
            var card = GameData.CardData.Values.FirstOrDefault(c =>
                c.Genre == g && c.Detail == d && c.Particular == p && c.Level == l);
            if (card is not { Pieces: [[> 0, > 0, > 0, > 0, > 0]], DefaultWeaponGPDL.Count: >= 4 } ||
                player.CharacterManager.GetCharacter(GameResourceTemplateId.FromGdpl(g, d, p, l)) != null)
                return (Error(), null);
            var cost = card.Pieces[0].Select(n => (uint)n).ToArray();
            if (!RewardGrant.TryConsume(player, sync, cost)) return (Error("tip.not_material"), null);
            await RewardGrant.GrantAsync(player, sync, [g, d, p, l, 1]);
            RewardGrant.Save(player);
            return (new JsonObject(), sync);
        }

        var leave = api == "GirlCard_SetRoleLeave";
        if (request[leave ? "nValue" : "nFlag"] is not JsonValue flag ||
            !flag.TryGetValue<uint>(out var enabled) || enabled > 1) return (Error(), null);
        uint[] ids = leave ? Numbers(request["tbID"]) : [Value(request, "nCardID")];
        if (ids.Length == 0 || ids.Length > player.CharacterManager.CharacterData.Characters.Count)
            return (Error(), null);
        var entries = ids.Distinct().Select(player.CharacterManager.GetCharacterByGUID).ToArray();
        if (entries.Any(card => card is not { Count: > 0, Expiration: 0 })) return (Error(), null);
        var mask = leave ? ItemFlagEnum.FLAG_LEAVE : ItemFlagEnum.FLAG_ROLE_LIKE;
        var original = entries.Select(card => card!.Flag).ToArray();
        foreach (var card in entries)
        {
            card!.Flag = enabled == 1 ? card.Flag | mask : card.Flag & ~mask;
            sync.Items.Add(card.ToProto());
        }
        if (!DatabaseHelper.TrySaveDatabaseType(player.CharacterManager.CharacterData))
        {
            for (int i = 0; i < entries.Length; ++i) entries[i]!.Flag = original[i];
            return (Error(), null);
        }
        return (new JsonObject(), sync);
    }
}
