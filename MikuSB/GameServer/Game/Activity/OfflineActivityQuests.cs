using System.Numerics;
using System.Text.Json;
using MikuSB.Data;
using MikuSB.Database;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using Newtonsoft.Json.Linq;

namespace MikuSB.GameServer.Game.Activity;

public static class OfflineActivityQuests
{
    public const uint QuestGroup = 7;
    public const uint ExtraMissionGroup = 60;
    public const uint LoginDayGroup = 10010;
    internal const uint StageClearGroup = 201;

    private const uint ChapterQuestType = 350;
    private sealed record Quest(uint Type, uint Target, uint Prerequisite, uint[][] Rewards, uint[] ChapterLevels, uint[] Parameters);
    private static readonly Dictionary<uint, Quest> Catalog = Load();
    private static readonly IReadOnlyDictionary<ulong, CardExcel> CardTemplates = GameData.CardData.Values.ToDictionary(
        card => GameResourceTemplateId.FromGdpl(card.Genre, card.Detail, card.Particular, card.Level));
    private static readonly HashSet<ulong> RareWeapons = GameData.WeaponData.Values
        .Where(weapon => weapon.Color >= 5)
        .Select(weapon => GameResourceTemplateId.FromGdpl(weapon.Genre, weapon.Detail, weapon.Particular, weapon.Level))
        .ToHashSet();
    private static readonly IReadOnlyDictionary<uint, uint[]> EventTasks = GameData.ActivityData.Values
        .Where(activity => OfflineActivityState.IsPublished(activity.Id) &&
            activity.Class is "activity_quest" or "activity_quest_return" or "extra_mission" or "daily_mission")
        .SelectMany(GetQuestIds).Concat(OfflineSevenDay.TaskIds).Concat(GameData.HouseOverview.Values)
        .Concat(OfflineBattlePass.TaskIds)
        .Concat(GameData.StarWishPeriods.Values.SelectMany(p => p.RepeatQuest))
        .Where(Catalog.ContainsKey).Distinct().GroupBy(id => Catalog[id].Type)
        .ToDictionary(group => group.Key, group => group.ToArray());

    public static IEnumerable<uint> GetQuestIds(ActivityExcel activity)
    {
        if (activity.Class is "daily_mission" or "extra_mission" && activity.CustomData1 is JArray custom)
            return custom.SelectMany(value => value is JArray group ? group.Values<uint>() : [value.Value<uint>()]);

        return new[] { activity.Daily, activity.Weekly, activity.Normal }.OfType<JArray>()
            .SelectMany(list => list.Values<uint>());
    }

    public static uint GetExtraQuestId(ActivityExcel activity, uint index)
    {
        return index is >= 1 and <= 7 && activity.CustomData1 is JArray quests && index <= quests.Count
            ? quests[(int)index - 1].Value<uint>()
            : 0;
    }

    public static bool IsFinished(PlayerInstance player, uint id) => MeetsTarget(id, ReadProgress(player, id));

    internal static bool HasReward(uint id) => Catalog.TryGetValue(id, out var quest) && quest.Rewards.Length > 0;

    internal static uint QuestType(uint id) => Catalog.TryGetValue(id, out var quest) ? quest.Type : 0;

    internal static uint[] Parameters(uint id) => Catalog.TryGetValue(id, out var quest) ? quest.Parameters : [];

    internal static bool RecordGameResult(PlayerInstance player, NtfSyncPlayer? sync, uint id, uint value, bool add = false)
    {
        if (value == 0 || !Catalog.TryGetValue(id, out var quest))
            return false;
        return add ? IncrementProgress(player, sync, id, quest, value)
            : SetProgress(player, sync, id, Math.Min(quest.Target, value));
    }

    internal static bool MeetsTarget(uint id, uint packed) =>
        Catalog.TryGetValue(id, out var quest) && packed >> 1 >= quest.Target;

    internal static bool IsLoginQuest(uint id) => Catalog.TryGetValue(id, out var quest) && quest.Type == 11;

