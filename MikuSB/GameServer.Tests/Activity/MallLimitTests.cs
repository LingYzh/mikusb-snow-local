using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.Shop;
using MikuSB.Proto;
using Newtonsoft.Json;
using Xunit;

namespace MikuSB.GameServer.Tests.Activity;

[Collection("Offline progress")]
public sealed class MallLimitTests : IDisposable
{
    private readonly PlayerInstance player;
    private readonly Dictionary<uint, IbGoodsExcel?> original = [];

    public MallLimitTests(OfflineProgressData data)
    {
        player = data.NewPlayer();
        Add(301, 1, "[4,4,1,1,1]");
        Add(601, 1); Add(602, 2); Add(603, 3); Add(604, 4); Add(605, 0);
    }

    private void Add(uint id, uint type, string item = "[5,1,1,1,1]")
    {
        original[id] = GameData.IbGoodsData.GetValueOrDefault(id);
        JsonConvert.DeserializeObject<IbGoodsExcel>($$"""{"GoodsId":{{id}},"LimitType":{{type}},"LimitTimes":1,"Item":{{item}}}""")!.Loaded();
    }

    public void Dispose()
    {
        foreach (var (id, value) in original)
            if (value == null) GameData.IbGoodsData.Remove(id); else GameData.IbGoodsData[id] = value;
    }

    private static uint Day(int year, int month, int day) =>
        (uint)(new DateOnly(year, month, day).DayNumber - new DateOnly(1970, 1, 1).DayNumber);
    private uint Get(uint group, uint id) => player.Data.Attrs.FirstOrDefault(a => a.Gid == group && a.Sid == id)?.Val ?? 0;
    private void Set(uint group, uint id, uint value) => RewardGrant.GetOrCreateAttr(player, group, id).Val = value;
    private void Buy(uint id, uint day)
    {
        Set(26, id, 1); Set(113, id, 1);
        OfflineDailySupply.MarkPeriod(player, id, day);
    }

    [Fact]
    public void ParsesLimitAndParametersAndHandlesNonArrays()
    {
        var row = JsonConvert.DeserializeObject<IbGoodsExcel>("""{"LimitType":"2","tbParam":[2,30]}""")!;
        Assert.Equal(2u, row.LimitType);
        Assert.Equal(new uint[] { 2, 30 }, row.Parameters);
        Assert.Empty(JsonConvert.DeserializeObject<IbGoodsExcel>("""{"tbParam":""}""")!.Parameters);
        Assert.Empty(JsonConvert.DeserializeObject<IbGoodsExcel>("{}")!.Parameters);
    }

    [Fact]
    public void DayWeekAndMonthResetOnlyAtTheirBoundariesAndSyncBothValues()
    {
        var sunday = Day(2026, 11, 29);
        foreach (var id in new uint[] { 601, 602, 603, 604, 605 }) Buy(id, sunday);
        var sync = new NtfSyncPlayer();
        Assert.True(OfflineDailySupply.Refresh(player, sync, Day(2026, 11, 30)));
        Assert.Equal(0u, Get(26, 601)); Assert.Equal(0u, Get(26, 602));
        Assert.Equal(1u, Get(26, 603)); Assert.Equal(1u, Get(26, 604)); Assert.Equal(1u, Get(26, 605));
        foreach (var id in new uint[] { 601, 602 })
        {
            Assert.Equal(0u, Get(113, id));
            Assert.Equal(0u, sync.Custom[player.ToPackedAttrKey(26, id)]);
            Assert.Equal(0u, sync.Custom[player.ToShiftedAttrKey(113, id)]);
        }
        Assert.True(OfflineDailySupply.Refresh(player, new(), Day(2026, 12, 1)));
        Assert.Equal(0u, Get(26, 603)); Assert.Equal(0u, Get(113, 603));
        Assert.Equal(1u, Get(26, 604)); Assert.Equal(1u, Get(26, 605));
    }

