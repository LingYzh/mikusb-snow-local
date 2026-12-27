using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.House;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using Xunit;

namespace MikuSB.GameServer.Tests.Activity;

[Collection("Offline progress")]
public sealed class HouseLeisureTests(OfflineProgressData data)
{
    private readonly PlayerInstance player = data.NewPlayer();
    private readonly NtfSyncPlayer sync = new();
    private uint Value(uint sid, uint gid = 101) =>
        player.Data.Attrs.SingleOrDefault(a => a.Gid == gid && a.Sid == sid)?.Val ?? 0;

    [Fact]
    public void Pc_login_requires_client_evidence_and_does_not_grant_an_account_binding()
    {
        Assert.False(OfflineActivityQuests.RecordPcLogin(player, null, null));
        Assert.False(OfflineActivityQuests.RecordPcLogin(player, "mobile", "Android"));
        Assert.True(OfflineActivityQuests.RecordPcLogin(player, "local", "Windows 11"));
        Assert.False(OfflineActivityQuests.RecordPcLogin(player, "pc_jinshan", null));
        Assert.Equal(2u, Value(1702, 7));
        Assert.Equal(0u, Value(1701, 7));
    }

    [Fact]
    public async Task Massage_checks_score_difficulty_and_attempt_then_awards_only_once()
    {
        var house = new OfflineHouse(player, sync);
        Assert.Empty(await house.ClaimMassageStars(1, 1));
        Assert.Null(house.FinishMassage(1, 2, 0, 5, 100, true, 100));
        Assert.Null(house.FinishMassage(1, 1, 0, 5, 80, true, 100));
        Assert.Null(house.FinishMassage(1, 1, 3, 5, 100, true, 100));
        Assert.Empty(sync.Custom);
        var first = house.FinishMassage(1, 1, 0, 5, 100, true, 101);
        Assert.NotNull(first);
        Assert.True(first.Value.Unlocked);
        Assert.Equal(101u, Value(11051));
        Assert.Equal(5u | (1u << 10) | (first.Value.Evaluation << 20), Value(11052));
        Assert.Equal(13u, Value(11075));
        Assert.Equal(5u, Value(11082));
        Assert.Equal(2u, Value(11089));
        Assert.Equal(2u, Value(20702, 7));
        var replay = new OfflineHouse(player, new());
        var duplicate = replay.FinishMassage(1, 1, 0, 5, 100, true, 102);
        Assert.Equal(first.Value.Time, duplicate?.Time);
        Assert.Equal(first.Value.Evaluation, duplicate?.Evaluation);
        Assert.False(replay.Changed);
        Assert.Equal(150u, Value(10002));
        Assert.Single(await house.ClaimMassageStars(1, 1));
        Assert.Empty(await house.ClaimMassageStars(1, 1));
        Assert.Empty(await house.ClaimLeisureLevels(true, 2));
        Assert.NotNull(house.FinishMassage(1, 2, 0, 5, 100, true, 120));
        Assert.Equal(2u, Value(10001));
        Assert.Equal(50u, Value(10002));
        Assert.Single(await house.ClaimLeisureLevels(true, 2));
        Assert.Empty(await house.ClaimLeisureLevels(true, 2));
        Assert.Equal(60u, Value(5, 1));
        Assert.Empty(player.InventoryManager.InventoryData.Items);
    }

    [Fact]
    public void Massage_history_wraps_at_ten_and_a_failed_result_gives_no_stars()
    {
        var house = new OfflineHouse(player, sync);
        Assert.NotNull(house.FinishMassage(1, 1, 0, 0, 0, false, 100));
        Assert.Equal(0u, Value(20702, 7));
        Assert.Equal(0u, Value(10002));
        for (uint i = 1; i <= 11; i++)
            Assert.NotNull(house.FinishMassage(1, 1, i, 4, 90, true, 100 + i));
        Assert.Equal(111u, Value(11051));
        Assert.Equal(102u, Value(11053));
        Assert.Equal(1u, Value(11073));
        Assert.Equal(44u, Value(11082));
        Assert.Equal(0u, Value(11089));
    }

    [Fact]
    public async Task Water_gun_quit_is_ignored_and_a_replayed_victory_adds_no_experience()
    {
        var house = new OfflineHouse(player, sync);
        Assert.True(house.FinishWaterGun(1, 5, 2, 0, [], 100));
        Assert.False(house.FinishWaterGun(1, 5, 0, 1, [1, 2, 1], 101));
        Assert.False(house.FinishWaterGun(1, 99, 0, 1, [1, 1, 1], 101));
        Assert.Equal(0u, Value(20703, 7));
        Assert.True(house.FinishWaterGun(1, 5, 1, 0, [1, 0, 0], 103));
        Assert.Equal(2u, Value(20703, 7));
        Assert.Equal(0u, Value(15151));
        Assert.Equal(24u, Value(15012));
        Assert.True(house.FinishWaterGun(1, 5, 0, 1, [1, 1, 1], 104));
        Assert.Equal(1u, Value(15151));
        Assert.Equal(1u, Value(15019));
        var replay = new OfflineHouse(player, new());
        Assert.True(replay.FinishWaterGun(1, 5, 0, 1, [1, 1, 1], 106));
        Assert.False(replay.Changed);
        Assert.Equal(124u, Value(15012));
        Assert.False(house.FinishWaterGun(2, 5, 0, 2, [1, 0, 1], 110));
        Assert.Equal(124u, Value(15012));
        RewardGrant.GetOrCreateAttr(player, 101, 15201).Val = 1; // A second story clear, girl 10.
        house = new OfflineHouse(player, sync);
        Assert.False(house.FinishWaterGun(2, 13, 0, 2, [1, 0, 1], 110));
        Assert.Equal(0u, Value(15016));
        Assert.True(house.FinishWaterGun(2, 5, 0, 2, [1, 0, 1], 111));
        Assert.Equal(2u, Value(15016));
        Assert.Equal(2u, Value(15011));
        Assert.Equal(264u, Value(15012));
        Assert.Single(await house.ClaimLeisureLevels(false, 1));
        Assert.Single(await house.ClaimLeisureLevels(false, null));
        Assert.Empty(await house.ClaimLeisureLevels(false, null));
        Assert.Equal(20u, Value(7, 1));
        Assert.Equal(30u, Value(5, 1));
    }
}
