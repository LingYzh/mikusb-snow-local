using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MikuSB.Data.Excel;

[ResourceEntity("activity/activities.json")]
public sealed class ActivityExcel : ExcelResource
{
    [JsonProperty("Id")] public uint Id { get; set; }
    [JsonProperty("GroupId")] public uint GroupId { get; set; }
    [JsonProperty("Class")] public string Class { get; set; } = string.Empty;
    [JsonProperty("StartTime")] public string StartTime { get; set; } = string.Empty;
    [JsonProperty("CustomData")] public JToken? CustomData { get; set; }
    [JsonProperty("CustomData1")] public JToken? CustomData1 { get; set; }
    [JsonProperty("CantRecvAward")] public uint? CantRecvAward { get; set; }
    [JsonProperty("Daily")] public JToken? Daily { get; set; }
    [JsonProperty("Weekly")] public JToken? Weekly { get; set; }
    [JsonProperty("Normal")] public JToken? Normal { get; set; }

    public override uint GetId() => Id;

    public override void Loaded()
    {
        GameData.ActivityData[Id] = this;
    }
}
