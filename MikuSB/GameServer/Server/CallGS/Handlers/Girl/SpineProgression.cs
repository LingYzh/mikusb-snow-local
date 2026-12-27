using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database.Character;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Girl;

internal sealed class SpineProgression(CharacterInfo card, SpineExcel spine, SpineStrData state)
{
    private const int Branches = 6, Nodes = 9;
    private const uint Complete = 1u << (Nodes - 1);
    private int Progress => Math.Min(Branches, 1 + card.Spines.Take(Branches).Count(bits => (bits & Complete) != 0));
    internal uint ActiveBranch => state.Ns != 0 ? (uint)state.Ns :
        (uint)Enumerable.Range(1, Branches).FirstOrDefault(i => (card.Spines.ElementAtOrDefault(i - 1) & Complete) == 0);

    private JsonObject? Conditions(int progress)
    {
        var id = spine.GetNodeReq(progress);
        return id == 0 ? null : Rows("item/skill/nodecondition").FirstOrDefault(row => Value(row, "ID") == id);
    }

    // The client prices the next branch by the number of completed branches, regardless of selection order.
    internal string? Unlock(PlayerInstance player, NtfSyncPlayer sync, uint branch, uint[] nodes)
    {
        const string bad = "error.BadParam";
        if (branch is 0 or > Branches || nodes.Length is 0 or > Nodes ||
            state.Ns != 0 && state.Ns != branch && (card.Spines.ElementAtOrDefault(state.Ns - 1) & Complete) == 0 ||
            Conditions(Progress) is not { } table)
            return bad;
        int slot = (int)branch - 1;
        uint mask = card.Spines.ElementAtOrDefault(slot);
        var costs = new uint[2];
        foreach (var node in nodes)
        {
            if (node is 0 or > Nodes || table[$"Node{node}Condition"] is not JsonObject condition ||
                table[$"Node{node}Cost"] is not JsonArray { Count: > 0 } rows)
                return bad;
            uint bit = 1u << ((int)node - 1);
            if ((mask & bit) != 0) return "tip.girlcard_alread_break";
            if (card.Level < Value(condition, "1")) return "tip.lv_lower";
            var previous = Value(condition, "2");
            if (previous > Nodes || previous != 0 && (mask & (1u << ((int)previous - 1))) == 0)
                return "tip.pre_node_condition_fail";
            if (!AddMaterials(rows, 1, costs)) return bad;
            mask |= bit;
        }

        var payments = new uint[2];
        for (int i = 0; i < costs.Length; ++i)
        {
            payments[i] = costs[i] - Math.Min(costs[i], (uint)state.Tbn[i]);
            if (payments[i] == 0) continue;
            var template = GameResourceTemplateId.FromGdpl(5, 9, 1, (uint)i + 2);
            var item = player.InventoryManager.InventoryData.Items.Values.FirstOrDefault(x => x.TemplateId == template);
            if (item == null || item.ItemCount < payments[i] || InventoryFlags.Protected(item) ||
                InventoryExpiry.Expired(item, DateTimeOffset.UtcNow.ToUnixTimeSeconds())) return "tip.not_material";
        }
        for (int i = 0; i < costs.Length; ++i)
        {
            state.Tbn[i] -= (int)(costs[i] - payments[i]);
            if (payments[i] > 0)
                RewardGrant.TryConsumeItem(player, sync, GameResourceTemplateId.FromGdpl(5, 9, 1, (uint)i + 2), payments[i]);
        }
        while (card.Spines.Count <= slot) card.Spines.Add(0);
        card.Spines[slot] = mask;
        state.Ns = (mask & Complete) != 0 ? 0 : (int)branch;
        return null;
    }

    internal bool TryReset(out List<uint[]> returned)
    {
        returned = [];
        // tbn is a per-card credit, never a transferable inventory grant. The partial branch is priced last.
        var refunds = new uint[2];
        int progress = 1;
        foreach (var branch in Enumerable.Range(1, Branches).OrderBy(i => i == state.Ns))
        {
            uint mask = card.Spines.ElementAtOrDefault(branch - 1) & 511;
            if (mask == 0) continue;
            if (Conditions(progress++) is not { } table) return false;
            for (var node = 1; node <= Nodes; ++node)
            {
                if ((mask & (1u << (node - 1))) == 0) continue;
                if (table[$"Node{node}Refund"] is not JsonArray { Count: > 0 } rows ||
                    !AddMaterials(rows, 2, refunds)) return false;
            }
        }
        if (progress == 1) return false;
        for (int i = 0; i < refunds.Length; ++i)
        {
            if (refunds[i] > int.MaxValue - state.Tbn[i]) return false;
            if (refunds[i] > 0) returned.Add([5, 9, 2, (uint)i + 2, refunds[i]]);
        }
        for (int i = 0; i < refunds.Length; ++i) state.Tbn[i] += (int)refunds[i];
        for (int i = 0; i < Math.Min(card.Spines.Count, Branches); ++i) card.Spines[i] &= ~511u;
        state.Ns = 0;
        return true;
    }

    private static bool AddMaterials(JsonArray rows, uint particular, uint[] counts)
    {
        foreach (var row in rows)
        {
            var item = Numbers(row);
            if (item is not [5, 9, _, 2 or 3, > 0] || item[2] != particular ||
                item[4] > int.MaxValue - counts[item[3] - 2]) return false;
            counts[item[3] - 2] += item[4];
        }
        return true;
    }
}
