using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS;

namespace MikuSB.GameServer.Game.House;

internal sealed partial class HouseStoryProgress
{
    private static JsonObject? WishRule(uint id) => LocalTables.Rows("dlc/starwish/main")
        .FirstOrDefault(row => LocalTables.Value(row, "ID") == id);

    private bool MeetsWishCondition(uint id)
    {
        // The default offline base is fully unlocked. Only progressive houses opt in
        // to the original account-level requirement on the first story visit.
        if (!player.Data.Attrs.Any(a => a.Gid == 10012 && a.Sid == 7 && a.Val == 1)) return true;
        if (WishRule(id)?["Condition"] is not JsonArray { Count: > 0 } choices) return true;
        return choices.OfType<JsonArray>().Any(group => group.Count > 0 &&
            group.All(entry => LocalTables.Numbers(entry) is [1, var level] && player.Data.Level >= level));
    }

    public JsonObject? DrawWish(uint times)
    {
        if (times is 0 or > 5 || Period is not { } period ||
            LocalTables.Numbers(WishRule(period.ID)?["CashID"]) is not [var cash, var unit] ||
            cash == 0 || unit == 0) return null;

        // The client sends up to five, even when fewer pieces remain. Only debit pieces
        // actually unlocked. The published table has no weights or duplicate conversion.
        var available = GameData.StarWishPieces.Keys.Where(id => id is > 0 and < 300 && !HasBit(80, id)).ToArray();
        var count = Math.Min(times, (uint)available.Length);
        if (count == 0 || (ulong)unit * count > uint.MaxValue ||
            !RewardGrant.TryConsumeCash(player, sync, cash, unit * count)) return null;
        Random.Shared.Shuffle(available);
        var result = new JsonArray();
        foreach (var id in available.Take((int)count))
        {
            var slot = 80 + id / 30;
            Set(slot, Read(slot) | (1u << (int)(id % 30)));
            result.Add(id);
        }
        return new JsonObject { ["tbJigsaw"] = result };
    }

    public async Task<JsonObject?> SkipWish(uint id)
    {
        if (Period is not { } period || !Available(id) || period.StoryQuest.FirstOrDefault(Available) != id ||
            WishRule(period.ID) is not { } rule || LocalTables.Value(rule, "UnLockPresence") != 1 ||
            GameData.StarWishQuests[id].CheckValue is not (> 0 and <= 30)) return null;
        var price = LocalTables.Value(rule, "Presence");
        if (price == 0 || player.Data.Vigor < price) return null;
        var reply = await FinishCurrentWish(id);
        if (reply != null)
        {
            player.SpendVigor(price, sync);
            reply["bAuto"] = true;
            OfflineActivityQuests.RecordEvent(player, sync, 4, 4, price);
        }
        return reply;
    }

    // Local daily progression is available only when the original paid shortcut is disabled.
    internal uint NextLocalWish()
    {
        if (group != Wish || Period is not { } period || WishRule(period.ID)?["UnLockPresence"] is not JsonValue flag ||
            !flag.TryGetValue<uint>(out var enabled) || enabled != 0) return 0;
        var id = period.StoryQuest.FirstOrDefault(Available);
        return id != 0 && GameData.StarWishQuests[id].CheckValue is > 0 and <= 30 ? id : 0;
    }

    internal async Task<bool> AdvanceLocalWish(uint id) =>
        id != 0 && id == NextLocalWish() && await FinishCurrentWish(id) != null;

    private Task<JsonObject?> FinishCurrentWish(uint id)
    {
        var goal = GameData.StarWishQuests[id].CheckValue;
        if (goal > 1) Set(ProgressSlot(id) + 2, ((1u << (int)goal) - 1) << 1);
        return Advance(id, false);
    }

    public bool RecordWishShareClick()
    {
        // uw_share_btn sends this on the StarWish button click before taking a local
        // screenshot. It is not an acknowledgement from a social network.
        const uint quest = 23001;
        if (Period is not { } period || !period.RepeatQuest.Contains(quest) ||
            OfflineActivityQuests.QuestType(quest) != 387) return false;
        OfflineDailyMissions.Refresh(player, sync);
        return OfflineActivityQuests.Complete(player, sync, quest);
    }
}