    public static bool HasStageClear(PlayerInstance player, uint stage) =>
        player.Data.Attrs.Any(attr => attr.Gid == StageClearGroup && attr.Sid == stage && attr.Val > 0);

    public static bool Complete(PlayerInstance player, NtfSyncPlayer sync, uint id)
    {
        if (!Catalog.TryGetValue(id, out var quest) || IsFinished(player, id))
            return false;
        SetProgress(player, sync, id, quest.Target);
        DatabaseHelper.SaveDatabaseType(player.Data);
        return true;
    }

    internal static IReadOnlyList<uint[]>? Claimable(PlayerInstance player, uint id)
    {
        var progress = ReadProgress(player, id);
        if (!Catalog.TryGetValue(id, out var quest) || (progress & 1) != 0 || progress >> 1 < quest.Target ||
            quest.Prerequisite != 0 && (ReadProgress(player, quest.Prerequisite) & 1) == 0)
            return null;
        return quest.Rewards;
    }

    internal static void MarkClaimed(PlayerInstance player, NtfSyncPlayer sync, uint id)
    {
        var attr = RewardGrant.GetOrCreateAttr(player, QuestGroup, id);
        attr.Val |= 1;
        RewardGrant.SyncAttr(player, sync, attr);
    }

    public static async Task<IReadOnlyList<uint[]>?> ClaimQuest(PlayerInstance player, NtfSyncPlayer sync, uint id)
    {
        if (Claimable(player, id) is not { } rewards)
            return null;
        await RewardGrant.GrantManyAsync(player, sync, rewards);
        MarkClaimed(player, sync, id);
        return rewards;
    }

    public static async Task<IReadOnlyList<uint[]>> Claim(
        PlayerInstance player, NtfSyncPlayer sync, ActivityExcel activity, IEnumerable<uint> requestedIds)
    {
        if (activity.Id == OfflineDailyMissions.ActivityId && activity.Class == "daily_mission")
            return await OfflineDailyMissions.Claim(player, sync, requestedIds);
        if (activity.Class == "extra_mission")
            return [];

        var available = GetQuestIds(activity).ToHashSet();
        var rewards = new List<uint[]>();
        foreach (var id in requestedIds.Distinct())
        {
            if (available.Contains(id) && await ClaimQuest(player, sync, id) is { } items)
                rewards.AddRange(items);
        }
        return rewards;
    }

    internal static IReadOnlyList<uint[]> PrepareQuests(PlayerInstance player, NtfSyncPlayer sync,
        IEnumerable<uint> ids)
    {
        var rows = new List<uint[]>();
        foreach (var id in ids.Distinct())
        {
            if (Claimable(player, id) is not { } rewards) continue;
            // A later quest in the same batch may depend on this one.
            MarkClaimed(player, sync, id);
            rows.AddRange(rewards);
        }
        return rows;
    }

    internal static async Task<IReadOnlyList<uint[]>> ClaimAndSave(PlayerInstance player, NtfSyncPlayer sync,
        ActivityExcel activity, IEnumerable<uint> requestedIds)
    {
        if (activity.Id is not (26 or OfflineDailyMissions.ActivityId))
        {
            var legacy = await Claim(player, sync, activity, requestedIds);
            if (sync.Custom.Count > 0) RewardGrant.Save(player);
            return legacy;
        }

        using var receipt = new ActivityReceipt(player);
        IReadOnlyList<uint[]> rows;
        if (activity.Id == OfflineDailyMissions.ActivityId && activity.Class == "daily_mission")
            rows = OfflineDailyMissions.Prepare(player, receipt.Sync, requestedIds);
        else
        {
            var available = GetQuestIds(activity).ToHashSet();
            rows = PrepareQuests(player, receipt.Sync, requestedIds.Where(available.Contains));
        }
        if (!await receipt.Commit(activity.Id, 0, rows)) return [];
        sync.MergeFrom(receipt.Sync);
        return rows;
    }

