using MikuSB.Data.Excel;

namespace MikuSB.Data;

public static class GameData
{
    public static Dictionary<uint, CardExcel> CardData { get; private set; } = [];
    public static Dictionary<ulong, CardProLevelExcel> CardProLevels { get; } = [];
    public static Dictionary<uint, WeaponExcel> WeaponData { get; private set; } = [];
    public static Dictionary<uint, CardSkinExcel> CardSkinData { get; private set; } = [];
    public static Dictionary<ulong, SuppliesExcel> SuppliesData { get; private set; } = [];
    public static List<SuppliesExcel> AllSuppliesData { get; private set; } = [];
    public static Dictionary<int, UpgradeExpExcel> UpgradeExpData { get; private set; } = [];
    public static Dictionary<int, BreakLevelLimitExcel> BreakLevelLimitData { get; private set; } = [];
    public static Dictionary<int, RecycleExcel> RecycleData { get; private set; } = [];
    public static Dictionary<uint, ChapterLevelExcel> ChapterLevelData { get; private set; } = [];
    public static Dictionary<(uint Id, uint Difficulty), ChapterMainExcel> MainChapters { get; } = [];
    public static HashSet<uint> PrologueLevels { get; } = [];
    public static Dictionary<uint, RoleLevelExcel> RoleLevelData { get; private set; } = [];
    public static Dictionary<uint, ArItemExcel> ArItemData { get; private set; } = [];
    public static Dictionary<uint, ManifestationExcel> ManifestationData { get; private set; } = [];
    public static Dictionary<uint, Rogue3DDifficultExcel> Rogue3DDifficultData { get; private set; } = [];
    public static Dictionary<uint, Rogue3DSeasonExcel> Rogue3DSeasonData { get; private set; } = [];
    public static Dictionary<uint, Rogue3DTalentExcel> Rogue3DTalentData { get; private set; } = [];
    public static Dictionary<uint, Rogue3DDailyBuffExcel> Rogue3DDailyBuffData { get; private set; } = [];
    public static Dictionary<int, BreakExcel> BreakData { get; private set; } = [];
    public static Dictionary<int, SpecialBreakExcel> SpecialBreakData { get; private set; } = [];
    public static Dictionary<uint, SpineExcel> SpineData { get; private set; } = [];
    public static Dictionary<uint, NodeConditionExcel> NodeConditionData { get; private set; } = [];
    public static List<SupportCardExcel> SupportCardData { get; private set; } = [];
    public static Dictionary<int, SupportAffixExcel> SupportAffixData { get; private set; } = [];
    public static Dictionary<int, SupportAffixPoolExcel> SupportAffixPoolData { get; private set; } = [];
    public static Dictionary<int, SupportFixedExcel> SupportFixedData { get; private set; } = [];
    public static Dictionary<uint, WeaponSkinExcel> WeaponSkinData { get; private set; } = [];
    public static Dictionary<uint, DailyLevelExcel> DailyLevelData { get; private set; } = [];
    public static Dictionary<uint, DailyCategoryExcel> DailyCategories { get; } = [];
    public static Dictionary<uint, List<uint>> DailySuits { get; } = [];
    public static Dictionary<uint, VigourSupplyExcel> VigourMeals { get; } = [];
    public static Dictionary<uint, DailyAchievementExcel> DailyAchievements { get; } = [];
    public static Dictionary<uint, DailyAchievementExcel> AchievementTasks { get; } = [];
    public static List<DailyPointRewardExcel> DailyPointRewards { get; } = [];
    public static Dictionary<uint, BossPvpBossChallengeExcel> BossPvpBossChallengeData { get; private set; } = [];
    public static Dictionary<uint, BossPvpBossExcel> BossPvpBossData { get; private set; } = [];
    public static Dictionary<uint, BossPvpNumExcel> BossPvpNumData { get; private set; } = [];
    public static Dictionary<uint, ClimbTowerTimeExcel> ClimbTowerTimeData { get; private set; } = [];
    public static Dictionary<uint, ClimbTowerDiffExcel> ClimbTowerDiffData { get; private set; } = [];
    public static Dictionary<uint, Dictionary<int, ClimbTowerAwardExcel>> ClimbTowerAwardData { get; private set; } = [];
    public static Dictionary<uint, ClimbTowerLevelOrderExcel> ClimbTowerLevelOrderData { get; private set; } = [];
    public static Dictionary<uint, TowerLevelExcel> TowerLevelData { get; private set; } = [];
    public static Dictionary<uint, TowerEventLevelExcel> TowerEventLevelData { get; private set; } = [];
    // Other-item ids are full GDPL template ids.  A uint only keeps the Genre
    // (all normal containers are Genre 4), which made every container overwrite
    // the preceding one while resources were loaded.
    public static Dictionary<ulong, OtherItemExcel> OtherItemData { get; private set; } = [];
    public static Dictionary<uint, List<ItemBoxExcel>> ItemBoxes { get; } = [];
    public static Dictionary<uint, ProfileExcel> ProfileData { get; private set; } = [];
    public static Dictionary<uint, CardSkinPartsExcel> CardSkinPartsData { get; private set; } = [];
    public static Dictionary<uint, CallItemExcel> CallItemData { get; private set; } = [];
    public static Dictionary<uint, WeaponPartsExcel> WeaponPartsData { get; private set; } = [];
    public static WeaponPartCatalog WeaponParts { get; } = new();
    public static Dictionary<uint, GuideExcel> GuideData { get; private set; } = [];
    public static Dictionary<uint, DormGiftExcel> DormGiftData { get; private set; } = [];
    public static Dictionary<uint, HouseFurniturePosExcel> HouseFurniturePosData { get; private set; } = [];
    public static Dictionary<uint, GachaExcel> GachaData { get; private set; } = [];
    public static Dictionary<uint, GachaProbabilityExcel> GachaProbabilityData { get; private set; } = [];
    public static Dictionary<uint, GachaAccumulateBoxExcel> GachaAccumulateBoxData { get; private set; } = [];
    public static Dictionary<string, List<GachaPoolItem>> GachaPoolData { get; private set; } = [];
    public static Dictionary<uint, VirCaptureTimeExcel> VirCaptureTimeData { get; private set; } = [];
    public static Dictionary<uint, VirCaptureSeasonExcel> VirCaptureSeasonData { get; private set; } = [];
    public static Dictionary<uint, VirCaptureTrialTimeExcel> VirCaptureTrialTimeData { get; private set; } = [];
    public static Dictionary<uint, VirCaptureCaptureRegionExcel> VirCaptureCaptureRegionData { get; private set; } = [];
    public static Dictionary<uint, VirCaptureLevelListExcel> VirCaptureLevelListData { get; private set; } = [];
    public static Dictionary<ulong, MonsterCardExcel> MonsterCardData { get; private set; } = [];
    public static Dictionary<uint, FishingFoodExcel> FishingFoodData { get; private set; } = [];
    public static Dictionary<uint, VirCaptureTowerExcel> VirCaptureTowerData { get; private set; } = [];
    public static Dictionary<uint, DreamCardActivityExcel> DreamCardActivityData { get; private set; } = [];
    public static Dictionary<uint, DlcActivityExcel> DlcActivityData { get; private set; } = [];
    public static Dictionary<uint, BattlePassTimeExcel> BattlePassTimeData { get; private set; } = [];
    public static Dictionary<uint, SortedDictionary<uint, BattlePassLevelExcel>> BattlePassLevels { get; } = [];
    public static Dictionary<uint, IbGoodsExcel> IbGoodsData { get; private set; } = [];
    public static Dictionary<uint, ShopGoodsExcel> ShopGoodsData { get; private set; } = [];
    public static Dictionary<uint, List<ShopGoodsExcel>> ShopGoodsByShop { get; private set; } = [];
    public static Dictionary<uint, ShopTabExcel> ShopTabData { get; private set; } = [];
    public static Dictionary<uint, DropExcel> DropData { get; private set; } = [];
    public static Dictionary<uint, DropGroupExcel> DropGroupData { get; private set; } = [];
    public static Dictionary<uint, GiftExchangeExcel> GiftExchangeData { get; private set; } = [];
    public static Dictionary<uint, GiftExchangeExcel> GiftExchangeByIndex { get; } = [];
    public static Dictionary<uint, HouseGiftExcel> HouseGifts { get; } = [];
    public static Dictionary<uint, uint> HouseFavorCosts { get; } = [];
    public static Dictionary<uint, uint> HouseLevelCosts { get; } = [];
    public static Dictionary<(uint Girl, uint Index), HouseStoryExcel> HouseStories { get; } = [];
    public static Dictionary<uint, HouseLevelRewardExcel> HouseLevelRewards { get; } = [];
    public static Dictionary<uint, MassageGirlExcel> MassageGirls { get; } = [];
    public static Dictionary<uint, MassageDifficultyExcel> MassageDifficulties { get; } = [];
    public static Dictionary<uint, uint[]> MassageScores { get; } = [];
    public static Dictionary<uint, (uint Exp, uint[][] Awards)> MassageLevels { get; } = [];
    public static HashSet<uint> WaterGunGirls { get; } = [];
    public static Dictionary<uint, uint> HouseOverview { get; } = [];
    public static Dictionary<uint, HousePuzzleQuestExcel> HousePuzzleQuests { get; } = [];
    public static Dictionary<uint, uint> PuzzleQuestIds { get; } = [];
    public static Dictionary<uint, StarWishExcel> StarWishPeriods { get; } = [];
    public static Dictionary<uint, StarWishQuestExcel> StarWishQuests { get; } = [];
    public static Dictionary<uint, StarWishPageExcel> StarWishPages { get; } = [];
    public static Dictionary<uint, uint> StarWishPieces { get; } = [];
    public static SortedDictionary<uint, StarWishScoreExcel> StarWishScores { get; } = [];
    public static Dictionary<uint, WaterGunAchievementExcel> WaterGunAchievements { get; } = [];
    public static Dictionary<uint, uint> WaterGunItems { get; } = [];
    public static (uint Base, uint Max) WaterGunMoney { get; set; }
    public static Dictionary<uint, uint> ArcadeAchievements { get; } = [];
    public static Dictionary<uint, ArcadePropExcel> ArcadeProps { get; } = [];
    public static SortedDictionary<uint, ArcadeLevelExcel> ArcadeLevels { get; } = [];
    public static Dictionary<uint, ArcadeModeExcel> ArcadeGirls { get; } = [];
    public static Dictionary<uint, ulong> ArcadeSkins { get; } = [];
    public static Dictionary<uint, ArcadeExperienceExcel> ArcadeExperience { get; } = [];
    public static Dictionary<uint, uint[]> WaterGunModes { get; } = [];
    public static Dictionary<uint, (uint Exp, uint[][] Awards)> WaterGunLevels { get; } = [];
    public static Dictionary<(uint Clip, uint Rotation), HouseClipExcel> HouseClips { get; } = [];
    public static Dictionary<uint, HouseClipExcel> HouseClipTypes { get; } = [];
    public static Dictionary<uint, HousePuzzleMapExcel> HousePuzzleMaps { get; } = [];
    public static HashSet<uint> HouseDropPositions { get; } = [];
    public static List<uint> HousePuzzleMessages { get; } = [];
    public static Dictionary<uint, HouseSendClipExcel> HouseSendClipRewards { get; } = [];
    public static Dictionary<uint, HouseFurnitureExcel> HouseFurniture { get; } = [];
    public static HashSet<ulong> HousePhotoTemplates { get; } = [];
    public static HashSet<uint> BedroomGirls { get; } = [];
    public static Dictionary<uint, List<HouseDailyTalkExcel>> HouseDailyTalks { get; } = [];
    public static Dictionary<uint, ActivityExcel> ActivityData { get; private set; } = [];
    public static Dictionary<uint, GachaTryExcel> GachaTryData { get; private set; } = [];
    public static Dictionary<uint, GachaTryGirlExcel> GachaTryGirlData { get; private set; } = [];
}

public static class GameResourceTemplateId
{
    public static ulong FromGdpl(uint genre, uint detail, uint particular, uint level) =>
        ((ulong)level << 48) | ((ulong)particular << 32) | ((ulong)detail << 16) | genre;

    public static ulong FromGdpl(IReadOnlyList<uint> gdpl) =>
        gdpl.Count >= 4 ? FromGdpl(gdpl[0], gdpl[1], gdpl[2], gdpl[3]) : 0;
}
