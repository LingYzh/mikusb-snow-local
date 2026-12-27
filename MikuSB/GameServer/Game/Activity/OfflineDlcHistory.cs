using System.Text.Json;
using MikuSB.Database;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Exploration.ExplorationTables;

namespace MikuSB.GameServer.Game.Activity;

// GID 15/SID 1 is the resolved season shown by the client. Keep an explicit choice
// separately, so legacy saves and "follow current" still track the resource calendar.
internal static class OfflineDlcHistory
{
    private const uint Slot = 519;
    internal const uint EndUnix = 2_082_657_600; // 2035-12-31 04:00 UTC+8
    private sealed class Choice { public uint Id { get; init; } }
    private sealed record Season(uint Id, DateTime Start, DateTime End, uint[] Groups);

    private static readonly ExplorationCache<Season[]> Seasons = new(() =>
        (from row in Rows("dlc/dlc_activities")
         let id = row.U("ID")
         let start = OfflineActivityState.ParseTime(TimeText(row["EnterStartTime"]))
         let end = OfflineActivityState.ParseTime(TimeText(row["CloseEndTime"]))
         where id > 0 && start < end && row.U("Coverage") == 0 && row.U("Hide") == 0 &&
             row.U("CloseFlag") == 0 && !string.IsNullOrWhiteSpace(row["MainUI"]?.ToString())
         orderby start descending, id descending
         select new Season(id, start.Value, end.Value, row["MissionID"].Numbers())).ToArray());

    // A shared list entry can belong to the next season (group 145). Match
    // the unmodified group calendar, as the client does, before choosing an owner.
    private static readonly ExplorationCache<Dictionary<uint,uint>> Owners = new(() =>
    {
        var owners = new Dictionary<uint,uint>();
        foreach (var season in Seasons.Value)
        foreach (var group in season.Groups)
        {
            var time = Find("dlc/dlc_mission_time", group, "GroupID");
            if (time != null && (OfflineActivityState.ParseTime(TimeText(time["StartTime"])) >= season.End ||
                OfflineActivityState.ParseTime(TimeText(time["EndTime"])) <= season.Start)) continue;
            owners.TryAdd(group, season.Id);
        }
        return owners;
    });

    internal static bool Matches(uint season, uint group) =>
        season == 0 || !Owners.Value.TryGetValue(group, out var owner) || owner == season;

    private static uint Resolve(uint choice)
    {
        var now = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).DateTime;
        if (choice != 0)
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds() is >= OfflineActivityState.StartUnix and < EndUnix &&
                Seasons.Value.Any(x => x.Id == choice && x.Start <= now) ? choice : 0;
        return Seasons.Value.FirstOrDefault(x => x.Start <= now && now < x.End)?.Id ??
            Seasons.Value.FirstOrDefault(x => x.Start <= now)?.Id ?? 0;
    }

    // This slot contains only a preference. A damaged value cannot grant rewards.
    // Login can still resolve a current season without overwriting the old value.
    private static Choice ReadChoice(PlayerInstance player)
    {
        try { return OfflineState.Read<Choice>(player, Slot); }
        catch (JsonException) { return new Choice(); }
    }

    internal static void Initialize(Expedition e)
    {
        var id = Resolve(ReadChoice(e.Player).Id);
        if (id == 0) id = Resolve(0);
        if (id != 0) e.Set(15, 1, id);
    }

    internal static uint Open(PlayerInstance player, uint? requested, NtfSyncPlayer sync)
    {
        var previous = ReadChoice(player);
        var choice = requested ?? previous.Id;
        var id = Resolve(choice);
        if (id == 0 && !requested.HasValue) id = Resolve(0);
        if (id == 0) return 0;

        var attr = player.Data.Attrs.FirstOrDefault(a => a.Gid == 15 && a.Sid == 1);
        var oldId = attr?.Val;
        var current = attr ?? RewardGrant.GetOrCreateAttr(player, 15, 1);
        if (oldId != id || previous.Id != choice)
        {
            current.Val = id;
            var original = CommunityStore.GetSlot(player, Slot);
            if (previous.Id != choice) OfflineState.Write(player, Slot, new Choice { Id = choice });
            // A just-finished DLC can still be in the periodic save queue.
            // Persist earned inventory together with its clear flag when switching seasons.
            if (!CommunityStore.Transaction(() => DatabaseHelper.TrySaveDatabaseType(player.Data) &&
                DatabaseHelper.TrySaveDatabaseType(player.InventoryManager.InventoryData) &&
                DatabaseHelper.TrySaveDatabaseType(player.CharacterManager.CharacterData)))
            {
                if (oldId.HasValue) current.Val = oldId.Value;
                else player.Data.Attrs.Remove(current);
                if (previous.Id != choice) CommunityStore.Restore(player, Slot, original);
                return 0;
            }
        }
        // Always resend the selected id on retry, even if the last callback was lost.
        RewardGrant.SyncAttr(player, sync, current);
        return id;
    }
}
