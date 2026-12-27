namespace MikuSB.Data.Excel;

[ResourceEntity("item/card/prolevel.json")]
public sealed class CardProLevelExcel : ExcelResource
{
    public uint[] GDPL { get; set; } = [];
    public List<List<uint>> Award1 { get; set; } = [];
    public List<List<uint>> Award2 { get; set; } = [];
    public List<List<uint>> Award3 { get; set; } = [];

    public override uint GetId() => GDPL.Length == 4 ? GDPL[1] << 16 | GDPL[2] : 0;

    public override void Loaded()
    {
        if (GDPL.Length == 4)
            GameData.CardProLevels[GameResourceTemplateId.FromGdpl(GDPL)] = this;
    }
}
