using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Festival;
using MikuSB.Proto;
using System.Globalization;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.DreamCard;

[CallGSApi("DreamCard_CheckOpen")]
public class DreamCard_CheckOpen : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var clock = DateTimeOffset.UtcNow;
        var now = clock.UtcDateTime.AddHours(8);
        var ids = GameData.DreamCardActivityData.Values
            .Where(x => IsOpen(x, now))
            .OrderBy(x => x.ID)
            .Select(x => JsonValue.Create(x.ID))
            .ToArray();

        var response = new JsonObject
        {
            ["tbID"] = new JsonArray(ids)
        };

        var sync = new NtfSyncPlayer();
        if (ids.Length != 0)
        {
            var selection = string.IsNullOrWhiteSpace(param) ? new JsonObject() : ScriptRequest.Parse(param);
            var period = selection == null ? null : DreamCardPeriods.Open(
                new FestivalPlayer(connection.Player!, sync), selection, clock.ToUnixTimeSeconds());
            if (period != null) response["tbOfflinePeriod"] = period;
            else if (selection == null || selection.ContainsKey("nOfflinePeriod")) response = FestivalData.Error();
        }
        await CallGSRouter.SendScript(connection, "DreamCard_CheckOpen", response.ToJsonString(), sync);
    }

    private static bool IsOpen(DreamCardActivityExcel config, DateTime now)
    {
        var start = ParseConfigTime(config.StartTime);
        if (!start.HasValue || start > now)
            return false;

        var end = ParseConfigTime(config.EndTime);
        if (end.HasValue && now >= end.Value)
            return false;

        return string.IsNullOrWhiteSpace(config.Condition);
    }

    private static DateTime? ParseConfigTime(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var normalized = raw.Trim().Trim('[', ']');
        if (normalized.Length != 12)
            return null;

        return DateTime.TryParseExact(
            normalized,
            "yyyyMMddHHmm",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var value)
            ? value
            : null;
    }
}
