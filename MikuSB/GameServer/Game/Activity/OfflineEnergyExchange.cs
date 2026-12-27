using System.Text.Json;
using MikuSB.Data;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Activity;

internal static class OfflineEnergyExchange
{
    private const uint ClaimGroupId = 54;
    private static readonly IReadOnlyDictionary<uint, Node> Nodes = LoadGraph();
    private static readonly uint MaximumEnergy = (uint)Nodes.Values.Sum(node => (long)node.Cost);
    private static readonly uint[] ActivityIds = GameData.ActivityData.Values
        .Where(row => row.Class == "energy_exchange" && OfflineActivityState.IsPublished(row.Id))
        .Select(row => row.Id)
        .ToArray();

    public static void AddVigor(PlayerInstance player, NtfSyncPlayer sync, uint vigor)
    {
        // The offline stage flow uses the configured cost for event progress.
        foreach (var id in ActivityIds)
        {
            var energy = GetEnergy(player, id);
            var updated = (uint)Math.Min(MaximumEnergy, energy.Val + (ulong)vigor);
            if (energy.Val != updated)
            {
                energy.Val = updated;
                RewardGrant.SyncAttr(player, sync, energy);
            }
        }
    }

    public static async Task<ClaimResult> Claim(PlayerInstance player, NtfSyncPlayer sync, uint activityId, uint nodeId)
    {
        if (!ActivityIds.Contains(activityId) || !Nodes.TryGetValue(nodeId, out var node))
            return new("error.BadParam");

        var raw = player.Data.StrAttrs.FirstOrDefault(row => row.Gid == ClaimGroupId && row.Sid == activityId)?.Val;
        var claimed = raw is null ? new Dictionary<uint, bool>() : JsonSerializer.Deserialize<Dictionary<uint, bool>>(raw) ?? [];
        if (claimed.GetValueOrDefault(nodeId))
            return new("ui.EnergyExchange_Got");
        var energy = GetEnergy(player, activityId);
        if (energy.Val < node.Cost)
            return new("ui.EnergyExchange_no_enough");
        if (node.Predecessors.Length > 0 && !node.Predecessors.Any(id => claimed.GetValueOrDefault(id)))
            return new("ui.EnergyExchange_no_match");

        await RewardGrant.GrantAsync(player, sync, node.Reward);
        energy.Val -= node.Cost;
        claimed[nodeId] = true;
        var state = JsonSerializer.Serialize(claimed);
        player.SetStrAttr(ClaimGroupId, activityId, state);
        sync.CustomStr[player.ToShiftedAttrKey(ClaimGroupId, activityId)] = state;
        RewardGrant.SyncAttr(player, sync, energy);
        RewardGrant.Save(player);
        return new(null, node.Reward);
    }

    private static PlayerAttr GetEnergy(PlayerInstance player, uint id) =>
        RewardGrant.GetOrCreateAttr(player, OfflineActivityState.GroupId, id * 10 + 3);

    private static Dictionary<uint, Node> LoadGraph()
    {
        using var stream = typeof(OfflineEnergyExchange).Assembly.GetManifestResourceStream("OfflineEnergyExchangeGraph")
            ?? throw new InvalidOperationException("Offline energy exchange graph is missing");
        using var document = JsonDocument.Parse(stream);
        var nodes = new Dictionary<uint, Node>();
        uint[] previous = [0, 0, 0];
        foreach (var column in document.RootElement.EnumerateArray())
        {
            uint[][] predecessors =
            [
                [previous[0] != 0 ? previous[0] : previous[1]],
                [previous[0], previous[2]],
                [previous[2] != 0 ? previous[2] : previous[1]]
            ];
            var current = new uint[3];
            for (var index = 0; index < current.Length; index++)
            {
                var cell = column[index];
                if (cell.ValueKind == JsonValueKind.Null)
                    continue;

                var id = cell[0].GetUInt32();
                current[index] = id;
                nodes.Add(id, new Node(cell[1].GetUInt32(),
                    cell[2].EnumerateArray().Select(value => value.GetUInt32()).ToArray(),
                    predecessors[index].Where(value => value != 0).ToArray()));
            }
            previous = current;
        }
        return nodes;
    }

    private sealed record Node(uint Cost, uint[] Reward, uint[] Predecessors);
    internal sealed record ClaimResult(string? Error, uint[]? Reward = null);
}
