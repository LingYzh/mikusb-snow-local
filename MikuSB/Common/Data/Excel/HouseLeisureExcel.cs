using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MikuSB.Data.Excel;

[ResourceEntity("house/massage/massage_girls.json")]
public sealed class MassageGirlExcel : ExcelResource
{
    public uint GirlId { get; set; }
    public uint[] Reward1 { get; set; } = [];
    public uint[] Reward2 { get; set; } = [];
    public uint[] Reward3 { get; set; } = [];
    public override uint GetId() => GirlId;
    public override void Loaded() => GameData.MassageGirls[GirlId] = this;
}

[ResourceEntity("house/massage/massage_difficulty.json")]
public sealed class MassageDifficultyExcel : ExcelResource
{
    public uint Difficulty { get; set; }
    public uint UnLockStar { get; set; }
    public uint[] AddExp { get; set; } = [];
    public override uint GetId() => Difficulty;
    public override void Loaded() => GameData.MassageDifficulties[Difficulty] = this;
}

[ResourceEntity("house/massage/massage_score.json")]
public sealed class MassageScoreExcel : ExcelResource
{
    public uint Stars { get; set; }
    public uint[] Score { get; set; } = [];
    public override uint GetId() => Stars;
    public override void Loaded() => GameData.MassageScores[Stars] = Score;
}

[ResourceEntity("house/massage/massage_level_reward.json")]
public sealed class MassageLevelExcel : ExcelResource
{
    public uint Level { get; set; }
    public uint Exp { get; set; }
    public uint? MaxStrength { get; set; }
    public uint[][] Item { get; set; } = [];
    public override uint GetId() => Level;
    public override void Loaded()
    {
        // MaxStrength is a display stat from the level table, not a stack of analyst outfits.
        GameData.MassageLevels[Level] = (Exp,
            Item.Where(row => row is not [16, 2, 1, 1, var count] || count != MaxStrength).ToArray());
    }
}

[ResourceEntity("house/LoveGun/GirlInfo.json")]
public sealed class WaterGunGirlExcel : ExcelResource
{
    public uint GirlID { get; set; }
    public override uint GetId() => GirlID;
    public override void Loaded() => GameData.WaterGunGirls.Add(GirlID);
}

[ResourceEntity("house/LoveGun/ModeInfo.json")]
public sealed class WaterGunModeExcel : ExcelResource
{
    public uint ModeType { get; set; }
    public uint[] ExpForMiniRound { get; set; } = [];
    [JsonProperty("BaseMoney")] private JToken? BaseMoney { get; set; }
    [JsonProperty("MaxMoney")] private JToken? MaxMoney { get; set; }
    public override uint GetId() => ModeType;
    public override void Loaded()
    {
        GameData.WaterGunModes[ModeType] = ExpForMiniRound;
        if (ModeType == 2)
            GameData.WaterGunMoney = (JsonTokenLists.ReadUInt(BaseMoney), JsonTokenLists.ReadUInt(MaxMoney));
    }
}

[ResourceEntity("house/LoveGun/WaterGunRewards.json")]
public sealed class WaterGunLevelExcel : ExcelResource
{
    public uint Level { get; set; }
    public uint Exp { get; set; }
    public uint[] Reward { get; set; } = [];
    public override uint GetId() => Level;
    public override void Loaded() => GameData.WaterGunLevels[Level] = (Exp, [Reward]);
}
