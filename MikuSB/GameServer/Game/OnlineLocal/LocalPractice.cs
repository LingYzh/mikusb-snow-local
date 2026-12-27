using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server;
using MikuSB.GameServer.Server.CallGS;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using static MikuSB.GameServer.Game.OnlineLocal.OnlineTables;

namespace MikuSB.GameServer.Game.OnlineLocal;

// The tutorial is a real chapter with its own task, map, lineup and drops. It is
// absent from the AssaultOps mode's Training column in this particular export.
internal static class LocalPractice
{
    internal const uint ModeId = 106;
    internal const uint Chapter = 60208;

    private sealed record Support(Connection? Session, string? SessionId, bool Boss, long Generation);
    private static long sequence;
    private static readonly ConditionalWeakTable<PlayerInstance, Support> Clients = new();

    internal static long Generation(PlayerInstance player, bool boss = false) =>
        Clients.TryGetValue(player, out var features) && ReferenceEquals(features.Session, player.Connection)
        && features.SessionId == player.Connection?.SessionId && (!boss || features.Boss) ? features.Generation : 0;

    internal static bool Supports(PlayerInstance player, bool boss = false) => Generation(player, boss) != 0;

    internal static bool Available(DateTimeOffset now)
    {
        var mode = Mode(ModeId);
        var level = Row("online/chapter_level", Chapter, "ID");
        var map = Row("map/map", Chapter, "ID");
        var stamp = now.ToUnixTimeSeconds();
        return mode != null && mode.Number("Type") == 13 && mode.Number("Group") == ModeId
            && mode["Training"] is not JsonArray { Count: > 0 } && stamp >= Start(mode)
            && stamp < OfflineActivityState.Timestamp(ScriptRequest.Text(mode["EndTime"]) ?? "")
            && level.Number("MapID") == Chapter && HasPreset(level)
            && ScriptRequest.Text(level?["TaskPath"]) == "MultiTask/RandomTest/AssaultOps_1/Multi_AssaultOps_60208.Multi_AssaultOps_60208"
            && ScriptRequest.Text(map?["MapPath"]) == "MultiLevel/AssaultOps_1/AssaultOps_guide";
    }

    // Formation.ShowNormal selects slot 9. Formation.Req_UpdateLineup transmits
    // zero for every trial character, so this slot has no owned character GUIDs.
    internal static bool HasPreset(JsonObject? level)
    {
        if (level.Number("TeamRuleID") != 7005 || Row("item/formation/teamrule", 7005, "ID") is not { } rule)
            return false;
        return rule.Number("Limit") == 1 && rule["TrailFlag"].At(1) == 1 &&
            rule["AutoAdd"].At(1) == 1 && rule["Trail2"].At(0) == 103202 &&
            LocalTables.Numbers(Row("item/formation/trial_card", 103202, "ID")?["CardID"]) is [1, 15, 2, 1];
    }

    internal static bool Linked(uint mode, uint level) =>
        LocalTables.Numbers(Mode(mode)?["Training"]).Contains(level) ||
        mode == ModeId && level == Chapter && Available(DateTimeOffset.UtcNow);

    internal static void Advertise(PlayerInstance player, JsonObject req, JsonObject response)
    {
        if (req.Number("nLocalPracticeVersion") != 1) return;
        Clients.AddOrUpdate(player, new Support(player.Connection, player.Connection?.SessionId,
            req.Number("nLocalBossVersion") == 1, Interlocked.Increment(ref sequence)));
        if (Available(DateTimeOffset.UtcNow))
            response["tbLocalTraining"] = new JsonObject { ["nOnlineId"] = ModeId, ["nID"] = Chapter };
        if (Supports(player, boss: true)) response["bLocalBoss"] = true;
        NativeSoloMenu.Advertise(player, req, response);
    }
}
