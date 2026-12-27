using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Globalization;

namespace MikuSB.Data.Excel;

[ResourceEntity("challenge/climbtower/climb_tower_time.json")]
public class ClimbTowerTimeExcel : ExcelResource
{
    [JsonProperty("ID")] public uint ID { get; set; }
    [JsonProperty("StartTime")] public string StartTime { get; set { field = value; Start = ParseTime(value); } } = "";
    [JsonProperty("EndTime")] public string EndTime { get; set { field = value; End = ParseTime(value); } } = "";
    [JsonIgnore] public DateTime? Start { get; private set; }
    [JsonIgnore] public DateTime? End { get; private set; }
    [JsonProperty("Level1")] public List<List<uint>> Level1 { get; set; } = [];
    [JsonProperty("Level2")] public JToken? Level2Raw { get; set { field = value; advanced = ParseGroups(value); } }
    private IReadOnlyList<IReadOnlyList<uint>> advanced = [];

    private static DateTime? ParseTime(string? raw) =>
        DateTime.TryParseExact(raw?.Trim().Trim('[', ']'), "yyyyMMddHHmm",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var value) ? value : null;

    public override uint GetId() => ID;

    public override void Loaded()
    {
        GameData.ClimbTowerTimeData[ID] = this;
    }

    public IReadOnlyList<IReadOnlyList<uint>> GetLevelGroups(int type) => type == 1 ? Level1 : advanced;

    private static IReadOnlyList<IReadOnlyList<uint>> ParseGroups(JToken? raw)
    {
        if (raw is JArray)
        {
            return raw
                .Children()
                .OfType<JArray>()
                .Select(x => (IReadOnlyList<uint>)x.Values<uint>().ToList())
                .ToList();
        }

        if (raw is JObject)
        {
            return raw
                .Children<JProperty>()
                .Select(x => new
                {
                    Key = uint.TryParse(x.Name, CultureInfo.InvariantCulture, out var key) ? key : 0u,
                    Value = x.Value.Type == JTokenType.Integer ? x.Value.Value<uint>() : 0u
                })
                .Where(x => x.Key > 0 && x.Value > 0)
                .OrderBy(x => x.Key)
                .Select(x => (IReadOnlyList<uint>)new List<uint> { x.Key, x.Value })
                .ToList();
        }

        return [];
    }
}
