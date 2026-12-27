using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using MikuSB.GameServer.Server.CallGS;
using static MikuSB.GameServer.Game.Activity.LocalTables;

namespace MikuSB.GameServer.Game.Player;

internal static class LocalCollection
{
    private const uint Group = 103;

    // RikiLogic.GetTask uses 30-bit pages. Entry 30 occupies bit zero on the first page.
    internal static (uint Sid, uint Mask) Position(uint id)
    {
        var category = id / 1000;
        var entry = id % 1000;
        return ((category - 1) * 30 + (entry + 29) / 30, 1u << (int)(entry % 30));
    }

    internal static bool Mark(PlayerInstance player, NtfSyncPlayer sync, uint id)
    {
        if (id < 1001 || id % 1000 == 0) return false;
        var (sid, mask) = Position(id);
        var found = RewardGrant.GetOrCreateAttr(player, Group, sid);
        if ((found.Val & mask) != 0) return false;
        found.Val |= mask;
        RewardGrant.SyncAttr(player, sync, found);
        var dot = RewardGrant.GetOrCreateAttr(player, Group, sid + 500);
        dot.Val |= mask;
        RewardGrant.SyncAttr(player, sync, dot);
        return true;
    }

    internal static bool Souvenir(PlayerInstance player, NtfSyncPlayer sync, uint id)
    {
        var entry = Rows("riki/Riki").FirstOrDefault(r => Value(r, "Type") == 13 && Value(r, "Id") == id);
        if (entry == null || Numbers(entry["Condition"]) is not [4, 99, _, _] gdpl) return false;
        if (!GameData.OtherItemData.TryGetValue(GameResourceTemplateId.FromGdpl(gdpl), out var item) ||
            item.LuaType != "riki_souvenir_box" || item.Param1 != id) return false;
        return Mark(player, sync, id);
    }

    internal static bool Explore(PlayerInstance player, NtfSyncPlayer sync, uint fragment)
    {
        if (fragment == 0) return false;
        var story = Rows("fragmentstory/fragment_story").FirstOrDefault(s => Value(s, "ID") == fragment);
        if (story == null) return false;
        var item = Rows("riki/Riki").FirstOrDefault(r => Value(r, "Type") == 7 &&
            r["Condition"] is JsonArray { Count: 2 } pair &&
            ScriptRequest.UInt(pair[0]) == Value(story, "Type") && ScriptRequest.UInt(pair[1]) == fragment);
        if (item == null) return false;
        var read = RewardGrant.GetOrCreateAttr(player, 11, fragment);
        if (read.Val == 0)
        {
            read.Val = 1;
            RewardGrant.SyncAttr(player, sync, read);
        }
        Mark(player, sync, Value(item, "Id"));
        new OfflineAchievements(player, sync).RecordCollection();
        return sync.Custom.Count != 0;
    }

    internal static bool SelectLoading(PlayerInstance player, NtfSyncPlayer sync, uint[] add, uint[] remove)
    {
        var all = Rows("riki/Riki").Where(r => Value(r, "Type") == 10)
            .Select(r => Value(r, "Id")).ToHashSet();
        if (add.Length + remove.Length > all.Count || add.Intersect(remove).Any() ||
            add.Any(id => !all.Contains(id)) || remove.Any(id => !all.Contains(id))) return false;

        var previous = player.Data.Attrs.Where(x => x.Gid == Group).ToDictionary(x => x.Sid, x => x.Val);
        var next = new Dictionary<uint, uint>();
        foreach (var ids in new[] { add, remove })
        {
            foreach (var id in ids)
            {
                var (sid, mask) = Position(id);
                var bits = next.GetValueOrDefault(sid, previous.GetValueOrDefault(sid));
                next[sid] = ReferenceEquals(ids, add) ? bits | mask : bits & ~mask;
            }
        }
        if (!all.Any(id =>
            {
                var (sid, mask) = Position(id);
                return (next.GetValueOrDefault(sid, previous.GetValueOrDefault(sid)) & mask) != 0;
            })) return false;
        foreach (var (sid, bits) in next)
        {
            if (bits == previous.GetValueOrDefault(sid)) continue;
            var attr = RewardGrant.GetOrCreateAttr(player, Group, sid);
            attr.Val = bits;
            RewardGrant.SyncAttr(player, sync, attr);
        }
        return true;
    }
}
