using System.Collections.Concurrent;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Diagnostics;
using MikuSB.Util;
using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Misc;

[CallGSApi("Record_RTL")]
[CallGSApi("DownloadMultMediaLog")]
[CallGSApi("CallmeLogic_RecordLog")]
[CallGSApi("SurveyLogic_WriteLog")]
[CallGSApi("Report_UserInform")]
[CallGSApi("Questionnaire_Finish")]
[CallGSApi("do_server_file_check")]
internal class LocalDiagnostics : OfflineImmediateAction
{
    private static readonly Logger Log = new("LocalDiagnostics");
    private static readonly ConcurrentDictionary<string, long> Counts = new(StringComparer.Ordinal);

    internal override string ResponseApi(string api) => "";
    internal static long Count(string api) => Counts.GetValueOrDefault(api);

    // One-way client messages only. Never log raw payloads or submit them to an outside service.
    internal override (JsonNode Payload, NtfSyncPlayer? Sync) Apply(PlayerInstance player, string api, JsonNode? args)
    {
        switch (api)
        {
            case "LanguageChange":
                LocalFeedback.ChangeLanguage(player, args as JsonObject);
                break;
            case "Questionnaire_Finish":
                LocalFeedback.NoticeQuestionnaire(player, args as JsonObject);
                break;
            case "Report_UserInform":
                LocalFeedback.ProfileReport(player, args as JsonObject, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                break;
            case "do_server_file_check":
                break;
            default:
                LocalGameMetrics.TryRecord(api, args);
                break;
        }
        var count = Counts.AddOrUpdate(api, 1, static (_, n) => n + 1);
        if (count != 1 && count % 100 != 0) return (new JsonObject(), null);
        if (api == "do_server_file_check")
            _ = CheckManifestAsync();
        else if (api is "Report_UserInform" or "Questionnaire_Finish")
            Log.Info($"{api} 离线模式下未提交至外部服务，未发奖。");
        else if (api == "Record_RTL")
            Log.Info($"本机延迟 {LocalTables.Value(args, "rtl")} ms，共 {count} 次记录。");
        else
            Log.Debug($"{api} 本地计数 {count}");
        return (new JsonObject(), null);
    }

    private static async Task CheckManifestAsync()
    {
        try { Log.Info(await LocalResourceCheck.Run()); }
        catch (Exception ex) { Log.Warn($"未能完成本机资源检查（{ex.GetType().Name}）。"); }
    }
}
