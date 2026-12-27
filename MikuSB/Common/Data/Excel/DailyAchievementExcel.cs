using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MikuSB.Data.Excel;

[ResourceEntity("achievement/achievement.json")]
public sealed class DailyAchievementExcel : ExcelResource
{
    public uint ID { get; set; }
    public uint Group { get; set; }
    public uint? Type { get; set; }
    public uint? PreID { get; set; }
    public uint? ChapterGroup { get; set; }
    public string? StartTime { get; set; }
    public string? EndTime { get; set; }
    [JsonProperty("ResetDay")] private JToken? ResetData { get; set; }
    [JsonProperty("AchievementPoint")] private JToken? PointData { get; set; }
    [JsonProperty("CheckValue")] private JToken? TargetData { get; set; }
    [JsonProperty("Param")] private JToken? ParamData { get; set; }
    [JsonProperty("Rewards")] private JToken? RewardData { get; set; }

    public uint Points { get; private set; }
    public uint Target { get; private set; }
    public List<uint> Keys { get; private set; } = [];
    public bool FollowsTowerCycle { get; private set; }
    public List<List<uint>> Awards { get; private set; } = [];

    public override uint GetId() => ID;

    public override void Loaded()
    {
        if (Group is < 1 or > 5 || ID == 0 || !Type.HasValue && Group != 5)
            return;
        Points = JsonTokenLists.ReadUInt(PointData);
        Target = Math.Max(1u, JsonTokenLists.ReadUInt(TargetData));
        // Some conditions use -1 as a wildcard. Chapter tasks wrap the accepted level IDs in Param[2].
        var parameters = Type == 350 && ParamData is JArray { Count: > 1 } ? ParamData[1] : ParamData;
        Keys = parameters is JArray values
            ? values.Where(v => v.Type == JTokenType.Integer).Select(v => v.Value<long>() == -1 ? uint.MaxValue : v.Value<uint>()).ToList()
            : JsonTokenLists.ReadUIntList(parameters);
        FollowsTowerCycle = Group == 2 && JsonTokenLists.ReadUIntList(ResetData).Contains(2u);
        Awards = JsonTokenLists.ReadUIntTable(RewardData);
        if (Group == 1)
            GameData.DailyAchievements[ID] = this;
        else
            GameData.AchievementTasks[ID] = this;
    }
}

[ResourceEntity("achievement/point_reward.json")]
public sealed class DailyPointRewardExcel : ExcelResource
{
    public uint Group { get; set; }
    public uint AchievementPoint { get; set; }
    public List<List<uint>> Rewards { get; set; } = [];

    public override uint GetId() => AchievementPoint;

    public override void Loaded()
    {
        if (Group == 1 && AchievementPoint > 0 && Rewards.Count > 0)
            GameData.DailyPointRewards.Add(this);
    }

    public override void Finalized() =>
        GameData.DailyPointRewards.Sort((left, right) => left.AchievementPoint.CompareTo(right.AchievementPoint));
}
