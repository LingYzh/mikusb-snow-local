using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.House;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.House;
using MikuSB.Proto;
using Xunit;

namespace MikuSB.GameServer.Tests.Activity;

[Collection("Offline progress")]
public sealed class HouseRewardTests(OfflineProgressData data)
{
    private readonly PlayerInstance player = data.NewPlayer();
    private readonly NtfSyncPlayer sync = new();
    private uint Value(uint sid, uint group = 101) =>
        player.Data.Attrs.SingleOrDefault(a => a.Gid == group && a.Sid == sid)?.Val ?? 0;

    private async Task<JsonNode> Quest(string json) =>
        JsonNode.Parse(await HouseQuestRewards.Process(player, JsonNode.Parse(json)!.AsObject(), sync))!;

    [Fact]
    public async Task Game_and_overview_claims_are_separate_and_client_eggs_are_allowlisted()
    {
        const string area = """{"FuncName":"HouseOverviewGetReward","nAreaID":3,"nTaskID":20101}""";
        const string single = """{"FuncName":"GetWaterGunAchReward","AchId":20101}""";
        const string bulk = """{"FuncName":"GetWaterGunAllAchReward"}""";
        Assert.NotNull((await Quest(area))["sErr"]);
        Assert.NotNull((await Quest("""{"FuncName":"CompleteAchievement","AchType":264}"""))["sErr"]);
        var house = new OfflineHouse(player, sync);
        Assert.True(house.FinishWaterGun(1, 5, 0, 1, [1, 1, 1], 100));
        Assert.Equal(20703u, (await Quest(area))["nTaskID"]!.GetValue<uint>());
        Assert.NotNull((await Quest(area))["sErr"]);
        Assert.Equal(20101u, (await Quest(single))["AchId"]!.GetValue<uint>());
        Assert.Equal("CompleteAchievementRsp", (await Quest(single))["FuncName"]!.GetValue<string>());
        Assert.Null((await Quest("""{"FuncName":"CompleteAchievement","AchType":269}"""))["sErr"]);
        Assert.False(house.CollectWaterGunItems([1, 60]));
        Assert.Equal(0u, Value(15017));
        Assert.True(house.CollectWaterGunItems([1, 1, 2]));
        Assert.Equal(2, (await Quest(bulk))["tbAchsGet"]!.AsArray().Count);
        Assert.NotNull((await Quest(bulk))["sErr"]);
        Assert.Equal(14u, Value(5, 1));
    }

    [Fact]
    public async Task Arcade_results_credit_one_entry_once_and_restore_old_stats()
    {
        var house = new OfflineHouse(player, sync);
        Assert.Empty(await house.ClaimArcadeLevels(2));
        Assert.Single(await house.ClaimArcadeLevels(1));
        var result = JsonNode.Parse("""
            {"nModeType":1,"nFinishRound":5,"tbGirlDataList":[1],"tbAchvParam":{"nCumulativeRemoveCoinNum":10},
             "tbPropUse":[[1,2,100000]],"tbConditionVal":[[2,5]]}
            """)!.AsObject();
        var seed = house.BeginArcade();
        result["nSeed"] = seed + 1;
        Assert.Null(house.FinishArcade(result));
        result["nSeed"] = seed;
        Assert.Equal(1000u, house.FinishArcade(result));
        Assert.Equal(1000u, new OfflineHouse(player, sync).FinishArcade(result));
        Assert.Equal(1000u, Value(18002));
        Assert.Equal(65535u, Value(18056) >> 16);
        Assert.Equal(2u, Value(18005));
        Assert.Equal(20u, Value(24016, 7));
        Assert.Single(await house.ClaimArcadeLevels(-1));
        Assert.Empty(await house.ClaimArcadeLevels(-1));
        RewardGrant.GetOrCreateAttr(player, 7, 24001).Val = 0;
        new OfflineHouse(player, null).RestoreMiniGameProgress();
        Assert.Equal(2u, Value(24001, 7));
        result["nSeed"] = house.BeginArcade();
        Assert.Equal(1000u, house.FinishArcade(result));
        const string all = """{"FuncName":"ArcadeGameGetAchReward","nAchId":-1}""";
        Assert.Equal(2, (await Quest(all))["tbReward"]!.AsArray().Count);
        Assert.NotNull((await Quest(all))["sErr"]);
        Assert.Equal(7u, Value(5, 1));
    }

    [Theory]
    [InlineData(500u)]
    [InlineData(10u)]
    public async Task Max_favor_converts_only_whole_return_gifts_and_preserves_level_and_high_bit(uint level)
    {
        var favor = RewardGrant.GetOrCreateAttr(player, 101, 50);
        favor.Val = level | 0x80000000 | (9999u << 11);
        Assert.Empty(await new OfflineHouse(player, sync).ClaimReturnGift(1));
        OfflineHouse.GrantBattleFavor(player, sync, 1, 2000);
        var house = new OfflineHouse(player, sync);
        Assert.Equal(2u, Assert.Single(await house.ClaimReturnGift(1))[4]);
        Assert.Equal(level | 0x80000000 | (1999u << 11), favor.Val);
        Assert.Empty(await house.ClaimReturnGift(1));
        Assert.Equal(2u, Value(7, 1));
    }
}
