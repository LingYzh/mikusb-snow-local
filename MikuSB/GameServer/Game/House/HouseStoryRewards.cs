using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS;

namespace MikuSB.GameServer.Game.House;

internal sealed partial class HouseStoryProgress
{
    private StarWishExcel? Period => GameData.StarWishPeriods.GetValueOrDefault(Read(1));

    public JsonObject OpenWish()
    {
        // Only an explicit visit starts the offline story. Do not switch an existing save's season.
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var period = Read(1) == 0
            ? GameData.StarWishPeriods.Values.Where(p => OfflineActivityState.Timestamp(p.StartTime) <= now)
                .MaxBy(p => p.ID)
            : Period;
        if (period == null || OfflineActivityState.Timestamp(period.StartTime) is not > 0 ||
            Read(1) == 0 && !MeetsWishCondition(period.ID))
            return new JsonObject { ["bOpen"] = false };
        var end = OfflineActivityState.Timestamp(period.EndTime);
        Set(1, period.ID);
        RestoreIslandWish();
        return new JsonObject
        {
            ["bOpen"] = true, ["nID"] = period.ID,
            ["nStartTime"] = OfflineActivityState.Timestamp(period.StartTime),
            ["nEndTime"] = end > now ? end : int.MaxValue
        };
    }

    private bool HasBit(uint start, uint id) => (Read(start + id / 30) & (1u << (int)(id % 30))) != 0;

    public async Task<JsonObject?> ClaimTasks(JsonArray? ids, bool repeat)
    {
        if (Period is not { } period || ids == null)
            return null;
        var claimed = new JsonArray();
        var items = new List<uint[]>();
        var remaining = repeat ? period.RepeatQuestAward.Length - RepeatCount(period) : period.StoryQuest.Length;
        foreach (var id in ids.Select(ScriptRequest.UInt).Distinct())
        {
            if (remaining <= 0)
                break;
            if (repeat)
            {
                if (!period.RepeatQuest.Contains(id) ||
                    await OfflineActivityQuests.ClaimQuest(player, sync, id) is not { } rows)
                    continue;
                items.AddRange(rows);
            }
            else
            {
                var slot = ProgressSlot(id) + 1;
                if (!period.StoryQuest.Contains(id) || !Complete(id) || Read(slot) != 0)
                    continue;
                var awards = GameData.StarWishQuests[id].Award;
                await RewardGrant.GrantManyAsync(player, sync, awards);
                Set(slot, 1);
                items.AddRange(awards);
            }
            claimed.Add(id);
            remaining--;
        }
        return claimed.Count == 0 ? null : new JsonObject
        {
            ["tbID"] = claimed, ["tbAward"] = RewardGrant.ToAwardArray(items)
        };
    }

    private int RepeatCount(StarWishExcel period) => period.RepeatQuest.Count(id =>
        (OfflineActivityQuests.ReadProgress(player, id) & 1) != 0);

    public async Task<JsonObject?> ClaimExtra(uint pos)
    {
        if (Period is not { } period || pos == 0 || pos > period.RepeatQuestAward.Length ||
            pos > RepeatCount(period) || HasBit(4, pos))
            return null;
        var award = period.RepeatQuestAward[pos - 1];
        await RewardGrant.GrantAsync(player, sync, award);
        Set(4, Read(4) | (1u << (int)pos));
        return new JsonObject { ["nPos"] = pos, ["tbAward"] = RewardGrant.ToAwardArray([award]) };
    }

    public async Task<JsonObject?> ClaimPage(uint id)
    {
        if (Period is not { } period || !GameData.StarWishPages.TryGetValue(id, out var page) ||
            HasBit(90, id) || page.Quests.Length == 0 ||
            !page.Quests.All(q => period.StoryQuest.Contains(q) && Complete(q)))
            return null;
        await RewardGrant.GrantManyAsync(player, sync, page.Award);
        var slot = 90 + id / 30;
        Set(slot, Read(slot) | (1u << (int)(id % 30)));
        return new JsonObject { ["nID"] = id, ["tbAward"] = RewardGrant.ToAwardArray(page.Award) };
    }

    public async Task<JsonObject?> ClaimScores()
    {
        if (Period == null)
            return null;
        var points = GameData.StarWishPieces.Where(p => HasBit(80, p.Key)).Sum(p => (long)p.Value);
        var earned = GameData.StarWishScores.Values.Where(a => a.ID > Read(2) && a.Score <= points)
            .OrderBy(a => a.ID).ToArray();
        if (earned.Length == 0)
            return null;
        var items = earned.Select(a => a.Award).ToArray();
        await RewardGrant.GrantManyAsync(player, sync, items);
        Set(2, earned[^1].ID);
        return new JsonObject { ["tbAwardList"] = RewardGrant.ToAwardArray(items) };
    }

    public async Task<JsonObject?> ClaimSouvenir()
    {
        if (Period is not { StoryQuest.Length: > 0, DormGift.Length: 4 } period ||
            !period.StoryQuest.All(Complete))
            return null;
        var gift = period.DormGift;
        var house = new OfflineHouse(player, sync);
        if (OfflineHouse.ResolveGift(gift) is not { } data || house.HasFurniture(data.FurnitureTmpId))
            return null;
        // An interrupted automatic placement may have left the unplaced gift in the bag.
        var template = GameResourceTemplateId.FromGdpl(gift);
        if (!player.InventoryManager.InventoryData.Items.Values.Any(i => i.TemplateId == template && i.ItemCount > 0))
            await RewardGrant.GrantAsync(player, sync, gift);
        return new JsonObject { ["tbAward"] = RewardGrant.ToAwardArray([gift]) };
    }
}
