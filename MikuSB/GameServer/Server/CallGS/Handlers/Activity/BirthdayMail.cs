using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Activity;

[CallGSApi("Activity_BirthdayMail_Gain")]
internal sealed class BirthdayMail : OfflineImmediateAction
{
    internal override (JsonNode Payload, NtfSyncPlayer? Sync) Apply(PlayerInstance player, string api, JsonNode? args)
        => Gain(player, ScriptRequest.UInt(args), DateTimeOffset.UtcNow);

    internal static (JsonNode Payload, NtfSyncPlayer? Sync) Gain(PlayerInstance player, uint year, DateTimeOffset now)
    {
        var bad = new JsonObject { ["err"] = "error.BadParam" };
        var today = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        if (year != today.Year && year + 1 != today.Year) return (bad, null);
        var rows = LocalTables.Rows("riki/wishmail");
        var rule = rows.FirstOrDefault(r => LocalTables.Value(r, "Id") == today.Year);
        var days = LocalTables.Value(rule, "Expiration");
        if (days == 0 || !rows.Any(r => LocalTables.Value(r, "Id") == year)) return (bad, null);
        var packed = player.Data.Attrs.FirstOrDefault(a => a.Gid == BirthdayPolicy.StorageGroupId &&
            a.Sid == BirthdayPolicy.StorageSid)?.Val ?? 0;
        if (!BirthdayPolicy.TryPack(packed / 100, packed % 100, out _)) return (bad, null);
        var month = (int)(packed / 100);
        var day = Math.Min((int)(packed % 100), DateTime.DaysInMonth((int)year, month));
        var birthday = new DateOnly((int)year, month, day);
        var age = today.DayNumber - birthday.DayNumber;
        if (age < 0 || age >= days) return (bad, null);

        // Mail.HandleBirthDayMail builds a special negative mail ID from the year.
        // wishmail.txt supplies the UI text and icon only. No ordinary mail attachment.
        var flag = RewardGrant.GetOrCreateAttr(player, 155, year);
        if (flag.Val != 0) return (bad, null);
        flag.Val = 1;
        var sync = new NtfSyncPlayer();
        RewardGrant.SyncAttr(player, sync, flag);
        RewardGrant.Save(player);
        return (new JsonObject(), sync);
    }
}