    internal static bool RecordPcLogin(PlayerInstance player, string? provider, string? osVersion)
    {
        // Judge the client, not the operating system hosting the local service.
        if (provider?.StartsWith("pc_", StringComparison.OrdinalIgnoreCase) != true &&
            osVersion?.StartsWith("Windows", StringComparison.OrdinalIgnoreCase) != true)
            return false;
        var changed = false;
        foreach (var id in EventTasks.GetValueOrDefault(138u, []))
            changed |= SetProgress(player, null, id, 1);
        return changed;
    }

    internal static bool RecordLogin(PlayerInstance player, NtfSyncPlayer? sync, uint today)
    {
        var last = RewardGrant.GetOrCreateAttr(player, LoginDayGroup, 1);
        if (last.Val == today)
            return false;

        last.Val = today;
        foreach (var (id, quest) in Catalog)
        {
            if (quest.Type != 11 || OfflineDailyMissions.Contains(id) || OfflineBattlePass.TaskIds.Contains(id) ||
                OfflineCalendarEvents.IsReturnLoginQuest(id))
                continue;
            var attr = RewardGrant.GetOrCreateAttr(player, QuestGroup, id);
            if (attr.Val >> 1 < quest.Target)
                OfflineDailyMissions.Set(player, sync, attr, attr.Val + 2);
        }
        return true;
    }

    public static bool RecordChapterProgress(PlayerInstance player, NtfSyncPlayer? sync = null)
    {
        var cleared = player.Data.Attrs.Where(attr => attr.Gid == StageClearGroup && attr.Val > 0)
            .Select(attr => attr.Sid).ToHashSet();
        var changed = new OfflineAchievements(player, sync).Update(ChapterQuestType,
            row => row.Keys.Any(cleared.Contains) ? row.Target : 0);
        foreach (var id in EventTasks.GetValueOrDefault(ChapterQuestType, []))
        {
            var quest = Catalog[id];
            if (IsFinished(player, id) || !quest.ChapterLevels.Any(cleared.Contains))
                continue;

            changed |= SetProgress(player, sync, id, quest.Target);
        }
        return changed;
    }

    public static bool RecordPuzzleProgress(PlayerInstance player, NtfSyncPlayer? sync, IEnumerable<uint> tasks,
        uint placed, IReadOnlySet<uint> completedPhases, bool tuned)
    {
        var changed = false;
        foreach (var id in tasks)
        {
            if (!Catalog.TryGetValue(id, out var quest))
                continue;
            var progress = quest.Type switch
            {
                376 => placed,
                377 when quest.Parameters.Length > 1 && completedPhases.Contains(quest.Parameters[1]) => 1u,
                378 when tuned => 1u,
                _ => 0u
            };
            if (progress > 0)
                changed |= SetProgress(player, sync, id, Math.Min(progress, quest.Target));
        }
        return changed;
    }

    public static bool RecordSevenDayInventory(PlayerInstance player, NtfSyncPlayer? sync)
    {
        var characters = player.CharacterManager.CharacterData.Characters.Where(item => item.Expiration == 0).ToArray();
        var inventory = player.InventoryManager.InventoryData;
        var manifestations = (uint)characters.Sum(item =>
        {
            if (!CardTemplates.TryGetValue(item.TemplateId, out var card) || item.Break <= card.InitBreak)
                return 0L;

            if (card.BreakMatID > 10000)
                return (long)item.Break - card.InitBreak;

            const uint nodesPerManifestation = 9;
            return (long)(item.Break / nodesPerManifestation) - card.InitBreak / nodesPerManifestation;
        });
        var weapons = inventory.Weapons.Values;
        var supports = inventory.SupportCards.Values;
        var weaponBreaks = (uint)weapons.Sum(item => (long)item.Break);
        var parts = (uint)weapons.Sum(item => item.PartSlots.Values.Count(part => part != 0));
        var rareCards = (uint)characters.Count(item => CardTemplates.GetValueOrDefault(item.TemplateId)?.Color >= 5);
        var rareWeapons = (uint)weapons.Count(item => RareWeapons.Contains(item.TemplateId));

        uint Measure(uint type, uint key) => type switch
        {
            3 when key == 2 => (uint)weapons.Count,
            3 when key == 3 => (uint)supports.Count,
            23 => weaponBreaks,
            26 => (uint)characters.Length,
            30 => (uint)characters.Count(item => item.Level >= key),
            31 => (uint)weapons.Count(item => item.Level >= key),
            46 => (uint)supports.Count(item => item.Level >= key),
            47 => manifestations,
            49 when key == 1 => rareCards,
            49 when key == 2 => rareWeapons,
            72 => (uint)characters.Count(item => item.ProLevel >= key),
            75 => parts,
            _ => 0u
        };

        var changed = false;
        foreach (var id in OfflineSevenDay.TaskIds)
        {
            var quest = Catalog[id];
            var progress = Measure(quest.Type, quest.Parameters.FirstOrDefault());
            if (progress > 0)
                changed |= SetProgress(player, sync, id, Math.Min(progress, quest.Target));
        }
        var tasks = new OfflineAchievements(player, sync);
        foreach (var type in new uint[] { 3, 23, 26, 30, 31, 46, 47, 49, 72, 75 })
            changed |= tasks.Update(type, row => Measure(type, row.Keys.FirstOrDefault()));
        return changed;
    }

