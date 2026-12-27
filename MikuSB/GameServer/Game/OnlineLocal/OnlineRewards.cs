using MikuSB.Data;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Game.Inventory;
using System.Text.Json.Nodes;
using static MikuSB.GameServer.Game.OnlineLocal.OnlineTables;

namespace MikuSB.GameServer.Game.OnlineLocal;

internal static class OnlineRewards
{
    internal static bool CanGrant(uint[] item)
    {
        if (item.Length != 5 || item.Any(v => v == 0)) return false;
        var template = GameResourceTemplateId.FromGdpl(item);
        return item[0] switch
        {
            4 => GameData.OtherItemData.TryGetValue(template, out var box)
                ? !box.IsClosed && OnlineItems.CanOpen(box) : RewardGrant.CashId(template) != 0,
            5 => GameData.SuppliesData.ContainsKey(template),
            9 or 10 or 11 or 13 => GameData.ProfileData.Values.Any(r => r.Genre == item[0] &&
                r.Detail == item[1] && r.Particular == item[2] && r.Level == item[3]),
            _ => false
        };
    }

    // Reserve all components of a claim together. The grant layer caps both item stacks and
    // balances, so a receipt must stay payable when one component would be lost.
    internal sealed class ClaimSpace(OnlineState p)
    {
        private readonly Dictionary<(uint Cash, ulong Template), uint> remaining = [];

        // Login grants permanent profile items on unlocked saves. They already satisfy the
        // unique part of a reward, e.g. the badge paired with 1,500 pass XP in quest 21104.
        internal bool OwnsProfile(uint[] item)
        {
            if (item is not [9 or 10 or 11 or 13, _, _, _, 1] || !CanGrant(item)) return false;
            var template = GameResourceTemplateId.FromGdpl(item);
            return p.Player.InventoryManager.InventoryData.Items.Values.Any(v => v.TemplateId == template &&
                (uint)v.ItemType == item[0] && v.Expiration == 0 && v.ItemCount > 0);
        }

        internal bool TryReserve(params uint[][] items)
        {
            if (!items.All(CanGrant)) return false;
            var reservations = new Dictionary<(uint Cash, ulong Template), uint>();
            foreach (var item in items)
            {
                var template = GameResourceTemplateId.FromGdpl(item);
                var cash = item[0] == 4 ? RewardGrant.CashId(template) : 0;
                if (item[0] == 4 && cash == 0) continue;
                var key = (cash, cash != 0 ? 0UL : template);
                var amount = (ulong)item[4];
                if (cash != 0 && GameData.OtherItemData.TryGetValue(template, out var box))
                    amount *= box.LuaType == "cashbox" ? Math.Max(1u, box.Param2) : box.Param1;
                if (!remaining.TryGetValue(key, out var space))
                {
                    var capacity = cash != 0 ? uint.MaxValue : item[0] == 5
                        ? InventoryManager.GetSuppliesMaxCount(GameData.SuppliesData[template]) : 1u;
                    var held = cash != 0 ? p.Get(1, cash * 2 + 1) : p.Player.InventoryManager.InventoryData.Items.Values
                        .FirstOrDefault(v => v.TemplateId == template)?.ItemCount ?? 0;
                    space = capacity - Math.Min(held, capacity);
                }
                var reserved = reservations.GetValueOrDefault(key);
                if (amount == 0 || amount > space - reserved) return false;
                remaining[key] = space;
                reservations[key] = reserved + (uint)amount;
            }
            foreach (var (key, count) in reservations) remaining[key] -= count;
            return true;
        }
    }

    internal static JsonObject? Quest(uint id) => Row("achievement/activity_quest", id, "ID");

    internal static void Progress(OnlineState p, JsonObject task, uint amount)
    {
        var id = task.Number("ID");
        var current = p.Get(7, id);
        if ((current & 1) != 0) return;
        var next = Math.Min(amount, task.Number("CheckValue"));
        if (next > (current >> 1)) p.Set(7, id, next << 1);
    }

    // The online pages use the same group-7 progress/claim bits as the activity list.
    // XP boxes must update only their owning pass, never become a second inventory grant.
    internal static async Task<JsonArray> ClaimQuests(OnlineState p, IEnumerable<uint> allowed,
        uint[] requested, uint expGroup = 0, uint expSid = 0, uint expType = 0)
    {
        var visible = allowed.ToHashSet();
        var items = new List<uint[]>();
        var awarded = new List<uint[]>();
        var space = new ClaimSpace(p);
        p.Index(7);
        foreach (var id in requested)
        {
            if (!visible.Contains(id) || Quest(id) is not { } task) continue;
            var current = p.Get(7, id);
            var prerequisite = task.Number("PreID");
            if ((current & 1) != 0 || task.Number("CheckValue") == 0 ||
                (current >> 1) < task.Number("CheckValue") ||
                prerequisite != 0 && (p.Get(7, prerequisite) & 1) == 0) continue;
            var configured = Rewards(task["Rewards"]);
            if (configured.Length == 0 || (task["Rewards"] as JsonArray)?.Count != configured.Length) continue;
            var rewards = configured.Where(item => !space.OwnsProfile(item)).ToArray();
            var xp = rewards.Where(r => r is [4, 1, 20 or 39, _, _]).ToArray();
            var other = rewards.Except(xp).ToArray();
            if (!xp.All(r =>
                    expGroup == 184 && r[2] == 39 && r[3] == 1 ||
                    expGroup is 125 or 138 && r[2] == 20 && r[3] == expType) ||
                xp.Length > 0 && xp.Sum(r => (long)r[4]) > uint.MaxValue - p.Get(expGroup, expSid) ||
                !space.TryReserve(other))
                continue;
            foreach (var box in xp) p.Add(expGroup, expSid, box[4]);
            p.Set(7, id, current | 1);
            items.AddRange(other);
            awarded.AddRange(rewards);
        }
        if (items.Count > 0) await p.Grant(items);
        return RewardGrant.ToAwardArray(awarded);
    }

    internal static async Task<JsonArray> ClaimTiers(OnlineState p, JsonObject[] rows, uint[] requested,
        uint group, uint sid, long score, string target)
    {
        var rewards = new List<uint[]>();
        var mask = p.Get(group, sid);
        var space = new ClaimSpace(p);
        foreach (var id in requested)
        {
            if (id is 0 or > 30 || (mask & (1u << (int)id)) != 0) continue;
            var row = rows.FirstOrDefault(r => r.Number("Id") == id);
            if (row == null || row.Number(target) == 0 || score < row.Number(target)) continue;
            var items = Rewards(row["Rewards"]);
            if (items.Length == 0 || (row["Rewards"] as JsonArray)?.Count != items.Length || !space.TryReserve(items)) continue;
            mask |= 1u << (int)id;
            rewards.AddRange(items);
        }
        if (rewards.Count > 0) p.Set(group, sid, mask);
        return await p.Grant(rewards);
    }
}
