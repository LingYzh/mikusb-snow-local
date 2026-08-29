using MikuSB.Data.Excel;

namespace MikuSB.GameServer.Game.Activity;

public static class OfflineActivityCatalog
{
    public const string TrialActivityClass = "gacha_try";

    public static IReadOnlyList<ActivityExcel> Build(
        IEnumerable<ActivityExcel> source,
        ISet<string> supportedClasses)
    {
        var activities = source.Where(x => x.Id != 0).ToList();
        var trials = activities.Where(x => string.Equals(x.Class, TrialActivityClass, StringComparison.Ordinal));
        var supported = activities
            .Where(x => !string.Equals(x.Class, TrialActivityClass, StringComparison.Ordinal))
            .Where(x => supportedClasses.Contains(x.Class))
            .GroupBy(x => (x.Class, x.GroupId))
            .Select(x => x.OrderByDescending(GetFirstStart).ThenByDescending(x => x.Id).First());

        return trials
            .Concat(supported)
            .OrderBy(x => x.Id)
            .ToList();
    }

    public static bool IsKnownTrial(
        IReadOnlyDictionary<uint, GachaTryExcel> trials,
        uint activityId,
        uint trialId)
    {
        return trials.TryGetValue(activityId, out var activity) &&
               activity.TryGirl.Contains(trialId);
    }

    private static long GetFirstStart(ActivityExcel activity)
    {
        var trimmed = activity.StartTime.Trim().Trim('[', ']');
        var first = trimmed.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault();
        return long.TryParse(first, out var value) ? value : 0;
    }
}
