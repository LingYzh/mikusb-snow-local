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

        var request = ReadRequest(payload);
        foreach (var propertyName in ActivityIdPropertyNames)
            if ((activityId = ReadId(request, propertyName)) != 0)
                return true;

        return false;
    }

    internal static JsonElement ReadRequest(string payload)
    {
        try
        {
            return JsonElement.Parse(payload, new JsonDocumentOptions { AllowDuplicateProperties = false });
        }
        catch (JsonException)
        {
            return default;
        }
    }

    internal static uint ReadId(JsonElement obj, string field) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(field, out var value) &&
        TryReadPositiveUInt(value, out var id) ? id : 0;

    internal static IEnumerable<uint> ReadIds(JsonElement obj, string field)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(field, out var list) ||
            list.ValueKind != JsonValueKind.Array)
            yield break;
        foreach (var value in list.EnumerateArray())
            if (TryReadPositiveUInt(value, out var id))
                yield return id;
    }

    private static bool TryReadPositiveUInt(JsonElement value, out uint activityId)
    {
        activityId = 0;
        if (value.ValueKind == JsonValueKind.Number)
            return value.TryGetUInt32(out activityId) && activityId > 0;

        if (value.ValueKind != JsonValueKind.String)
            return false;
        try
        {
            return uint.TryParse(value.GetString(), out activityId) && activityId > 0;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}
