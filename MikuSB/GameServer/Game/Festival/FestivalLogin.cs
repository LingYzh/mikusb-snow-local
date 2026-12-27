using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using System.Text.Json.Nodes;
using static MikuSB.GameServer.Game.Festival.FestivalData;

namespace MikuSB.GameServer.Game.Festival;

internal static class FestivalLogin
{
    private const uint FishingCalendar = 324;
    private sealed class FishingDay { public uint Day { get; set; } }

    // The exported limited nodes all recover on 0..6 (every weekday). Do not reset
    // lifetime fish records, collection flags or the saved total experience.
    private static readonly HashSet<uint> DailyCounters = Rows("dlc/fishing/fishingnode")
        .Where(node => node.U("Times") > 0 && node["Recover"].Ids() is [0, 1, 2, 3, 4, 5, 6])
        .Select(node => 10001 + 10 * node.U("ID")).Append(5u).ToHashSet();

    internal static bool RefreshDay(PlayerInstance player, NtfSyncPlayer? sync, uint today)
    {
        var previous = OfflineState.Read<FishingDay>(player, FishingCalendar).Day;
        if (today <= previous) return false;
        if (previous != 0)
            foreach (var attr in player.Data.Attrs)
            {
                if (attr.Gid != 32 || attr.Val == 0 || !DailyCounters.Contains(attr.Sid)) continue;
                attr.Val = 0;
                if (sync != null) RewardGrant.SyncAttr(player, sync, attr);
            }
        OfflineState.Write(player, FishingCalendar, new FishingDay { Day = today });
        return true;
    }

    // These UIs consult attributes before they make any CallGS request.
    internal static bool Initialize(PlayerInstance player)
    {
        var changed = false;
        void Fill(uint gid, uint sid, uint id)
        {
            if (id == 0) return;
            var attr = RewardGrant.GetOrCreateAttr(player, gid, sid);
            if (attr.Val != 0) return;
            attr.Val = id;
            changed = true;
        }
        Fill(32, 3, Latest("dlc/fishing/activities").U("ID"));
        Fill(174, 1, Latest("dlc/climb_tower/climbtower_season", "OpenTime").U("ID"));
        Fill(152, 0, Latest("dlc/DreamCard/chall_time").U("ChallTimeID"));
        Fill(185, 1, Latest("dlc/DonoDuel/donoduel_season", "OpenTime").U("SeasonID"));
        return RefreshDay(player, null, OfflineActivityState.SignDayNow()) || changed;
    }
}

internal static class FestivalDrops
{
    // Only the single-roll groups used by these modes. Never use display-only previews as grants.
    internal static IEnumerable<uint[]> Items(uint id)
    {
        var drop = Row("drop/drop", id);
        if (drop == null) yield break;
        foreach (var part in drop["Drop"].Arrays())
        {
            if (part.Ids() is not [var group, 1, 1] || Row("drop/drop_grop", group) is not { } config) continue;
            var weighted = config.U("RandType") == 1;
            var dice = Random.Shared.Next(10000);
            foreach (var item in config["Grop"].Arrays())
            {
                if (item.Count < 3 || item[0].Ids() is not { Length: 4 } gdpl || item.At(2) == 0) continue;
                if (weighted && (dice -= (int)item.At(1)) >= 0 || !weighted && item.At(1) != 10000) continue;
                yield return [.. gdpl, item.At(2)];
                if (weighted) break;
            }
        }
    }
}
