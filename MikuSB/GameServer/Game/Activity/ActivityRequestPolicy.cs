using MikuSB.Data.Excel;

namespace MikuSB.GameServer.Game.Activity;

public sealed record ActivityRequestDecision(bool IsPublished, string ResponsePayload);

public static class ActivityRequestPolicy
{
    public const string UnavailablePayload = "{\"sErr\":\"ui.TxtNotOpen\",\"sError\":\"ui.TxtNotOpen\"}";

    public static ActivityRequestDecision Resolve(
        string? payload,
        IReadOnlyDictionary<uint, ActivityExcel> activities)
    {
        return ActivityRequestParser.TryReadActivityId(payload, out var activityId) &&
               activities.ContainsKey(activityId)
            ? new ActivityRequestDecision(true, "{}")
            : new ActivityRequestDecision(false, UnavailablePayload);
    }
}
