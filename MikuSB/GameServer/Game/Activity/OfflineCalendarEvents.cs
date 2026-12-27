using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Game.Activity;

internal sealed partial class OfflineCalendarEvents(PlayerInstance player, NtfSyncPlayer? sync)
{
    private const uint Festival = 72, Activity = OfflineActivityState.GroupId, CalendarSlot = 510;

    private sealed class Visit
    {
        public uint Day { get; set; }
    }

    private bool changed;
    private uint Read(uint group, uint sid) => player.Data.Attrs.FirstOrDefault(a => a.Gid == group && a.Sid == sid)?.Val ?? 0;

    private void Set(uint group, uint sid, uint value)
    {
        if (Read(group, sid) == value) return;
        var attr = RewardGrant.GetOrCreateAttr(player, group, sid);
        attr.Val = value;
        if (sync != null) RewardGrant.SyncAttr(player, sync, attr);
        changed = true;
    }

    internal static bool Refresh(PlayerInstance player, NtfSyncPlayer? sync, uint today)
    {
        var calendar = new OfflineCalendarEvents(player, sync);
        return calendar.Refresh(today, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    }

    internal bool Refresh(uint today, long now)
    {
        if (Rows("house/MessageActivity/ActivityTime").Length == 0 && Rows("activity/player_return/return").Length == 0)
            return false;
        var last = OfflineState.Read<Visit>(player, CalendarSlot);
        if (last.Day >= today) return false;
        // On old saves the mission reset and login day predate this calendar. Use the
        // latest known day, so a reconnect and a first visit never count as a return.
        var previous = Math.Max(last.Day, Math.Max(Read(10009, 96), Read(OfflineActivityQuests.LoginDayGroup, 1)));
        RefreshMessages(now);
        RefreshReturn(today, previous, now);
        last.Day = today;
        OfflineState.Write(player, CalendarSlot, last);
        return changed;
    }

    private static JsonObject[] Messages(uint id) =>
        Rows("house/MessageActivity/MessageContent").Where(r => Value(r, "ActivityID") == id).ToArray();

    private void RefreshMessages(long now)
    {
        var id = Read(Festival, 1);
        var periods = Rows("house/MessageActivity/ActivityTime").Where(row =>
            OfflineActivityState.Timestamp(ScriptRequest.Text(row["StartTime"]) ?? "") is > 0 and var start && start <= now);
        var period = id == 0 ? periods.MaxBy(r => Value(r, "ActivityID")) :
            periods.FirstOrDefault(r => Value(r, "ActivityID") == id);
        if (period == null) return;
        id = Value(period, "ActivityID");
        var unlocks = Numbers(period["UnlockNum"]);
        var messages = Messages(id).Where(m => Value(m, "EasterEgg") == 0).ToArray();
        if (id == 0 || messages.Length == 0 || unlocks.Length == 0) return;
        Set(Festival, 1, id);
        var days = Read(Festival, 2);
        if (days < unlocks.Length)
        {
            days++;
            Set(Festival, 2, days);
        }
        // The table specifies the number per visit, not a fixed character sequence.
        // Keep previously opened letters and fill only missing slots in table order.
        var need = unlocks.Take((int)Math.Min(days, (uint)unlocks.Length)).Sum(v => (long)v)
                   - messages.Count(m => Read(Festival, 1000 + Value(m, "NpcID")) != 0);
        foreach (var message in messages)
        {
            if (need <= 0) break;
            var npc = Value(message, "NpcID");
            if (npc == 0 || Read(Festival, 1000 + npc) != 0) continue;
            Set(Festival, 1000 + npc, 1);
            need--;
        }
    }

    internal bool ReadMessage(uint npc)
    {
        var id = Read(Festival, 1);
        var messages = Messages(id);
        var message = messages.FirstOrDefault(m => Value(m, "NpcID") == npc);
        if (id == 0 || npc == 0 || message == null) return false;
        var open = Value(message, "EasterEgg") == 0 ? Read(Festival, 1000 + npc) == 1 :
            messages.Where(m => Value(m, "EasterEgg") == 0).All(m => Read(Festival, 3000 + Value(m, "NpcID")) == 1);
        if (!open) return false;
        Set(Festival, 3000 + npc, 1);
        return true;
    }

    internal async Task<JsonObject?> ClaimMessages(uint id, uint count)
    {
        if (sync == null || id == 0 || id != Read(Festival, 1) || count is 0 or > 999 ||
            Read(Festival, 100 + count) != 0) return null;
        var row = Rows("house/MessageActivity/ActivityRewards").FirstOrDefault(r =>
            Value(r, "ActivityID") == id && Value(r, "MessageNum") == count);
        if (row?["Rewards"] is not JsonArray { Count: > 0 } rewards ||
            Messages(id).Count(m => Read(Festival, 3000 + Value(m, "NpcID")) == 1) < count) return null;
        var items = rewards.Select(Numbers).ToArray();
        await RewardGrant.GrantManyAsync(player, sync, items);
        Set(Festival, 100 + count, 1);
        return new JsonObject { ["tbRewards"] = RewardGrant.ToAwardArray(items) };
    }
}
