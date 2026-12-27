using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database;
using MikuSB.Database.Inventory;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Activity;

internal static class OfflineBattlePass
{
    private const uint Group = 25;
    private const uint CurrentId = 1, Status = 2, Experience = 3, DailyXp = 4, WeeklyXp = 5;
    private const uint NormalLevel = 100, AdvancedLevel = 200;
    private const uint LastDay = 2;

    internal static readonly BattlePassTimeExcel? Current = ResolveCurrent(DateTime.Now);
    internal static readonly HashSet<uint> TaskIds = Current is { } pass ? [.. pass.Daily, .. pass.Weekly, .. pass.Normal] : [];

    private static BattlePassTimeExcel? ResolveCurrent(DateTime now)
    {
        var periods = GameData.BattlePassTimeData.Values
            .Select(row => (Row: row, Start: OfflineActivityState.ParseTime(row.StartTime),
                End: OfflineActivityState.ParseTime(row.EndTime)))
            .Where(p => p.Start <= now && p.End > p.Start).OrderBy(p => p.Start).ToArray();
        return periods.FirstOrDefault(p => now < p.End).Row ?? periods.LastOrDefault().Row;
    }

    private static uint Read(PlayerInstance player, uint sid) =>
        player.Data.Attrs.FirstOrDefault(a => a.Gid == Group && a.Sid == sid)?.Val ?? 0;

    private static void Set(PlayerInstance player, NtfSyncPlayer? sync, uint sid, uint value)
    {
        var attr = RewardGrant.GetOrCreateAttr(player, Group, sid);
        if (attr.Val != value)
            OfflineDailyMissions.Set(player, sync, attr, value);
    }

    internal static bool Refresh(PlayerInstance player, NtfSyncPlayer? sync, uint day)
    {
        if (Current is not { } pass)
            return false;
        var last = RewardGrant.GetOrCreateAttr(player, OfflineActivityQuests.LoginDayGroup, LastDay);
        var oldId = Read(player, CurrentId);
        if (oldId == pass.Id && last.Val == day)
            return false;

        var newSeason = oldId != 0 && oldId != pass.Id;
        var newDay = last.Val != 0 && last.Val != day;
        // Sign days start at 04:00 UTC+8. Day zero was a Thursday.
        var newWeek = newDay && (last.Val + 3) / 7 != (day + 3) / 7;
        Set(player, sync, CurrentId, pass.Id);
        if (newSeason)
        {
            // The purchase flag belongs to the recorded season, just like its XP.
            foreach (var sid in new uint[] { Status, Experience, 11, NormalLevel, AdvancedLevel })
                Set(player, sync, sid, 0);
            Reset(pass.Normal);
        }
        if (newWeek || newSeason)
        {
            Set(player, sync, WeeklyXp, 0);
            Reset(pass.Weekly);
        }
        if (newDay || newSeason)
        {
            Set(player, sync, DailyXp, 0);
            Reset(pass.Daily);
        }
        if (last.Val != day || newSeason)
        {
            foreach (var id in pass.Daily.Concat(pass.Weekly).Where(OfflineActivityQuests.IsLoginQuest))
            {
                var existing = OfflineActivityQuests.ReadProgress(player, id);
                if (last.Val != 0 || existing == 0)
                    OfflineActivityQuests.RecordGameResult(player, sync, id, 1, add: true);
            }
        }
        last.Val = day;
        return true;

        void Reset(uint[] tasks)
        {
            foreach (var attr in player.Data.Attrs)
                if (attr.Gid == OfflineActivityQuests.QuestGroup && attr.Val != 0 && tasks.Contains(attr.Sid))
                    OfflineDailyMissions.Set(player, sync, attr, 0);
        }
    }

    internal static void FirstOpen(PlayerInstance player, NtfSyncPlayer sync)
    {
        if (Current != null)
            Set(player, sync, 11, 1);
    }

