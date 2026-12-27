using System.Text.Json;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Activity;

public sealed record NitaTreeLevel(uint Experience, uint[][] Rewards);

public static class NitaMonolopyState
{
    public const uint GroupId = 159;
    public const uint StrGroupId = 102;
    public const uint TreeExperienceSid = 1;
    public const uint RoundSid = 2;
    public const uint TreeRewardSid = 10;

    public static readonly NitaTreeLevel[] Levels = LoadLevels();

    internal static bool Number(JsonElement obj, string field, out uint result)
    {
        result = 0;
        return obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(field, out var value) &&
               value.ValueKind == JsonValueKind.Number && value.TryGetUInt32(out result);
    }

    internal static bool CurrentRound(PlayerInstance player, JsonElement request) =>
        request.ValueKind == JsonValueKind.Object && (!request.TryGetProperty("nRound", out _) ||
            Number(request, "nRound", out var round) && round ==
            (player.Data.Attrs.FirstOrDefault(a => a.Gid == GroupId && a.Sid == RoundSid)?.Val ?? 0));

    public static uint GetExperience(PlayerInstance player) =>
        RewardGrant.GetOrCreateAttr(player, GroupId, TreeExperienceSid).Val;

    public static bool TryClaim(PlayerInstance player, NtfSyncPlayer sync, uint index, out uint[][] rewards)
    {
        rewards = [];
        if (index == 0 || index > Levels.Length)
            return false;
        var config = Levels[index - 1];
        if (config.Experience == 0 || config.Experience > GetExperience(player))
            return false;
        var claimed = RewardGrant.GetOrCreateAttr(player, GroupId, TreeRewardSid + index);
        if (claimed.Val != 0)
            return false;
        claimed.Val = 1;
        RewardGrant.SyncAttr(player, sync, claimed);
        rewards = config.Rewards;
        return true;
    }

    private static NitaTreeLevel[] LoadLevels()
    {
        var path = Path.Combine(OfflineActivityState.ResourceRoot, "activity", "nita_monopoly", "tree.json");
        using var stream = File.OpenRead(path);
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.EnumerateArray().Select(row => new NitaTreeLevel(
            row.GetProperty("EX").GetUInt32(),
            row.GetProperty("Rewards").ValueKind == JsonValueKind.Array
                ? row.GetProperty("Rewards").EnumerateArray()
                    .Select(reward => reward.EnumerateArray().Select(value => value.GetUInt32()).ToArray()).ToArray()
                : [])).ToArray();
    }
}
