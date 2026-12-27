using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MikuSB.Data.Excel;

[ResourceEntity("battlepass/timelist.json")]
public class BattlePassTimeExcel : ExcelResource
{
    [JsonProperty("ID")] public uint Id { get; set; }
    [JsonProperty("StartTime")] public string StartTime { get; set; } = "";
    [JsonProperty("EndTime")] public string EndTime { get; set; } = "";
    [JsonProperty("BuyStartTime")] public string BuyStartTime { get; set; } = "";
    [JsonProperty("BuyEndTime")] public string BuyEndTime { get; set; } = "";
    [JsonProperty("Condition")] public string Condition { get; set; } = "";
    [JsonProperty("ExpStep")] public uint ExpStep { get; set; }
    [JsonProperty("MaxExPerWeek")] public uint MaxExPerWeek { get; set; }
    public uint[] Daily { get; set; } = [];
    public uint[] Weekly { get; set; } = [];
    public uint[] Normal { get; set; } = [];
    [JsonProperty("NormalBox")] private JToken? NormalBoxRaw { get; set; }
    [JsonProperty("AdvanceBox")] private JToken? AdvanceBoxRaw { get; set; }
    [JsonIgnore] public List<uint> NormalBox => JsonTokenLists.ReadUIntList(NormalBoxRaw);
    [JsonIgnore] public List<uint> AdvanceBox => JsonTokenLists.ReadUIntList(AdvanceBoxRaw);

    public override uint GetId() => Id;

    public override void Loaded()
    {
        GameData.BattlePassTimeData[Id] = this;
    }
}

[ResourceEntity("battlepass/levellist.json")]
public sealed class BattlePassLevelExcel : ExcelResource
{
    public uint ID { get; set; }
    public uint Level { get; set; }
    public uint[] NormalAward { get; set; } = [];
    public uint[] AdvanceAward { get; set; } = [];
    public override uint GetId() => ID << 16 | Level;

    public override void Loaded()
    {
        if (!GameData.BattlePassLevels.TryGetValue(ID, out var levels))
            GameData.BattlePassLevels[ID] = levels = [];
        levels[Level] = this;
    }
}