    public static bool RecordNerveProgress(PlayerInstance player, NtfSyncPlayer? sync)
    {
        const int groupCount = 6;
        const uint groupCompletionBit = 1u << 8;
        const uint nodeMask = (groupCompletionBit << 1) - 1;
        var completedGroups = new List<int>();
        uint unlockedNodes = 0;
        foreach (var card in player.CharacterManager.CharacterData.Characters)
        {
            if (card.Expiration != 0)
                continue;

            var groups = 0;
            foreach (var mask in card.Spines.Take(groupCount))
            {
                unlockedNodes += (uint)BitOperations.PopCount(mask & nodeMask);
                if ((mask & groupCompletionBit) != 0)
                    groups++;
            }
            completedGroups.Add(groups);
        }

        var tasks = new OfflineAchievements(player, sync);
        var changed = tasks.Update(50, _ => unlockedNodes);
        changed |= OfflineCalendarEvents.RecordReturnEvent(player, sync, 50, 0, unlockedNodes);
        changed |= tasks.Update(103, _ => unlockedNodes);
        changed |= tasks.Update(94, row => (uint)completedGroups.Count(n => n >= row.Keys.FirstOrDefault(1u)));
        foreach (var id in EventTasks.GetValueOrDefault(50u, []))
            changed |= SetProgress(player, sync, id, Math.Min(unlockedNodes, Catalog[id].Target));

        foreach (var id in EventTasks.GetValueOrDefault(104u, []))
        {
            var quest = Catalog[id];
            var threshold = quest.Parameters.FirstOrDefault(1u);
            var count = (uint)completedGroups.Count(groups => groups >= threshold);
            changed |= SetProgress(player, sync, id, Math.Min(count, quest.Target));
        }
        return changed;
    }

    public static bool RecordEchoProgress(PlayerInstance player, NtfSyncPlayer? sync)
    {
        // Gacha_Launch persists the number of completed draws in gacha group 5.
        var echoes = player.Data.Attrs.FirstOrDefault(attr => attr.Gid == 5 && attr.Sid == 1)?.Val ?? 0;
        var changed = false;
        foreach (var id in EventTasks.GetValueOrDefault(43u, []))
            changed |= SetProgress(player, sync, id, Math.Min(echoes, Catalog[id].Target));
        return changed;
    }

    public static bool RecordCombatTraining(PlayerInstance player, NtfSyncPlayer? sync)
    {
        var levels = GameData.DailyLevelData.Values.Where(level => level.Type == DailyLevelExcel.CombatTrainingType).ToArray();
        if (levels.Length == 0 || levels.Any(level => !HasStageClear(player, level.ID)))
            return false;

        var changed = false;
        foreach (var id in EventTasks.GetValueOrDefault(92u, []))
            changed |= SetProgress(player, sync, id, Catalog[id].Target);
        return changed;
    }

