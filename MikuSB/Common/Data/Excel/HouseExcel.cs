using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MikuSB.Data.Excel;

[ResourceEntity("house/open_girl.json")]
public sealed class HouseBedroomExcel : ExcelResource
{
    public uint GirlId { get; set; }
    public override uint GetId() => GirlId;
    public override void Loaded()
    {
        if (GirlId is > 0 and <= 50)
            GameData.BedroomGirls.Add(GirlId);
    }
}

[ResourceEntity("house/daily_talk.json")]
public sealed class HouseDailyTalkExcel : ExcelResource
{
    public uint GirlId { get; set; }
    public uint StoryId { get; set; }
    public string StoryKey { get; set; } = "";
    public uint? PreLevel { get; set; }
    public uint? HigherOrder { get; set; }
    [JsonProperty("PreStory")] private JToken? PreStoryRaw { get; set; }
    [JsonProperty("NeedItem")] private JToken? NeedItemRaw { get; set; }
    [JsonProperty("Furnitures")] private JToken? FurnituresRaw { get; set; }
    [JsonIgnore] public List<uint> PreStory { get; private set; } = [];
    [JsonIgnore] public List<uint> NeedItem { get; private set; } = [];
    [JsonIgnore] public List<uint> Furnitures { get; private set; } = [];

    public override uint GetId() => GirlId * 100 + StoryId;
    public override void Loaded()
    {
        if (GirlId is 0 or > 50 || StoryId is 0 or > 45 || string.IsNullOrWhiteSpace(StoryKey))
            return;
        PreStory = JsonTokenLists.ReadUIntList(PreStoryRaw);
        NeedItem = JsonTokenLists.ReadUIntList(NeedItemRaw);
        Furnitures = JsonTokenLists.ReadUIntList(FurnituresRaw);
        if (!GameData.HouseDailyTalks.TryGetValue(GirlId, out var rows))
            GameData.HouseDailyTalks[GirlId] = rows = [];
        rows.Add(this);
    }
}

[ResourceEntity("house/gift.json")]
public sealed class HouseGiftExcel : ExcelResource
{
    public uint GiftId { get; set; }
    public uint FurnitureTmpId { get; set; }
    public uint? AddLoveNum { get; set; }
    public uint? AddHouseLoveNum { get; set; }
    public List<uint> SupportTargets { get; set; } = [];
    public override uint GetId() => GiftId;
    public override void Loaded() => GameData.HouseGifts[GiftId] = this;
}

[ResourceEntity("house/love_level.json")]
public sealed class HouseFavorExcel : ExcelResource
{
    public uint Level { get; set; }
    public uint NeedPoint { get; set; }
    public override uint GetId() => Level;
    public override void Loaded() => GameData.HouseFavorCosts[Level] = NeedPoint;
}

[ResourceEntity("house/house_level.json")]
public sealed class HouseLevelExcel : ExcelResource
{
    public uint Level { get; set; }
    public uint NeedPoint { get; set; }
    public override uint GetId() => Level;
    public override void Loaded() => GameData.HouseLevelCosts[Level] = NeedPoint;
}

[ResourceEntity("house/love_story.json")]
public sealed class HouseStoryExcel : ExcelResource
{
    public uint GirlId { get; set; }
    public uint Index { get; set; }
    public uint Level { get; set; }
    public uint[][] TbAward { get; set; } = [];
    public override uint GetId() => GirlId * 100 + Index;
    public override void Loaded() => GameData.HouseStories[(GirlId, Index)] = this;
}

[ResourceEntity("house/house_level_reward.json")]
public sealed class HouseLevelRewardExcel : ExcelResource
{
    public uint Level { get; set; }
    public uint[][] Item { get; set; } = [];
    public uint? TalkAddEx { get; set; }
    public uint? FightAddEx { get; set; }
    public uint? DropNum { get; set; }
    public uint? ClipsInSceneExNum { get; set; }
    public uint? SpClipDropPercentEx { get; set; }
    public override uint GetId() => Level;
    public override void Loaded() => GameData.HouseLevelRewards[Level] = this;
}

[ResourceEntity("house/support_furniture.json")]
public sealed class HouseFurnitureExcel : ExcelResource
{
    public uint AreaId { get; set; }
    public uint Index { get; set; }
    public uint FurnitureTmpId { get; set; }
    public override uint GetId() => FurnitureTmpId;
    public override void Loaded() => GameData.HouseFurniture[FurnitureTmpId] = this;
}

[ResourceEntity("item/templates/house_photo.json,item/templates/house_commonphoto.json", isMultifile: true)]
public sealed class HousePhotoExcel : ExcelResource
{
    public uint Genre { get; set; }
    public uint Detail { get; set; }
    public uint Particular { get; set; }
    public uint Level { get; set; }
    public override uint GetId() => (uint)GameResourceTemplateId.FromGdpl(Genre, Detail, Particular, Level);
    public override void Loaded() =>
        GameData.HousePhotoTemplates.Add(GameResourceTemplateId.FromGdpl(Genre, Detail, Particular, Level));
}
