using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database.Character;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Game.Character;

internal static class CardBreakCosts
{
    // RoleBreak.lua reads the ordinary sheet in 5 groups of 9. The special sheet has 4 single steps.
    internal static uint Limit(CardExcel card) => card.BreakMatID > 10000 ? 4u : 45u;
    internal static CardExcel? Template(CharacterInfo card) =>
        GameData.CardData.Values.FirstOrDefault(c =>
            GameResourceTemplateId.FromGdpl(c.Genre, c.Detail, c.Particular, c.Level) == card.TemplateId);

    internal static uint[]? Cost(CardExcel template, uint next)
    {
        if (next == 0 || next > Limit(template)) return null;
        if (template.BreakMatID > 10000)
        {
            if (!GameData.SpecialBreakData.TryGetValue(template.BreakMatID, out var table) ||
                table.GetItems(next) is not [var special] || special.Count != 5 || special.Any(x => x <= 0))
                return null;
            return special.Select(x => (uint)x).ToArray();
        }

        var row = Rows("item/cardbreak/break").FirstOrDefault(r => Value(r, "ID") == template.BreakMatID);
        var field = $"{(next - 1) / 9 + 1}Items{(next - 1) % 9 + 1}";
        if (row?[field] is not JsonArray { Count: 1 } costs) return null;
        var cost = Numbers(costs[0]);
        return cost is [5, 4, > 0, > 0, > 0] ? cost : null;
    }
}
