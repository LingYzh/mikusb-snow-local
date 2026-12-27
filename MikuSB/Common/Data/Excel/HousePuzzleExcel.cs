using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MikuSB.Data.Excel;

[ResourceEntity("house/puzzle/clips.json")]
public sealed class HouseClipExcel : ExcelResource
{
    public uint ClipId { get; set; }
    public uint RoaId { get; set; }
    public int[] StartOffset { get; set; } = [];
    public JToken? ClipInfo { get; set; }
    public uint? DefaultNum { get; set; }
    public uint CanGetByDrop { get; set; }
    public uint CanGC { get; set; }
    public uint? DropWeight { get; set; }
    public uint CanGetFromSendWish { get; set; }
    public uint? SendWishDropWeight { get; set; }
    public uint IsSp { get; set; }
    [JsonProperty("SpReward")] private JToken? SpecialRaw { get; set; }
    [JsonIgnore] public List<List<uint>> SpecialAwards { get; private set; } = [];
    [JsonIgnore] public ulong Mask { get; private set; }
    [JsonIgnore] public int Width { get; private set; }
    [JsonIgnore] public int Height { get; private set; }

    public override uint GetId() => ClipId * 10 + RoaId;

    public override void Loaded()
    {
        if (ClipId is 0 or > 30 || RoaId is 0 or > 4 || StartOffset.Length != 2)
            return;
        GameData.HouseClips[(ClipId, RoaId)] = this;
        if (RoaId == 1)
        {
            SpecialAwards = JsonTokenLists.ReadUIntTable(SpecialRaw);
            GameData.HouseClipTypes[ClipId] = this;
        }
    }

    public override void AfterAllDone()
    {
        if (RoaId != 1)
            return;
        var rotations = new HouseClipExcel[4];
        for (uint i = 0; i < 4; i++)
        {
            if (!GameData.HouseClips.TryGetValue((ClipId, i + 1), out var row))
                return;
            rotations[i] = row;
        }

        // The table exporter converted two-column rows into key/value objects. Use an intact
        // orientation when possible. For 2x2 pieces the four leading keys are the four corners.
        var first = Array.FindIndex(rotations, r => r.ClipInfo is JArray);
        int[][] grid;
        if (first >= 0)
            grid = rotations[first].ClipInfo!.ToObject<int[][]>()!;
        else
        {
            var corners = rotations.Select(r => (r.ClipInfo as JObject)?.Properties().FirstOrDefault()?.Name).ToArray();
            if (corners.Any(k => k is not ("0" or "1"))) return;
            int Corner(int n) => corners[n] == "1" ? 1 : 0;
            grid = [[Corner(0), Corner(1)], [Corner(3), Corner(2)]];
            first = 0;
        }
        if (grid.Length is 0 or > 8 || grid[0].Length is 0 or > 8 || grid.Any(row => row.Length != grid[0].Length))
            return;
        for (var i = 0; i < 4; i++)
        {
            var clip = rotations[(first + i) % 4];
            clip.Height = grid.Length;
            clip.Width = grid[0].Length;
            ulong mask = 0;
            var next = new int[clip.Width][];
            for (var x = 0; x < clip.Width; x++)
            {
                next[clip.Width - 1 - x] = new int[clip.Height];
                for (var y = 0; y < clip.Height; y++)
                {
                    if (grid[y][x] == 1)
                        mask |= 1UL << (y * 8 + x);
                    next[clip.Width - 1 - x][y] = grid[y][x];
                }
            }
            clip.Mask = mask;
            grid = next;
        }
    }
}

[ResourceEntity("house/puzzle/puzzle_map.json")]
public sealed class HousePuzzleMapExcel : ExcelResource
{
    public uint MapId { get; set; }
    public int[] MapSize { get; set; } = [];
    public int[][] MapInfo { get; set; } = [];
    public uint[][] PercentReward { get; set; } = [];
    public uint[][] CompleteReward { get; set; } = [];
    public uint MinLevel { get; set; }
    public uint MaxLevel { get; set; }
    public int Weight { get; set; }
    [JsonIgnore] public ulong Mask { get; private set; }
    public override uint GetId() => MapId;

    public override void Loaded()
    {
        if (MapSize is not [>= 0 and < 8, >= 0 and < 8])
            return;
        for (var y = 0; y <= MapSize[1]; y++)
            for (var x = 0; x <= MapSize[0]; x++)
                if (y >= MapInfo.Length || !MapInfo[y].Contains(x))
                    Mask |= 1UL << (8 * y + x);
        if (Mask != 0)
            GameData.HousePuzzleMaps[MapId] = this;
    }
}

[ResourceEntity("house/puzzle/drop_points.json")]
public sealed class HouseDropPointExcel : ExcelResource
{
    public uint PosId { get; set; }
    public override uint GetId() => PosId;
    public override void Loaded() => GameData.HouseDropPositions.Add(PosId);
}

[ResourceEntity("house/PuzzleMessage.json")]
public sealed class HousePuzzleMessageExcel : ExcelResource
{
    public uint Index { get; set; }
    public override uint GetId() => Index;
    public override void Loaded() => GameData.HousePuzzleMessages.Add(Index);
}

[ResourceEntity("house/SendPuzzleReward.json")]
public sealed class HouseSendClipExcel : ExcelResource
{
    public uint Index { get; set; }
    public uint NeedSendCount { get; set; }
    public uint ClipId { get; set; }
    public override uint GetId() => Index;
    public override void Loaded() => GameData.HouseSendClipRewards[Index] = this;
}
