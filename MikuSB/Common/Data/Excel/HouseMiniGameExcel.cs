using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MikuSB.Data.Excel;

[ResourceEntity("house/dorm_overview.json")]
public sealed class HouseOverviewExcel : ExcelResource
{
    public uint AreaID { get; set; }
    public uint TaskID { get; set; }
    public override uint GetId() => AreaID;
    public override void Loaded() => GameData.HouseOverview[AreaID] = TaskID;
}

[ResourceEntity("house/LoveGun/WaterGunAchiev.json")]
public sealed class WaterGunAchievementExcel : ExcelResource
{
    public uint ID { get; set; }
    public uint VerifyType { get; set; }
    public uint AchType { get; set; }
    public override uint GetId() => ID;
    public override void Loaded() => GameData.WaterGunAchievements[ID] = this;
}

[ResourceEntity("house/LoveGun/ItemInfo.json")]
public sealed class WaterGunItemExcel : ExcelResource
{
    public uint ID { get; set; }
    public uint Type { get; set; }
    public override uint GetId() => ID;
    public override void Loaded() => GameData.WaterGunItems[ID] = Type;
}

[ResourceEntity("house/coinpusher/coinpusher_achv.json")]
public sealed class ArcadeAchievementExcel : ExcelResource
{
    public uint ID { get; set; }
    public uint AchType { get; set; }
    public override uint GetId() => ID;
    public override void Loaded() => GameData.ArcadeAchievements[ID] = AchType;
}

[ResourceEntity("house/coinpusher/coinpusher_rewards.json")]
public sealed class ArcadeLevelExcel : ExcelResource
{
    public uint Level { get; set; }
    public uint Exp { get; set; }
    public uint[] Reward { get; set; } = [];
    public override uint GetId() => Level;
    public override void Loaded() => GameData.ArcadeLevels[Level] = this;
}

[ResourceEntity("house/coinpusher/coinpusher_startprop.json")]
public sealed class ArcadePropExcel : ExcelResource
{
    public uint ID { get; set; }
    public uint Type { get; set; }
    public uint[] UnlockCondition { get; set; } = [];
    public override uint GetId() => ID;
    public override void Loaded() => GameData.ArcadeProps[ID] = this;
}

[ResourceEntity("house/coinpusher/coinpusher_mode.json")]
public sealed class ArcadeModeExcel : ExcelResource
{
    public uint SecID { get; set; }
    public uint Type { get; set; }
    [JsonProperty("GirlID")] private JToken? Girl { get; set; }
    [JsonProperty("Turns")] private JToken? TurnsRaw { get; set; }
    [JsonProperty("ChallengeUnlock")] private JToken? Unlock { get; set; }
    [JsonIgnore] public uint Turns => JsonTokenLists.ReadUInt(TurnsRaw);
    [JsonIgnore] public uint ChallengeUnlock => JsonTokenLists.ReadUInt(Unlock);

    public override uint GetId() => SecID;
    public override void Loaded()
    {
        var girl = JsonTokenLists.ReadUInt(Girl);
        if (Type == 1 && girl is > 0 and <= 25)
            GameData.ArcadeGirls[girl] = this;
    }
}

[ResourceEntity("house/coinpusher/coinpusher_exp.json")]
public sealed class ArcadeExperienceExcel : ExcelResource
{
    public uint ModeType { get; set; }
    public uint TurnExp { get; set; }
    public decimal ExpAddRole { get; set; }
    public decimal ExpAddSkin { get; set; }
    public override uint GetId() => ModeType;
    public override void Loaded() => GameData.ArcadeExperience[ModeType] = this;
}

[ResourceEntity("house/coinpusher/coinpusher_girl.json")]
public sealed class ArcadeGirlExcel : ExcelResource
{
    public uint GirlID { get; set; }
    public uint[] SkinID { get; set; } = [];
    public override uint GetId() => GirlID;
    public override void Loaded() => GameData.ArcadeSkins[GirlID] = GameResourceTemplateId.FromGdpl(SkinID);
}
