using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MikuSB.Data.Excel;

[ResourceEntity("chapter/chapter_main.json")]
public sealed class ChapterMainExcel : ExcelResource
{
    public uint ID { get; set; }
    public uint Difficult { get; set; }
    public uint[] Level { get; set; } = [];
    [JsonProperty("StarAward")] private JToken? StarAwardRaw { get; set; }
    [JsonIgnore] public List<(uint Stars, List<List<uint>> Rewards)> Awards { get; } = [];
    [JsonIgnore] public HashSet<uint> LevelIds { get; } = [];
    public override uint GetId() => ID;

    public override void Loaded()
    {
        // The exported table keys tiers by threshold. Lua requests its 1-based position.
        if (StarAwardRaw is JObject awards)
            foreach (var entry in awards.Properties())
                if (uint.TryParse(entry.Name, out var stars))
                    Awards.Add((stars, JsonTokenLists.ReadUIntTable(entry.Value)));
        Awards.Sort((a, b) => a.Stars.CompareTo(b.Stars));
        LevelIds.UnionWith(Level);
        GameData.MainChapters[(ID, Difficult)] = this;
        if (ID == 25 && Difficult == 1)
            GameData.PrologueLevels.UnionWith(Level);
    }
}

[ResourceEntity("chapter/level.json")]
public class ChapterLevelExcel : ExcelResource
{
    public uint ID { get; set; }
    [JsonProperty("StarCondition")] private JToken? StarCondition { get; set; }
    [JsonIgnore] public uint StarMask { get; private set; }
    [JsonProperty("FirstDropID")] private JToken? FirstDropIdRaw { get; set; }
    [JsonProperty("BaseDropID")] private JToken? BaseDropIdRaw { get; set; }
    [JsonProperty("RandomDropID")] private JToken? RandomDropIdRaw { get; set; }
    [JsonProperty("ShowAward")] private JToken? ShowAwardRaw { get; set; }
    [JsonProperty("ShowFirstAward")] private JToken? ShowFirstAwardRaw { get; set; }
    [JsonProperty("PlayerExp")] private JToken? PlayerExpRaw { get; set; }
    [JsonProperty("ConsumeVigor")] private JToken? ConsumeVigor { get; set; }

    [JsonIgnore] public List<uint> FirstDropIds => JsonTokenLists.ReadUIntList(FirstDropIdRaw);
    [JsonIgnore] public List<uint> BaseDropIds => JsonTokenLists.ReadUIntList(BaseDropIdRaw);
    [JsonIgnore] public List<uint> RandomDropIds => JsonTokenLists.ReadUIntList(RandomDropIdRaw);
    [JsonIgnore] public List<List<uint>> ShowAward => JsonTokenLists.ReadUIntTable(ShowAwardRaw);
    [JsonIgnore] public List<List<uint>> ShowFirstAward => JsonTokenLists.ReadUIntTable(ShowFirstAwardRaw);
    [JsonIgnore] public int PlayerExp => (int)JsonTokenLists.ReadUInt(PlayerExpRaw);
    [JsonIgnore] public uint VigorCost => (uint)JsonTokenLists.ReadUIntList(ConsumeVigor).Sum(cost => (long)cost);

    public override uint GetId() => ID;

    public override void Loaded()
    {
        // Some three-condition rows still contain symbolic Lua values rather than JSON arrays.
        var count = StarCondition switch
        {
            JArray conditions => conditions.Count,
            { Type: JTokenType.String } text => text.ToString().Count(c => c == '{') - 1,
            _ => 0
        };
        StarMask = (1u << Math.Clamp(count, 0, 8)) - 1;
        GameData.ChapterLevelData.Add(ID, this);
    }
}
