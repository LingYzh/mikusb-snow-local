using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MikuSB.Data.Excel;

[ResourceEntity("daily/level.json")]
public class DailyLevelExcel : ExcelResource
{
    public const uint CombatTrainingType = 99;
    public uint ID { get; set; }
    public uint Type { get; set; }
    [JsonProperty("Guarantee")] private JToken? GuaranteeRaw { get; set; }
    [JsonIgnore] public uint Guarantee => JsonTokenLists.ReadUInt(GuaranteeRaw);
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
        GameData.DailyLevelData.Add(ID, this);
    }
}

[ResourceEntity("daily/daily.json")]
public sealed class DailyCategoryExcel : ExcelResource
{
    public uint ID { get; set; }
    [JsonProperty("Guarantee")] private JToken? GuaranteeRaw { get; set; }
    [JsonProperty("Activity")] private JToken? ActivityRaw { get; set; }
    [JsonIgnore] public uint Guarantee => JsonTokenLists.ReadUInt(GuaranteeRaw);
    [JsonIgnore] public List<List<uint>> Activity => JsonTokenLists.ReadUIntTable(ActivityRaw);

    public override uint GetId() => ID;
    public override void Loaded() => GameData.DailyCategories[ID] = this;
}

[ResourceEntity("daily/support_drop.json")]
public class DailySuitExcel : ExcelResource
{
    public uint SuitId { get; set; }
    public virtual uint Category => 6;
    public override uint GetId() => SuitId;

    public override void Loaded()
    {
        if (!GameData.DailySuits.TryGetValue(Category, out var suits))
            GameData.DailySuits[Category] = suits = [];
        if (SuitId is > 0 and <= ushort.MaxValue && !suits.Contains(SuitId))
            suits.Add(SuitId);
    }
}

[ResourceEntity("daily/dlc_support_drop.json")]
public sealed class DlcDailySuitExcel : DailySuitExcel
{
    public override uint Category => 7;
}

[ResourceEntity("activity/vigour_supply/vigour_supply.json")]
public sealed class VigourSupplyExcel : ExcelResource
{
    public uint Id { get; set; }
    public string TimeStart { get; set; } = "";
    public string TimeEnd { get; set; } = "";
    public uint VigourNum { get; set; }
    public TimeOnly Start { get; private set; }
    public TimeOnly End { get; private set; }
    public override uint GetId() => Id;
    public override void Loaded()
    {
        if (Id is < 1 or > 30 || VigourNum == 0 ||
            !TimeOnly.TryParseExact(TimeStart.Trim('[', ']'), "HHmm", out var start) ||
            !TimeOnly.TryParseExact(TimeEnd.Trim('[', ']'), "HHmm", out var end) || end <= start)
            return;
        Start = start;
        End = end;
        GameData.VigourMeals[Id] = this;
    }
}
