using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Activity;
using Xunit;

namespace MikuSB.GameServer.Tests.Activity;

public sealed class OfflineActivityCatalogTests
{
    [Fact]
    public void Build_keeps_every_gacha_try_row_and_latest_supported_non_trial_per_group()
    {
        var rows = new[]
        {
            Row(1, "gacha_try", 10, 20240101),
            Row(2, "gacha_try", 10, 20250101),
            Row(3, "signin_monthly", 20, 20240101),
            Row(4, "signin_monthly", 20, 20250101),
            Row(5, "unknown", 30, 20260101)
        };

        var result = OfflineActivityCatalog.Build(
            rows,
            new HashSet<string>(StringComparer.Ordinal) { "signin_monthly" });

        Assert.Equal(new uint[] { 1, 2, 4 }, result.Select(x => x.Id));
    }

    [Fact]
    public void IsKnownTrial_requires_matching_activity_and_trial_id()
    {
        var trials = new Dictionary<uint, GachaTryExcel>
        {
            [12] = new GachaTryExcel { ActId = 12, TryGirl = [5] }
        };

        Assert.True(OfflineActivityCatalog.IsKnownTrial(trials, 12, 5));
        Assert.False(OfflineActivityCatalog.IsKnownTrial(trials, 12, 6));
        Assert.False(OfflineActivityCatalog.IsKnownTrial(trials, 99, 5));
    }

    private static ActivityExcel Row(uint id, string activityClass, uint groupId, long startTime) => new()
    {
        Id = id,
        Class = activityClass,
        GroupId = groupId,
        StartTime = $"[{startTime}]"
    };
}
