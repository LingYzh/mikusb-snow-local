using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Database.Character;
using MikuSB.GameServer.Game.Activity;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Girl;

[CallGSApi("GirlCard_ProLevelPromote")]
public class GirlCard_ProLevelPromote : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        var player = connection.Player!;
        var request = ScriptRequest.Parse(param);
        var card = PresentationChange.Card(player, Value(request, "nID"));
        if (card == null || card.ProLevel >= 3 || !CanPromote(card) ||
            request!.ContainsKey("nBeforeProLevel") && (request["nBeforeProLevel"] is not JsonValue before ||
                !before.TryGetValue<uint>(out var level) || level != card.ProLevel)) return Reject();
        using var receipt = new CardProgressReceipt(player, card);
        card.ProLevel++;
        var sync = new NtfSyncPlayer { Items = { card.ToProto() } };
        OfflineActivityQuests.RecordSevenDayInventory(player, sync);
        if (!receipt.Commit()) return Reject();
        return CallGSRouter.SendScript(connection, nameof(GirlCard_ProLevelPromote), "{}", sync);

        Task Reject() => CallGSRouter.SendScript(connection, nameof(GirlCard_ProLevelPromote), """{"sErr":"error.BadParam"}""");
    }

    private static bool CanPromote(CharacterInfo card)
    {
        var row = Rows("item/card/prolevel").FirstOrDefault(r =>
            GameResourceTemplateId.FromGdpl(Numbers(r["GDPL"])) == card.TemplateId);
        if (row?[$"Condition{card.ProLevel + 1}"] is not JsonArray { Count: > 0 } conditions) return false;
        foreach (var condition in conditions)
        {
            var parts = Numbers(condition);
            if (parts.Length != 6 || GameResourceTemplateId.FromGdpl(parts[1..5]) != card.TemplateId) return false;
            // Condition.lua: role level and active master nodes (the ninth bit of each branch).
            var met = parts[0] switch
            {
                6 => card.Level >= parts[5],
                7 => card.Spines.Take(6).Count(mask => (mask & (1u << 8)) != 0) >= parts[5],
                _ => false
            };
            if (!met) return false;
        }
        return true;
    }
}
