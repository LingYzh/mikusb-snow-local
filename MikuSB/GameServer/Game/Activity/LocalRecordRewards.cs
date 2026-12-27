using System.Globalization;
using MikuSB.Data;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Activity;

// Personal records are projections of named local game modes. No generic Record payload,
// ranking, payment receipt or paid entitlement participates in these milestones.
public static class LocalRecordRewards
{
    internal const uint Slot = 641;
    private static readonly (int Target, uint Amount)[] Grants =
        [(1, 1), (3, 2), (5, 3), (10, 4), (20, 5), (30, 6), (50, 8), (80, 10)];

    internal static int Clears(PlayerInstance player)
    {
        // BuildPlayerAttr pre-fills stars (21) and timestamps (22). Only the chapter settlement
        // writes the first-clear marker. Exclude the skippable prologue and non-combat scenes.
        var completed = player.Data.Attrs
            .Where(a => a.Gid == OfflineActivityQuests.StageClearGroup && a.Val == 1)
            .Select(a => a.Sid).ToHashSet();
        if (completed.Count == 0) return 0;
        return GameData.MainChapters.Values.Where(c => c.Difficult == 1 && c.ID != 25)
            .SelectMany(c => c.LevelIds).Count(id => completed.Remove(id) && !GameData.PrologueLevels.Contains(id)
                && GameData.ChapterLevelData.TryGetValue(id, out var level) && level.StarMask != 0);
    }

    // A present receipt is always a nonzero 8-bit mask serialized by OfflineState.Write.
    // Never turn an unreadable or duplicate receipt into an empty, payable record.
    private static uint? Claimed(PlayerInstance player)
    {
        uint mask = 0;
        foreach (var attr in player.Data.StrAttrs)
        {
            if (attr.Gid != OfflineState.ServerGroup || attr.Sid != Slot) continue;
            if (mask != 0 || !uint.TryParse(attr.Val, NumberStyles.None, CultureInfo.InvariantCulture, out mask) ||
                mask is 0 or > 255 || attr.Val != mask.ToString(CultureInfo.InvariantCulture)) return null;
        }
        return mask;
    }

    private static uint Best(PlayerInstance player, uint group, string table)
    {
        uint best = 0;
        foreach (var attr in player.Data.StrAttrs)
        {
            if (attr.Gid != group || attr.Sid < 114 || attr.Sid % 10 != 4 ||
                !uint.TryParse(attr.Val, NumberStyles.None, CultureInfo.InvariantCulture, out var score) ||
                score <= best || OnlineTables.Row(table, (attr.Sid - 104) / 10, "ID") == null) continue;
            best = score;
        }
        return best;
    }

    public static string Summary(PlayerInstance player, DateTimeOffset now)
    {
        var clears = Clears(player);
        var next = Grants.FirstOrDefault(x => x.Target > clears);
        var progress = Claimed(player) == null ? "领取记录异常，已暂停发奖" :
            next.Target == 0 ? "全部里程已达成" : $"下档还差 {next.Target - clears} 关";
        var p = new OnlineState(player, null);
        var tower = p.Get(24, 9502);
        var assault = p.Get(24, 60208);
        var classic = Best(player, 50, "challenge/boss/boss");
        var pvp = Best(player, 51, "challenge/bosspvp/boss");
        var season = Best(player, 26, "challenge/seasonboss/seasonleveldes");
        var world = LocalTables.Rows(OnlineTables.WorldList).SelectMany(period => OnlineLogin.Results(p, period))
            .Select(r => r.Score).DefaultIfEmpty().Max();
        return $"普通主线战斗首通 {clears} 关，{progress}。序章、预解锁和扫荡不计入。\n" +
            $"单人训练通关 · 塔防 {tower} 次，突击 {assault} 次。\n" +
            $"本地已存最高记录 · 经典 {classic} 分，拟境 {pvp} 分，赛季伤害 {season}，世界伤害 {world}。";
    }

    private static string Key(PlayerInstance player, uint id, int clears, uint claimed) =>
        FormattableString.Invariant($"R1-{player.Uid}-{id}-{clears}-{claimed}");

    public static IEnumerable<(uint Id, string Label, string Detail, string Key)> Options(
        PlayerInstance player, string action, DateTimeOffset now)
    {
        if (action != "records" || Claimed(player) is not { } mask) yield break;
        var clears = Clears(player);
        for (var i = 0; i < Grants.Length; i++)
        {
            var (target, amount) = Grants[i];
            if (clears < target) yield break;
            if ((mask & (1u << i)) != 0) continue;
            var id = 101u + (uint)i;
            yield return (id, $"首通 {target} 关", $"光纤轴突 ×{amount}。单机里程，每档限领一次。",
                Key(player, id, clears, mask));
        }
    }

    // Called in the player's action queue. Re-evaluate live progress and commit the receipt
    // together with the exact stack change through the existing transactional item grant.
    public static async Task<string> Claim(PlayerInstance player, NtfSyncPlayer sync, string action, uint id,
        string key, DateTimeOffset now)
    {
        if (action != "records" || id is < 101 or > 108) return "无效的首通里程。";
        if (Claimed(player) is not { } mask) return "领取记录异常，已暂停发奖。";
        var index = (int)id - 101;
        var bit = 1u << index;
        var (target, amount) = Grants[index];
        if ((mask & bit) != 0) return "该档里程已领取。";
        var clears = Clears(player);
        if (clears < target || key != Key(player, id, clears, mask)) return "首通里程已变化，请刷新后重新选择。";
        var item = new SimpleItem { G = 5, D = 9, P = 1, L = 2, Count = amount };
        var delta = await MailAward.Grant(player, new Mail { Attachments = { item } },
            () => OfflineState.Write(player, Slot, mask | bit), Slot);
        if (delta == null) return "背包空间不足或保存失败，里程奖励尚未领取。";
        sync.MergeFrom(delta);
        return $"已领取首通 {target} 关奖励，获得光纤轴突 ×{amount}。";
    }
}
