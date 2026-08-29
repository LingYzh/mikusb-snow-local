using System.Text.Json;

namespace MikuSB.GameServer.Game.Activity;

public static class ActivityRequestParser
{
    private static readonly string[] ActivityIdPropertyNames = ["nId", "nID", "id", "ID"];

    public static bool TryReadActivityId(string? payload, out uint activityId)
    {
        activityId = 0;
        if (string.IsNullOrWhiteSpace(payload))
            return false;

        try
        {
            using var document = JsonDocument.Parse(payload);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return false;

            foreach (var propertyName in ActivityIdPropertyNames)
            {
                if (!document.RootElement.TryGetProperty(propertyName, out var property) ||
                    !TryReadPositiveUInt(property, out activityId))
                    continue;

                return true;
            }
        }
        catch (JsonException)
        {
            // Activity UI retries on an error payload, so malformed input must not escape the handler.
        }

        activityId = 0;
        return false;
    }

    private static bool TryReadPositiveUInt(JsonElement value, out uint activityId)
    {
        activityId = 0;
        if (value.ValueKind == JsonValueKind.Number)
            return value.TryGetUInt32(out activityId) && activityId > 0;

        return value.ValueKind == JsonValueKind.String &&
               uint.TryParse(value.GetString(), out activityId) &&
               activityId > 0;
    }
}
