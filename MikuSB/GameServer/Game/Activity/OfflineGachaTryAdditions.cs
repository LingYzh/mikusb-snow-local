using System.Text.Json;

namespace MikuSB.GameServer.Game.Activity;

public static class OfflineGachaTryAdditions
{
    private static readonly Dictionary<uint, uint[]> Girls = Load();

    public static bool TryGetGirls(uint activityId, out uint[] girls) => Girls.TryGetValue(activityId, out girls!);

    private static Dictionary<uint, uint[]> Load()
    {
        using var stream = typeof(OfflineGachaTryAdditions).Assembly
            .GetManifestResourceStream("OfflineGachaTryAdditions")
            ?? throw new InvalidOperationException("Offline trial additions are missing");
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.EnumerateArray().ToDictionary(
            row => row.GetProperty("ActId").GetUInt32(),
            row => row.GetProperty("TryGirl").EnumerateArray()
                .Select(value => value.GetUInt32()).ToArray());
    }
}
