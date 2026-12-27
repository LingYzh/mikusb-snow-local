using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Misc;

[CallGSApi("ZoneTime_ReqTime")]
internal sealed class ZoneTime_ReqTime : OfflineImmediateAction
{
    internal override string ResponseApi(string api) => "ZoneTime_ChangeTime";

    // ZoneTime.lua compares two fixed calendar dates, not the instant of the request.
    internal static (long Winter, long Alternate) Anchors(TimeZoneInfo clientZone)
    {
        var first = new DateTime(2025, 1, 1);
        var isSummer = clientZone.IsDaylightSavingTime(first);
        var alternate = (from month in Enumerable.Range(1, 12)
                         from day in new[] { 1, 11, 21 }
                         let date = new DateTime(2025, month, day)
                         where clientZone.IsDaylightSavingTime(date) != isSummer
                         select date).FirstOrDefault(new DateTime(2025, 6, 1));
        static long ServerStamp(DateTime date) => new DateTimeOffset(date, TimeSpan.FromHours(8)).ToUnixTimeSeconds();
        return (ServerStamp(first), ServerStamp(alternate));
    }

    internal override (JsonNode Payload, NtfSyncPlayer? Sync) Apply(PlayerInstance player, string api, JsonNode? args)
    {
        var (winter, alternate) = Anchors(TimeZoneInfo.Local);
        return (new JsonObject { ["nTime1"] = winter, ["nTime2"] = alternate }, null);
    }
}
