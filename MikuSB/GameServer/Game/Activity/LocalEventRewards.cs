using System.Text.Json;
using System.Text.Json.Serialization;
using MikuSB.Data;
using MikuSB.GameServer.Game.Festival;
using MikuSB.GameServer.Game.House;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Activity;

// The launcher takes PlayerActions and checks the live session before calling these methods.
// Never infer payment, third-party identity or a reservation from an offline action.
public static partial class LocalEventRewards
{
    internal const uint Slot = 515;

    private sealed class Ledger
    {
        [JsonRequired] public bool Welcomed { get; set; }
        [JsonRequired] public uint WishDay { get; set; }
        [JsonRequired] public Dictionary<uint, Gap> Signs { get; set; } = [];
    }

    private static Ledger? ReadLedger(PlayerInstance player)
    {
        try
        {
            var ledger = OfflineState.ReadLedger<Ledger>(player, Slot);
            return ledger.Signs == null ? null : ledger;
        }
        catch (JsonException) { return null; }
    }

    private sealed record Offer(uint Id, string Label, string Detail, string Key,
        Func<NtfSyncPlayer, Task<string?>>? Apply = null);

    public static IEnumerable<(uint Id, string Label, string Detail, string Key)> Options(
        PlayerInstance player, string action, DateTimeOffset now) =>
        Offers(player, action, now).Select(o => (o.Id, o.Label, o.Detail, o.Key));

    public static async Task<string> Claim(PlayerInstance player, NtfSyncPlayer sync,
        string action, uint id, string key, DateTimeOffset now)
    {
        var offer = Offers(player, action, now, id).FirstOrDefault(o => o.Id == id);
        if (offer == null || offer.Key != key) return "活动进度已变化，请刷新后再试。";
        if (offer.Apply == null) return offer.Detail;
        var staged = new NtfSyncPlayer();
        var result = await offer.Apply(staged);
        if (result == null) return "未能保存本次活动进度，未发放奖励，请重试。";
        sync.MergeFrom(staged);
        return result;
    }

    private static IEnumerable<Offer> Offers(PlayerInstance player, string action, DateTimeOffset now, uint? selected = null)
    {
        var day = OfflineActivityState.SignDay(now.ToUnixTimeSeconds());
        if (action == "board") return Board(player, day);
        if (ReadLedger(player) is not { } ledger) return [];
        return action switch
        {
            "resign" => Signs(player, ledger, day, selected),
            "wish" => Wish(player, ledger, day),
            "welcome" => Welcome(player, ledger, day, now.ToUnixTimeSeconds()),
            _ => []
        };
    }

    private static uint Read(PlayerInstance player, uint group, uint sid) =>
        player.Data.Attrs.FirstOrDefault(a => a.Gid == group && a.Sid == sid)?.Val ?? 0;

    // Called only after a successful, receipt-checked solo training settlement. Do not
    // broadcast event 52 to co-op achievements, paid passes or mode-specific objectives.
    internal static void RecordTraining(PlayerInstance player, NtfSyncPlayer sync)
    {
        ReadOnlySpan<uint> activities = [26, OfflineDailyMissions.ActivityId];
        foreach (var id in activities)
        {
            if (!OfflineActivityState.IsPublished(id) || !GameData.ActivityData.TryGetValue(id, out var activity) ||
                activity.Class is not ("activity_quest_return" or "daily_mission")) continue;
            foreach (var quest in OfflineActivityQuests.GetQuestIds(activity))
                if (OfflineActivityQuests.QuestType(quest) == 52 && OfflineActivityQuests.Parameters(quest).Length == 0)
                    OfflineActivityQuests.RecordGameResult(player, sync, quest, 1, add: true);
        }
        OfflineCalendarEvents.RecordReturnEvent(player, sync, 52, 0, 1);
    }

    private static IEnumerable<Offer> Welcome(PlayerInstance player, Ledger ledger, uint day, long now)
    {
        const uint id = 1;
        if (!OfflineActivityState.IsPublished(id) || !OfflineSignRewards.Activities.TryGetValue(id, out var shortSign) ||
            shortSign || OfflineSignRewards.Get(id, 1, false) is not [[4, 3, 1, 1, > 0 and <= 2000 and var amount]] ||
            RewardGrant.CashId(GameResourceTemplateId.FromGdpl(4, 3, 1, 1)) != 3) yield break;
        long visit;
        try { visit = OfflineState.Read<Dictionary<string, long>>(player, 511).GetValueOrDefault("checkedAt"); }
        catch (JsonException) { yield break; }
        var last = Read(player, 10009, id);
        var reason = ledger.Welcomed ? "本地欢迎礼已领取" :
            Read(player, 110, 1) != 0 ? "存档已有预约领取记录" :
            visit <= 0 || visit > now ? "请先在游戏大厅开放邮件" :
            last == 0 || last > day || Read(player, 50, 13) == 0 ? "请先完成一次每日签到" :
            Read(player, 1, 7) > uint.MaxValue - amount ? "通用银余额空间不足" : null;
        var detail = $"{reason ?? "可领取"} · 通用银 ×{amount}，每个存档限一次，非官方预约奖励";
        yield return new(id, "本地欢迎礼", detail, $"welcome_{day}_{amount}_{(reason == null ? 1 : 0)}",
            reason != null ? null : async sync =>
            {
                ledger.Welcomed = true;
                return await Grant(player, sync, ledger, id, day, [[4, 3, 1, 1, amount]])
                    ? $"已领取本地欢迎礼，通用银 +{amount}。" : null;
            });
    }

    private static IEnumerable<Offer> Wish(PlayerInstance player, Ledger ledger, uint day)
    {
        var periodId = Read(player, HouseStoryProgress.Wish, 1);
        if (!GameData.StarWishPeriods.TryGetValue(periodId, out var period)) yield break;
        var story = new HouseStoryProgress(player, new(), HouseStoryProgress.Wish);
        var id = story.NextLocalWish();
        if (id == 0) yield break;
        var complete = Read(player, 10009, OfflineDailyMissions.ActivityId) == day &&
            period.RepeatQuest.Any(q => OfflineActivityQuests.IsFinished(player, q));
        var reason = ledger.WishDay >= day ? "今日已推进" : !complete ? "请先完成任意一项今日星愿日常" : null;
        yield return new(id, $"星愿剧情 {id}", $"{reason ?? "可推进"} · 每天一次，不扣感知，剧情奖励仍在游戏内领取",
            $"wish_{day}_{periodId}_{id}_{(reason == null ? 1 : 0)}", reason != null ? null : async sync =>
            {
                ledger.WishDay = day;
                return await CommitWish(player, sync, id, ledger)
                    ? $"已推进星愿剧情 {id}，未消耗感知。请在游戏内领取剧情奖励。" : null;
            });
    }

    private static IEnumerable<Offer> Board(PlayerInstance player, uint day)
    {
        var act = Read(player, 12, 0);
        if (BoardMissions.LocalBatch(player, act) is not { } batch) yield break;
        var name = act == 3 ? "恋爱大富翁" : $"大富翁第 {act} 期";
        var ready = batch.Ids.Length;
        yield return new(act, name, $"可领 {ready} 项 · 与游戏内 DLC 任务共用领取记录",
            $"board_{day}_{act}_{batch.Mask}", ready == 0 ? null : async sync =>
                await CommitBoard(player, sync, batch.Ids) ? $"{name}已领取 {ready} 项任务奖励。" : null);
    }
}
