using System.Numerics;
using System.Text.Json;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Reward;

namespace MikuSB.GameServer.Game.House;

internal sealed partial class OfflineHouse
{
    internal readonly record struct Placement(uint Pos, uint ClipId, uint RotId);

    private uint NextMap()
    {
        var level = Math.Min(30u, Level(HouseLevel));
        var choices = GameData.HousePuzzleMaps.Values.Where(m => m.MapId != 17 && m.MapId != Read(MapId)
            && m.MinLevel <= level && level <= m.MaxLevel && m.Weight > 0).ToArray();
        if (choices.Length == 0)
            return GameData.HousePuzzleMaps.Keys.FirstOrDefault();
        var roll = Random.Shared.Next(choices.Sum(m => m.Weight));
        return choices.First(m => (roll -= m.Weight) < 0).MapId;
    }

    private void StartMap(uint map)
    {
        Set(MapId, map);
        StoreLayout("[]");
        var messages = GameData.HousePuzzleMessages;
        if (map != 0 && messages.Count > 0)
            Set(3064, messages[Random.Shared.Next(messages.Count)]);
    }

    public bool RedrawPuzzle()
    {
        if (Read(MapId) == 0 || Read(Redraws) == 0)
            return false;
        var map = NextMap();
        if (map == 0 || map == Read(MapId))
            return false;
        Set(Redraws, Read(Redraws) - 1);
        StartMap(map);
        return true;
    }

    private string? Layout => player.Data.StrAttrs.FirstOrDefault(a => a.Gid == Group && a.Sid == MapState)?.Val;

    private void StoreLayout(string layout)
    {
        if (Layout == layout)
            return;
        player.SetStrAttr(Group, MapState, layout);
        if (sync != null)
            sync.CustomStr[player.ToShiftedAttrKey(Group, MapState)] = layout;
        Changed = true;
    }

    private uint Reserved(uint clip)
    {
        if (Layout is not { Length: > 2 } saved)
            return 0;
        try { return (uint)(JsonSerializer.Deserialize<Placement[]>(saved)?.Count(p => p.ClipId == clip) ?? 0); }
        catch (JsonException) { return uint.MaxValue; }
    }

    private bool ValidateLayout(Placement[] pieces, out ulong occupied, out Dictionary<uint, uint> used)
    {
        occupied = 0;
        used = [];
        if (pieces.Length > 64 || !GameData.HousePuzzleMaps.TryGetValue(Read(MapId), out var map))
            return false;
        foreach (var piece in pieces)
        {
            if (piece.Pos > 77 || !GameData.HouseClips.TryGetValue((piece.ClipId, piece.RotId), out var shape)
                || shape.Mask == 0)
                return false;
            var x = (int)(piece.Pos / 10) + shape.StartOffset[0];
            var y = (int)(piece.Pos % 10) + shape.StartOffset[1];
            if (x < 0 || y < 0 || x + shape.Width > map.MapSize[0] + 1 || y + shape.Height > map.MapSize[1] + 1)
                return false;
            var mask = shape.Mask << (y * 8 + x);
            if ((mask & map.Mask) != mask || (mask & occupied) != 0)
                return false;
            occupied |= mask;
            used[piece.ClipId] = used.GetValueOrDefault(piece.ClipId) + 1;
            if (used[piece.ClipId] > Owned(piece.ClipId))
                return false;
        }
        return true;
    }

    private static string Serialize(Placement[] pieces) =>
        JsonSerializer.Serialize(pieces.OrderBy(p => p.Pos).ThenBy(p => p.ClipId).ThenBy(p => p.RotId));

    public bool SaveLayout(Placement[] pieces)
    {
        if (pieces.Length != 0 && !ValidateLayout(pieces, out _, out _))
            return false;
        StoreLayout(Serialize(pieces));
        return true;
    }

    public async Task<List<uint[]>> CompletePuzzle(Placement[] pieces)
    {
        // The client saves the layout before confirmation. Clearing it makes a retry harmless.
        if (sync == null || pieces.Length == 0 || !ValidateLayout(pieces, out var mask, out var used) ||
            Layout != Serialize(pieces))
            return [];

        var map = GameData.HousePuzzleMaps[Read(MapId)];
        var filled = BitOperations.PopCount(mask);
        var total = BitOperations.PopCount(map.Mask);
        var rewards = new Dictionary<ulong, uint[]>();
        foreach (var row in map.PercentReward)
            Add(row, (uint)(((long)row[4] * filled + total - 1) / total));
        if (mask == map.Mask)
            foreach (var row in map.CompleteReward)
                Add(row, row[4]);
        foreach (var (clip, count) in used)
        {
            var type = GameData.HouseClipTypes[clip];
            if (type.IsSp == 1)
                foreach (var row in type.SpecialAwards)
                    Add(row, count * row[4]);
        }
        if (rewards.Count == 0) return [];

        foreach (var (clip, count) in used)
            SpendClips(clip, count);
        await RewardGrant.GrantManyAsync(player, sync, rewards.Values);
        OfflineActivityQuests.RecordEvent(player, sync, 334, 1, 1);
        if (mask == map.Mask)
            OfflineActivityQuests.RecordEvent(player, sync, 118, 0, 1);
        var remaining = Read(MapsLeft);
        StartMap(remaining == 0 ? 0 : NextMap());
        if (remaining > 0)
            Set(MapsLeft, remaining - 1);
        return rewards.Values.ToList();

        void Add(IReadOnlyList<uint> row, uint count)
        {
            if (count == 0)
                return;
            var key = GameResourceTemplateId.FromGdpl(row);
            if (!rewards.TryGetValue(key, out var item))
                rewards[key] = item = [row[0], row[1], row[2], row[3], 0];
            item[4] += count;
        }
    }
}