    internal static JsonArray ClaimTasks(PlayerInstance player, NtfSyncPlayer sync, JsonArray? requested)
    {
        var result = new List<uint[]>();
        if (Current is not { } pass || requested == null)
            return [];
        var weekly = Read(player, WeeklyXp);
        var daily = Read(player, DailyXp);
        var total = Read(player, Experience);
        foreach (var pair in requested.OfType<JsonArray>())
        {
            if (pair.Count != 2)
                continue;
            var type = ScriptRequest.UInt(pair[0]);
            var id = ScriptRequest.UInt(pair[1]);
            var valid = type switch
            {
                1 => pass.Daily.Contains(id),
                2 => pass.Weekly.Contains(id),
                3 => pass.Normal.Contains(id),
                _ => false
            };
            if (!valid || OfflineActivityQuests.Claimable(player, id) is not [[4, 1, 4, var source, var amount]] ||
                source != type)
                continue;
            // These GDPLs display pass XP. They must not also create a consumable in the bag.
            if (type != 3)
                amount = Math.Min(amount, pass.MaxExPerWeek - Math.Min(weekly, pass.MaxExPerWeek));
            if (amount == 0 || amount > uint.MaxValue - total)
                continue;
            total += amount;
            if (type != 3)
                weekly += amount;
            if (type == 1)
                daily = (uint)Math.Min(uint.MaxValue, (ulong)daily + amount);
            OfflineActivityQuests.MarkClaimed(player, sync, id);
            result.Add([4, 1, 4, type, amount]);
        }
        if (result.Count != 0)
        {
            Set(player, sync, Experience, total);
            Set(player, sync, DailyXp, daily);
            Set(player, sync, WeeklyXp, weekly);
        }
        return RewardGrant.ToAwardArray(result);
    }

    // Native requests and the launcher use the same save boundary. Refresh can roll
    // over a week before claiming, so include its day marker and reset task values.
    internal sealed class Change(PlayerInstance player, bool alternative = false) : IDisposable
    {
        private readonly int count = player.Data.Attrs.Count;
        private readonly (PlayerAttr Attr, uint Value)[] prior = player.Data.Attrs.Where(a =>
            a.Gid is Group or 1 || a.Gid == OfflineActivityQuests.LoginDayGroup && a.Sid == LastDay ||
            a.Gid == OfflineActivityQuests.QuestGroup && TaskIds.Contains(a.Sid)).Select(a => (a, a.Val)).ToArray();
        private readonly string? ledger = alternative ? CommunityStore.GetSlot(player, OfflineTrainingQuests.Slot) : null;
        private readonly uint next = player.InventoryManager.InventoryData.NextUniqueUid;
        private readonly List<(BaseGameItemInfo Item, uint Count)> stacks = [];
        private bool saved;

        internal void Track(BaseGameItemInfo item) => stacks.Add((item, item.ItemCount));

        internal bool Save(NtfSyncPlayer delta) =>
            saved = delta.Items.Count == 0 ? DatabaseHelper.TrySaveDatabaseType(player.Data) :
                CommunityStore.Transaction(() => DatabaseHelper.TrySaveDatabaseType(player.Data) &&
                    DatabaseHelper.TrySaveDatabaseType(player.InventoryManager.InventoryData));

        public void Dispose()
        {
            if (saved) return;
            var attrs = player.Data.Attrs;
            if (attrs.Count > count) attrs.RemoveRange(count, attrs.Count - count);
            foreach (var (attr, value) in prior) attr.Val = value;
            if (alternative) CommunityStore.Restore(player, OfflineTrainingQuests.Slot, ledger);
            foreach (var (item, value) in stacks) item.ItemCount = value;
            var bag = player.InventoryManager.InventoryData;
            while (bag.NextUniqueUid > next) bag.Items.Remove(--bag.NextUniqueUid);
        }
    }

