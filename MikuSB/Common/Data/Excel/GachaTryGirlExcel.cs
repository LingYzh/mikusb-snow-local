using Newtonsoft.Json;

namespace MikuSB.Data.Excel;

[ResourceEntity("activity/gacha_try/try_girl.json")]
public sealed class GachaTryGirlExcel : ExcelResource
{
    [JsonProperty("ID")] public uint Id { get; set; }
    [JsonProperty("Girl")] public List<uint> Girl { get; set; } = [];
    [JsonProperty("Reward")] public List<List<uint>> Reward { get; set; } = [];
    [JsonProperty("TrialId")] public uint TrialId { get; set; }
    [JsonProperty("LevelId")] public uint LevelId { get; set; }

    public override uint GetId() => Id;

    public override void Loaded()
    {
        GameData.GachaTryGirlData[Id] = this;
    }
}
