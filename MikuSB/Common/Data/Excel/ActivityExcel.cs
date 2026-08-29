using Newtonsoft.Json;

namespace MikuSB.Data.Excel;

[ResourceEntity("activity/activities.json")]
public sealed class ActivityExcel : ExcelResource
{
    [JsonProperty("Id")] public uint Id { get; set; }
    [JsonProperty("GroupId")] public uint GroupId { get; set; }
    [JsonProperty("Class")] public string Class { get; set; } = string.Empty;
    [JsonProperty("StartTime")] public string StartTime { get; set; } = string.Empty;

    public override uint GetId() => Id;

    public override void Loaded()
    {
        GameData.ActivityData[Id] = this;
    }
}
