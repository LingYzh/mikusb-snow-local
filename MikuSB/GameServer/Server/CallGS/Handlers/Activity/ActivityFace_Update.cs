using System.Globalization;
using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Activity;

[CallGSApi("ActivityFace_Update")]
internal sealed class ActivityFace_Update : OfflineImmediateAction
{
    internal override (JsonNode Payload, NtfSyncPlayer? Sync) Apply(PlayerInstance player, string api, JsonNode? args)
        => Update(player, args as JsonObject, DateTimeOffset.UtcNow);

    internal static (JsonNode Payload, NtfSyncPlayer? Sync) Update(PlayerInstance player, JsonObject? request, DateTimeOffset now)
    {
        const uint group = 60;
        var id = Value(request, "nId");
        var type = Value(request, "nType");
        var rejected = new JsonObject { ["nFaceId"] = id, ["sErr"] = "ui.TxtNotOpen" };
        var rows = Rows("activity/activityface/activityface");
        var rule = rows.FirstOrDefault(row => Value(row, "Id") == id);
        if (rule == null || id is 0 or > ushort.MaxValue || type is not (1 or 2 or 3)) return (rejected, null);
        var local = now.ToOffset(TimeSpan.FromHours(8)).DateTime;
        var day = DateOnly.FromDateTime(local.AddHours(-4));
        var start = OfflineActivityState.ParseTime(ScriptRequest.Text(rule["StartTime"]) ?? "");
        var end = OfflineActivityState.ParseTime(ScriptRequest.Text(rule["EndTime"]) ?? "");
        if (type == 1 && (start > local || end <= local)) return (rejected, null);
        var version = RewardGrant.GetOrCreateAttr(player, group, 0);
        var state = RewardGrant.GetOrCreateAttr(player, group, id);
        var count = version.Val == 1 ? (state.Val >> 1) & 31 : Math.Min(31u, state.Val);
        var mute = version.Val == 1 && (state.Val & 1) != 0;
        var date = version.Val == 1 ? state.Val >> 6 : LegacyDate(version.Val);
        var parsed = DateOnly.TryParseExact(date.ToString(CultureInfo.InvariantCulture), "yyyyMMdd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var previous);
        if (!parsed || day.DayNumber - previous.DayNumber >= 7) mute = false;
        if (!parsed || start != null && previous < DateOnly.FromDateTime(start.Value.AddHours(-4)) ||
            previous < day && Value(rule, "Lifelong") == 0) count = 0;
        var accepted = new JsonObject { ["nFaceId"] = id, ["nId"] = id, ["nType"] = type };
        switch (type)
        {
            case 1:
                if (mute || count >= Math.Max(1u, Value(rule, "Count")) || count >= 31) return (rejected, null);
                count++;
                date = DateKey(day);
                break;
            case 2:
                count = 0;
                break;
            case 3:
                if (request?["bFlag"] is not JsonValue flag || !flag.TryGetValue<bool>(out var requested))
                    return (rejected, null);
                // An active seven-day suppression ignores retries, including after a day reset.
                if (requested && mute) return (accepted, null);
                if (requested) date = DateKey(day);
                mute = requested;
                break;
        }
        var sync = new NtfSyncPlayer();
        if (version.Val != 1)
        {
            // The previous layout stored one shared Unix timestamp and plain counts.
            var legacy = LegacyDate(version.Val);
            var ids = rows.Select(r => Value(r, "Id")).ToHashSet();
            foreach (var old in player.Data.Attrs.Where(a => a.Gid == group && a.Sid != id && ids.Contains(a.Sid)))
            {
                old.Val = (legacy << 6) | (Math.Min(31u, old.Val) << 1);
                RewardGrant.SyncAttr(player, sync, old);
            }
            version.Val = 1;
            RewardGrant.SyncAttr(player, sync, version);
        }
        state.Val = (date << 6) | (count << 1) | (mute ? 1u : 0u);
        RewardGrant.SyncAttr(player, sync, state);
        RewardGrant.Save(player);
        return (accepted, sync);

        static uint DateKey(DateOnly value) => (uint)(value.Year * 10000 + value.Month * 100 + value.Day);
        static uint LegacyDate(uint stamp) => stamp < 1_000_000_000 ? 0 :
            DateKey(DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeSeconds(stamp).UtcDateTime.AddHours(4)));
    }
}