    public static void RecordTacticEvaluation(PlayerInstance player, NtfSyncPlayer sync, uint chapter, uint level)
    {
        new OfflineAchievements(player, sync).Update(74, row => row.Keys is [var c, var l] &&
            (c == uint.MaxValue || chapter == c) && (l == uint.MaxValue || level == l) ? 1u : 0u);
        foreach (var id in EventTasks.GetValueOrDefault(74u, []))
        {
            var quest = Catalog[id];
            if (quest.Parameters is [var chapterId, var levelId] && chapter == chapterId && level == levelId)
                SetProgress(player, sync, id, quest.Target);
        }
    }

    public static void RecordPurgeProgress(PlayerInstance player, NtfSyncPlayer sync, uint section,
        uint previousStars, uint currentStars, bool cleared)
    {
        if (cleared)
        {
            OfflineCalendarEvents.RecordReturnEvent(player, sync, 100, section, 1);
            foreach (var id in EventTasks.GetValueOrDefault(100u, []))
            {
                if (Catalog[id].Parameters.Length == 0)
                    SetProgress(player, sync, id, Catalog[id].Target);
            }
        }

        const uint objectiveMask = 0x1ff;
        var newObjectives = (uint)BitOperations.PopCount(currentStars & ~previousStars & objectiveMask);
        if (newObjectives == 0)
            return;

        OfflineAchievements.Record(player, sync, 113, section, newObjectives);
        OfflineCalendarEvents.RecordReturnEvent(player, sync, 113, section, newObjectives);
        foreach (var id in EventTasks.GetValueOrDefault(113u, []))
        {
            var quest = Catalog[id];
            var requestedSection = quest.Parameters.FirstOrDefault(3u);
            if (requestedSection == 3 || requestedSection == section)
                IncrementProgress(player, sync, id, quest, newObjectives);
        }
    }

    internal static bool RecordHouseProgress(PlayerInstance player, NtfSyncPlayer? sync,
        ReadOnlySpan<uint> residentLevels, uint houseLevel)
    {
        // These tasks measure the highest state reached. Moving a resident between rooms adds no progress.
        var tasks = new OfflineAchievements(player, sync);
        var levels = residentLevels.ToArray();
        var changed = tasks.Update(123, _ => (uint)levels.Length);
        changed |= tasks.Update(124, _ => houseLevel);
        changed |= tasks.Update(121, row => (uint)levels.Count(level => level >= row.Keys.FirstOrDefault()));
        foreach (var id in EventTasks.GetValueOrDefault(123u, []))
            changed |= SetProgress(player, sync, id, Math.Min((uint)residentLevels.Length, Catalog[id].Target));
        foreach (var id in EventTasks.GetValueOrDefault(124u, []))
            changed |= SetProgress(player, sync, id, Math.Min(houseLevel, Catalog[id].Target));
        foreach (var id in EventTasks.GetValueOrDefault(121u, []))
        {
            var quest = Catalog[id];
            if (quest.Parameters is not [var required])
                continue;
            uint count = 0;
            foreach (var level in residentLevels)
                if (level >= required) count++;
            changed |= SetProgress(player, sync, id, Math.Min(count, quest.Target));
        }
        return changed;
    }

    public static bool RecordPlayerLevel(PlayerInstance player, NtfSyncPlayer? sync = null)
    {
        var changed = new OfflineAchievements(player, sync).Update(1, _ => player.Data.Level);
        foreach (var id in EventTasks.GetValueOrDefault(187u, []))
            changed |= SetProgress(player, sync, id, Math.Min(player.Data.Level, Catalog[id].Target));
        return changed;
    }

    public static bool RecordEvent(PlayerInstance player, NtfSyncPlayer sync, uint type, uint key, uint count)
    {
        if (count == 0)
            return false;
        var changed = OfflineDailyAchievements.Record(player, sync, type, key, count);
        if (type != 3) // Ownership is measured from inventory, not from all historical rolls.
            changed |= OfflineAchievements.Record(player, sync, type, key, count);
        foreach (var id in EventTasks.GetValueOrDefault(type, []))
        {
            var quest = Catalog[id];
            if (quest.Parameters.Length > 0 && !quest.Parameters.Contains(key))
                continue;
            changed |= IncrementProgress(player, sync, id, quest, count);
        }
        changed |= OfflineCalendarEvents.RecordReturnEvent(player, sync, type, key, count);
        return changed;
    }