    internal static async Task<JsonArray> ClaimLevels(PlayerInstance player, NtfSyncPlayer sync, Change? change = null)
    {
        if (Current is not { ExpStep: > 0 } pass || !GameData.BattlePassLevels.TryGetValue(pass.Id, out var levels) ||
            levels.Count == 0)
            return [];
        var earned = Read(player, Experience) / pass.ExpStep;
        var max = levels.Last().Key;
        var rewards = new List<uint[]>();
        var normal = Collect(NormalLevel, false);
        var advanced = Read(player, Status) is 1 or 2 ? Collect(AdvancedLevel, true) : 0;
        if (rewards.Count == 0) return [];
        var payable = ReserveLevelRewards(player, pass.Id, rewards, change);
        if (payable == null) return [];
        await RewardGrant.GrantManyAsync(player, sync, payable);
        if (normal > 0) Set(player, sync, NormalLevel, normal);
        if (advanced > 0) Set(player, sync, AdvancedLevel, advanced);
        return RewardGrant.ToAwardArray(rewards);

        uint Collect(uint sid, bool premium)
        {
            var last = Read(player, sid);
            while (last < earned && last < max && levels.TryGetValue(last + 1, out var row))
            {
                var item = premium ? row.AdvanceAward : row.NormalAward;
                if (item.Length < 4)
                    return last;
                rewards.Add(item);
                last++;
            }
            if (last >= max && earned > last)
            {
                var box = premium ? pass.AdvanceBox : pass.NormalBox;
                if (box.Count >= 4)
                {
                    // The pass rules allow at most ten post-cap boxes per track per claim.
                    var additional = Math.Min(10, earned - last);
                    var count = (ulong)additional * (box.Count >= 5 ? box[4] : 1u);
                    rewards.Add([box[0], box[1], box[2], box[3], (uint)Math.Min(uint.MaxValue, count)]);
                    last += additional;
                }
            }
            return last;
        }
    }

    // The additional level box (701) opens immediately. Reserve its actual
    // contents, not the wrapper. Retrying a full bag sees the same rolls.
    private static List<uint[]>? ReserveLevelRewards(PlayerInstance player, uint season, List<uint[]> rewards, Change? change)
    {
        var payable = new List<uint[]>(rewards.Count);
        var roll = new Random(unchecked((int)(player.Uid * 397 ^ season ^
            Read(player, NormalLevel) * 31 ^ Read(player, AdvancedLevel))));
        foreach (var item in rewards)
        {
            if (item is not [_, _, _, _, > 0]) return null;
            var template = GameResourceTemplateId.FromGdpl(item);
            if (item[0] == 4 && GameData.OtherItemData.TryGetValue(template, out var box))
            {
                if (box.IsClosed) return null;
                if (box is { UseMode: 1, LuaType: "itembox" })
                {
                    if (ItemBoxRewards.Resolve(box.Param1, item[4], random: roll) is not { Count: > 0 } contents)
                        return null;
                    payable.AddRange(contents);
                    continue;
                }
            }
            payable.Add(item);
        }
        if (!new OnlineRewards.ClaimSpace(new OnlineState(player, null)).TryReserve([.. payable])) return null;
        // Only supplies and permanent consumables allocate stacks in this pass. Check
        // the entire UID range before granting either track, including opened boxes.
        var bag = player.InventoryManager.InventoryData;
        var next = bag.NextUniqueUid;
        foreach (var group in payable.GroupBy(row => GameResourceTemplateId.FromGdpl(row)))
        {
            var template = group.Key;
            var genre = group.First()[0];
            var cap = uint.MaxValue;
            if (genre == 4)
            {
                if (RewardGrant.CashId(template) != 0) continue;
                if (!GameData.OtherItemData.TryGetValue(template, out var box) ||
                    box.UseMode != 2 || !string.IsNullOrEmpty(box.Expiration)) return null;
                cap = box.GMnum > 0 ? box.GMnum : 99999u;
            }
            else if (genre != 5) return null;
            var stack = bag.Items.Values.FirstOrDefault(i => i.TemplateId == template && (genre == 5 || i.Expiration == 0));
            if (group.Sum(row => (long)row[4]) + (stack?.ItemCount ?? 0) > cap) return null;
            if (stack != null)
            {
                if (stack.UniqueId == 0 || stack.Expiration != 0 || bag.Items.GetValueOrDefault(stack.UniqueId) != stack)
                    return null;
                change?.Track(stack);
                continue;
            }
            if (next is 0 or uint.MaxValue || InventoryFlags.Find(bag, next) != null ||
                player.CharacterManager.GetCharacterByGUID(next) != null) return null;
            next++;
        }
        return payable;
    }
}
