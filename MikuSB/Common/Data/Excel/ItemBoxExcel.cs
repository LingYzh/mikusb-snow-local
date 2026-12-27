namespace MikuSB.Data.Excel;

[ResourceEntity("item/box.json")]
public sealed class ItemBoxExcel : ExcelResource
{
    public uint Index { get; set; }
    public string ObtainType { get; set; } = "Fix";
    public uint[] GDPLN { get; set; } = [];
    public int? Group { get; set; }
    public int? Weight { get; set; }
    public override uint GetId() => Index;

    public override void Loaded()
    {
        if (Index == 0 || GDPLN.Length is not (4 or 5))
            return;
        if (!GameData.ItemBoxes.TryGetValue(Index, out var entries))
            GameData.ItemBoxes[Index] = entries = [];
        entries.Add(this);
    }
}