    public static bool RecordPurchasedItem(PlayerInstance player, NtfSyncPlayer? sync, IReadOnlyList<uint> item, uint count)
    {
        if (item.Count < 4)
            return false;

        var changed = false;
        foreach (var id in EventTasks.GetValueOrDefault(78u, []))
        {
            var quest = Catalog[id];
            if (!quest.Parameters.SequenceEqual(item.Take(4)))
                continue;
            changed |= IncrementProgress(player, sync, id, quest, count);
        }
        return changed;
    }

    private static bool IncrementProgress(PlayerInstance player, NtfSyncPlayer? sync, uint id, Quest quest, uint count)
    {
        var daily = OfflineDailyMissions.Contains(id);
        if (daily)
            OfflineDailyMissions.Refresh(player, sync);
        var progress = ReadProgress(player, id) >> 1;
        var next = (uint)Math.Min(quest.Target, (ulong)progress + count);
        if (!SetProgress(player, sync, id, next))
            return false;
        if (daily && next == quest.Target)
            OfflineDailyMissions.RecordCompletion(player, sync, id);
        return true;
    }

    private static bool SetProgress(PlayerInstance player, NtfSyncPlayer? sync, uint id, uint count)
    {
        if ((ReadProgress(player, id) >> 1) >= count)
            return false;
        var attr = RewardGrant.GetOrCreateAttr(player, QuestGroup, id);
        attr.Val = (count << 1) | (attr.Val & 1);
        if (sync != null)
            RewardGrant.SyncAttr(player, sync, attr);
        return true;
    }

    internal static uint ReadProgress(PlayerInstance player, uint id) =>
        player.Data.Attrs.FirstOrDefault(x => x.Gid == QuestGroup && x.Sid == id)?.Val ?? 0;

    private static Dictionary<uint, Quest> Load()
    {
        using var file = File.OpenRead(Path.Combine(OfflineActivityState.ResourceRoot, "achievement", "activity_quest.json"));
        using var data = JsonDocument.Parse(file);
        return data.RootElement.EnumerateArray().ToDictionary(row => row.GetProperty("ID").GetUInt32(), row => new Quest(
            ReadNumber(row, "Type"), Math.Max(1, ReadNumber(row, "CheckValue")), ReadNumber(row, "PreID"),
            row.TryGetProperty("Rewards", out var rewards) && rewards.ValueKind == JsonValueKind.Array
                ? rewards.EnumerateArray().Select(item => item.EnumerateArray().Select(value => value.GetUInt32()).ToArray()).ToArray()
                : [], ReadChapterLevels(row), ReadParameters(row)));
    }

    private static uint[] ReadChapterLevels(JsonElement row)
    {
        if (ReadNumber(row, "Type") != ChapterQuestType || !row.TryGetProperty("Param", out var param) ||
            param.ValueKind != JsonValueKind.Array || param.GetArrayLength() != 2 ||
            param[0].ValueKind != JsonValueKind.Number || param[0].GetUInt32() != 1 ||
            param[1].ValueKind != JsonValueKind.Array)
            return [];

        return param[1].EnumerateArray()
            .Where(level => level.ValueKind == JsonValueKind.Number && level.TryGetUInt32(out _))
            .Select(level => level.GetUInt32()).ToArray();
    }

    private static uint ReadNumber(JsonElement row, string column) =>
        row.TryGetProperty(column, out var value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetUInt32(out var result) ? result : 0;

    private static uint[] ReadParameters(JsonElement row) =>
        row.TryGetProperty("Param", out var param) && param.ValueKind == JsonValueKind.Array
            ? param.EnumerateArray().Where(value => value.ValueKind == JsonValueKind.Number && value.TryGetUInt32(out _))
                .Select(value => value.GetUInt32()).ToArray()
            : [];
}
