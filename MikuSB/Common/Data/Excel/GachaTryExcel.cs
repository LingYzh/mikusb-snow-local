using Newtonsoft.Json;

namespace MikuSB.Data.Excel;

[ResourceEntity("activity/gacha_try/gacha_try.json")]
public sealed class GachaTryExcel : ExcelResource
{
    [JsonProperty("ActId")] public uint ActId { get; set; }
    [JsonProperty("TryGirl")] public List<uint> TryGirl { get; set; } = [];

    public override uint GetId() => ActId;

    public override void Loaded()
    {
        GameData.GachaTryData[ActId] = this;
    }
}
