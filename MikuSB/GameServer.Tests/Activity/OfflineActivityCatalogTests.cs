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

    [Theory]
    [InlineData("{\"nId\":12}", 12)]
    [InlineData("{\"nID\":\"12\"}", 12)]
    [InlineData("{\"id\":12}", 12)]
    public void TryReadActivityId_accepts_supported_client_property_names(string payload, uint expectedId)
    {
        Assert.True(ActivityRequestParser.TryReadActivityId(payload, out var activityId));
        Assert.Equal(expectedId, activityId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{\"nId\":0}")]
    [InlineData("{\"nId\":\"invalid\"}")]
    public void TryReadActivityId_rejects_missing_or_invalid_ids(string payload)
    {
        Assert.False(ActivityRequestParser.TryReadActivityId(payload, out _));
    }

    [Fact]
    public void Resolve_returns_empty_success_only_for_published_activity_ids()
    {
        var activities = new Dictionary<uint, ActivityExcel>
        {
            [12] = Row(12, "gacha_try", 12, 20230623)
        };

        var known = ActivityRequestPolicy.Resolve("{\"nId\":12}", activities);
        var unknown = ActivityRequestPolicy.Resolve("{\"nId\":99}", activities);

        Assert.True(known.IsPublished);
        Assert.Equal("{}", known.ResponsePayload);
        Assert.False(unknown.IsPublished);
        Assert.Equal(ActivityRequestPolicy.UnavailablePayload, unknown.ResponsePayload);
    }

    private static ActivityExcel Row(uint id, string activityClass, uint groupId, long startTime) => new()
    {
        Id = id,
        Class = activityClass,
        GroupId = groupId,
        StartTime = $"[{startTime}]"
    };
}
