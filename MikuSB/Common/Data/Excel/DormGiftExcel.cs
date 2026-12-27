namespace MikuSB.Data.Excel;

[ResourceEntity("item/templates/dorm_gift.json")]
public class DormGiftExcel : ExcelResource
{
    public uint Genre { get; set; }
    public uint Detail { get; set; }
    public uint Particular { get; set; }
    public uint Level { get; set; }
    public uint Param1 { get; set; }
    public string I18n { get; set; } = "";

    public static uint Key(uint genre, uint detail, uint particular, uint level) =>
        (genre << 24) | (detail << 16) | (particular << 8) | level;

    public override uint GetId() => Key(Genre, Detail, Particular, Level);

    public override void Loaded()
    {
        GameData.DormGiftData.Add(GetId(), this);
    }
}