    [Fact]
    public void OldPurchasesStartTodayAndDoNotCreateDatesForUnpurchasedGoods()
    {
        Set(26, 601, 1); Set(26, 604, 1);
        var day = Day(2026, 12, 4);
        Assert.True(OfflineDailySupply.Refresh(player, null, day));
        Assert.Equal(1u, Get(26, 601)); Assert.Equal(1u, Get(26, 604));
        Assert.Equal(day, Get(10014, 601));
        Assert.DoesNotContain(player.Data.Attrs, a => a.Gid == 10014 && a.Sid != 601);
        Assert.False(OfflineDailySupply.Refresh(player, null, day));
        Assert.True(OfflineDailySupply.Refresh(player, null, day + 1));
        Assert.Equal(0u, Get(26, 601)); Assert.Equal(1u, Get(26, 604));
    }

    [Fact]
    public void Legacy301BackfillsQuestOnceAndMigratesExistingDate()
    {
        var day = Day(2026, 12, 4);
        Set(26, 301, 1);
        Assert.True(OfflineDailySupply.Refresh(player, new(), day));
        var progress = Get(7, 12008);
        Assert.True(progress > 0);
        Assert.False(OfflineDailySupply.Refresh(player, new(), day));
        Assert.Equal(progress, Get(7, 12008));
        Assert.True(OfflineDailySupply.Refresh(player, new(), day + 1));
        Assert.Equal(0u, Get(26, 301));

        Set(26, 301, 1); Set(10014, 301, 0); Set(10009, 20301, day);
        Assert.True(OfflineDailySupply.Refresh(player, new(), day + 1));
        Assert.Equal(0u, Get(26, 301));
    }

    [Fact]
    public void ClockRollbackDoesNotClearOrMoveReceiptBackwards()
    {
        var day = Day(2027, 1, 5);
        Buy(601, day);
        Assert.False(OfflineDailySupply.Refresh(player, null, day - 1));
        OfflineDailySupply.MarkPeriod(player, 601, day - 1);
        Assert.Equal(day, Get(10014, 601)); Assert.Equal(1u, Get(26, 601));
        Assert.True(OfflineDailySupply.Refresh(player, null, day + 1));
    }

    [Fact]
    public void DailySupplyViewedWithoutPurchaseResetsItsRedDot()
    {
        var day = Day(2026, 12, 4);
        Set(113, 301, 1);
        Assert.True(OfflineDailySupply.Refresh(player, null, day));
        Assert.Equal(1u, Get(113, 301));
        var sync = new NtfSyncPlayer();
        Assert.True(OfflineDailySupply.Refresh(player, sync, day + 1));
        Assert.Equal(0u, Get(113, 301));
        Assert.Equal(0u, sync.Custom[player.ToPackedAttrKey(113, 301)]);
        Assert.DoesNotContain(player.Data.Attrs, a => a.Gid == 26 && a.Sid == 301);
    }

    [Fact]
    public void FirstViewThenLogoutDoesNotKeepDailyDotHiddenTomorrow()
    {
        var day = Day(2026, 12, 4);
        var sync = new NtfSyncPlayer();
        IBLogic_GoodsRedDot.MarkViewed(player, sync, 301, day);
        Assert.Equal(1u, sync.Custom[player.ToPackedAttrKey(113, 301)]);
        Assert.True(OfflineDailySupply.Refresh(player, null, day + 1));
        Assert.Equal(0u, Get(113, 301));
        Assert.DoesNotContain(player.Data.Attrs, a => a.Gid == 26 && a.Sid == 301);
    }

    [Fact]
    public void ResetDayUsesChinaFourAm()
    {
        var boundary = new DateTimeOffset(2026, 12, 1, 20, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        Assert.Equal(Day(2026, 12, 1), OfflineActivityState.SignDay(boundary - 1));
        Assert.Equal(Day(2026, 12, 2), OfflineActivityState.SignDay(boundary));
    }
}
