using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Game.Rogue;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Activity;

internal sealed partial class OfflineAchievements
{
    private sealed class OnlineCalendar
    {
        public uint Day { get; set; }
    }

    private static class Fragments
    {
        internal static readonly Dictionary<uint, uint> ByEntry = LocalTables.Rows("riki/Riki")
            .Where(r => LocalTables.Value(r, "Type") == 7 && r["Condition"] is JsonArray { Count: 2 })
            .ToDictionary(r => LocalTables.Value(r, "Id"), r => ScriptRequest.UInt(r["Condition"]![1]));
    }

    // Full-unlock profiles prefill all group 103 pages. A fragment also needs its
    // actual group 11 reading mark, recorded by FragmentStory / AddExploreRiki.
    internal bool RecordCollection()
    {
        if (!ByType.Contains(110)) return false;
        var read = player.Data.Attrs.Where(a => a.Gid == 11 && a.Val != 0).Select(a => a.Sid).ToHashSet();
        if (read.Count == 0) return false;
        var pages = player.Data.Attrs.Where(a => a.Gid == 103 && a.Sid < 500 && a.Val != 0)
            .ToDictionary(a => a.Sid, a => a.Val);
        if (pages.Count == 0) return false;
        return Update(110, row => (uint)row.Keys.Distinct().Count(id =>
        {
            var (sid, mask) = LocalCollection.Position(id);
            return (pages.GetValueOrDefault(sid) & mask) != 0 &&
                Fragments.ByEntry.TryGetValue(id, out var fragment) && read.Contains(fragment);
        }));
    }

    internal bool RecordContacts()
    {
        if (!ByType[63].Any(row => !Paid(row.ID) && Read(row.ID) >> 1 < row.Target)) return false;
        uint count;
        try
        {
            lock (LocalFriends.Gate)
            {
                var book = LocalFriends.Book(player);
                if (book.Friends.Count == 0) return false;
                // ContactIds checks consent on both ledgers. Skip the built-in service contact.
                count = (uint)LocalFriends.ContactIds(player, book).Count(id => !LocalFriends.ServerContact(id));
            }
        }
        catch (JsonException) { return false; }
        return Update(63, _ => count);
    }

    // Online.GetWeeklyPoint reads 23/1. Read the existing online calendar before it rolls
    // over on login. A missing date must not turn old points into a fresh score on reconnect.
    internal bool RestoreWeeklyPoints(uint today)
    {
        const uint unverifiedWeek = 3;
        var points = player.Data.Attrs.FirstOrDefault(a => a.Gid == 23 && a.Sid == 1)?.Val ?? 0;
        if (points == 0 || today == 0) return false;
        var day = OfflineState.Read<OnlineCalendar>(player, 600).Day;
        var week = (today + 3) / 7;
        var blocked = player.Data.Attrs.FirstOrDefault(a =>
            a.Gid == OfflineActivityQuests.LoginDayGroup && a.Sid == unverifiedWeek);
        if (day == 0 || day > today)
        {
            var until = (uint)(((ulong)Math.Max(today, day) + 3) / 7);
            if (blocked?.Val >= until) return false;
            (blocked ?? RewardGrant.GetOrCreateAttr(player, OfflineActivityQuests.LoginDayGroup, unverifiedWeek)).Val = until;
            return true;
        }
        if ((day + 3) / 7 != week || blocked?.Val >= week) return false;
        var changed = Update(66, _ => points);
        if (OfflineBattlePass.Current is { } pass)
            foreach (var id in pass.Weekly)
                if (OfflineActivityQuests.QuestType(id) == 66)
                    changed |= OfflineActivityQuests.RecordGameResult(player, sync, id, points);
        return changed;
    }

    private static bool Successful(JsonObject request) =>
        (!request.ContainsKey("bFail") || request["bFail"]?.GetValueKind() == JsonValueKind.False) &&
        (!request.ContainsKey("bWin") || request["bWin"]?.GetValueKind() == JsonValueKind.True) &&
        (!request.ContainsKey("bSuccess") || request["bSuccess"]?.GetValueKind() == JsonValueKind.True);

    // Consume only DeadByPlayerCount on a successfully settled manual battle. A single
    // report above every configured lifetime tier is not a credible count.
    internal static void RecordDestructibles(PlayerInstance player, NtfSyncPlayer sync, JsonObject request)
    {
        var broken = ScriptRequest.UInt(request["nDestructibleNum"]);
        if (broken > 0 && Successful(request) && ByType[116].Any(row => row.Target >= broken))
            Record(player, sync, 116, 0, broken);
    }

    // Called once after a matching battle seed has been consumed. Sweeps and skipped story
    // scenes have neither an actor report nor breakable objects.
    internal static void RecordBattle(PlayerInstance player, NtfSyncPlayer sync, JsonObject request,
        bool destructibles = true)
    {
        if (destructibles) RecordDestructibles(player, sync, request);
        if (!Successful(request) || request["tbKill"] is not (JsonArray or JsonObject) ||
            !RogueCombat.TryRead(request, out var report))
            return;
        var kills = report.Normal + report.Elite + report.Boss;
        if (kills == 0) return;
        // Achievement_Function.OnMonsterSettlement counts category slots 1, 2 and 3 only.
        (report with { Kills = kills, Monsters = [] }).Record(player, sync);
    }
}
