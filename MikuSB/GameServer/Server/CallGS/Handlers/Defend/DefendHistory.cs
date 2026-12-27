using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.Database;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Player;
using static MikuSB.GameServer.Game.Exploration.ExplorationTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Defend;

internal sealed partial class DefendActions
{
    private const uint HistorySlot = 524;

    // The live activity remains in GID 10. Round 11 and the lifetime difficulty
    // clears 41..100 are shared. 141..200 and both reward bitmaps are per act.
    private static bool PerAct(uint sid) => sid is >= 1 and <= 8 or >= 20 and <= 30 or >= 141 and <= 200;

    private static bool Checkpoint(Expedition e) =>
        e.Player.Data.StrAttrs.Any(a => a.Gid == G && a.Sid == 1 && !string.IsNullOrEmpty(a.Val));

    private static bool Pending(Expedition e) => Checkpoint(e) ||
        e.Player.Data.StrAttrs.Any(a => a.Gid == OfflineState.ServerGroup && a.Sid == Slot);

    // Persist the receipt and the inventory in one transaction, as for DLC achievements.
    private static async Task<JsonObject> Payout(Expedition e, List<uint[]> awards,
        Dictionary<uint, uint> flags, string key)
    {
        if (awards.Count == 0) return new JsonObject { [key] = new JsonArray() };
        using var payout = new AchievementPayout(e.Player);
        if (!payout.Fits(awards)) return Bad("tip.reward_not_exist");
        var staged = new Expedition(e.Player);
        foreach (var (sid, bits) in flags) staged.Set(G, sid, e.Get(G, sid) | bits);
        var result = await staged.Grant(awards);
        if (!payout.Commit(staged.Sync)) return Bad("tip.reward_not_exist");
        e.Sync.MergeFrom(staged.Sync);
        return new JsonObject { [key] = result };
    }

    private static JsonObject OpenPeriod(Expedition e, JsonObject p)
    {
        // The old empty request and login do not implicitly change a saved act.
        if (!p.ContainsKey("nID")) return Open(e);
        var id = p.U("nID");
        var target = Find(Dir + "defend_act", id);
        var dlc = e.Get(15, 1);
        if (target == null || dlc == 0 || target.U("DlcId") != dlc || target.U("Coverage") != 0 ||
            (p.ContainsKey("nDlcId") && p.U("nDlcId") != dlc) ||
            DateTimeOffset.UtcNow.ToUnixTimeSeconds() >= OfflineDlcHistory.EndUnix ||
            OfflineActivityState.ParseTime(TimeText(target["StartTime"])) is not { } start ||
            start > DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).DateTime ||
            !Levels(target).Any()) return Bad();

        e.Index();
        var current = e.Get(G, 0);
        if (current == 0) current = Latest(Dir + "defend_act").U("ID");
        if (current != id)
        {
            if (Pending(e))
                return new JsonObject { ["bOpen"] = false, ["nResumeId"] = current };
            if (current == 0 || Find(Dir + "defend_act", current) == null) return Bad();
            Dictionary<uint, Dictionary<uint, uint>> history;
            try
            {
                history = OfflineState.ReadLedger<Dictionary<uint, Dictionary<uint, uint>>>(e.Player, HistorySlot);
            }
            catch (JsonException) { return Bad(); }

            if (history.ContainsKey(current) || history.Values.Any(row => row == null)) return Bad();
            history.Remove(id, out var restored);
            restored ??= [];
            var saved = e.Player.Data.Attrs.Where(a => a.Gid == G && PerAct(a.Sid) && a.Val != 0)
                .ToDictionary(a => a.Sid, a => a.Val);
            history[current] = saved;
            var previous = CommunityStore.GetSlot(e.Player, HistorySlot);
            var oldId = e.Get(G, 0);
            OfflineState.Write(e.Player, HistorySlot, history);
            foreach (var sid in saved.Keys.Union(restored.Keys))
                if (PerAct(sid)) e.Set(G, sid, restored.GetValueOrDefault(sid));
            e.Set(G, 0, id);
            if (!DatabaseHelper.TrySaveDatabaseType(e.Player.Data))
            {
                CommunityStore.Restore(e.Player, HistorySlot, previous);
                foreach (var sid in saved.Keys.Union(restored.Keys))
                    if (PerAct(sid)) e.Set(G, sid, saved.GetValueOrDefault(sid));
                e.Set(G, 0, oldId);
                return Bad();
            }
        }

        var response = Open(e);
        response["nEndTime"] = OfflineDlcHistory.EndUnix;
        response["nDlcId"] = dlc;
        return response;
    }
}
