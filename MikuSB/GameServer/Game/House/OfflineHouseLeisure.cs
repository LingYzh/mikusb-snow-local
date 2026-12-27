using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using System.Runtime.CompilerServices;

namespace MikuSB.GameServer.Game.House;

internal sealed partial class OfflineHouse
{
    private const uint MassageLevel = 10001;
    private const uint WaterGunLevel = 15011;
    private const uint GameReceipts = 10012;
    private const uint WaterRetrySeconds = 5;
    private enum WaterStatus { Pending, Replayed, Confirmed }
    private sealed record WaterRetry(uint Signature, uint ResumedAt, WaterStatus Status);
    private static readonly ConditionalWeakTable<PlayerInstance, WaterRetry> WaterRetries = new();

    // HouseHotSpring.lua sends its cached result one second after a successful reconnect.
    // The detached session can outlive the five-second normal retry window.
    internal static void MarkWaterGunReconnect(PlayerInstance owner, uint? resumedAt = null)
    {
        var now = resumedAt ?? (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var signature = owner.Data.Attrs.FirstOrDefault(a => a.Gid == GameReceipts && a.Sid == 5)?.Val ?? 0;
        var time = owner.Data.Attrs.FirstOrDefault(a => a.Gid == GameReceipts && a.Sid == 6)?.Val ?? 0;
        if (WaterRetries.TryGetValue(owner, out var previous) && previous.Signature == signature &&
            previous.Status == WaterStatus.Confirmed) return;
        if (signature != 0 && now >= time && now - time <= LocalReconnect.SessionRegistry.LifetimeMs / 1000 + WaterRetrySeconds)
            WaterRetries.AddOrUpdate(owner, new WaterRetry(signature, now, WaterStatus.Pending));
        else
            WaterRetries.Remove(owner);
    }

    internal static void AcknowledgeWaterGun(PlayerInstance owner, uint rounds)
    {
        // A choice made on the result screen proves the client already handled the reply.
        var signature = owner.Data.Attrs.FirstOrDefault(a => a.Gid == GameReceipts && a.Sid == 5)?.Val ?? 0;
        if (signature != 0 && (signature >> 16) == rounds)
            WaterRetries.AddOrUpdate(owner, new WaterRetry(signature, 0, WaterStatus.Confirmed));
    }

    private bool IsWaterRetry(uint signature, uint now, uint settledAt)
    {
        // The client schedules a single resend after ReconnectSuccess. Loading a map may
        // delay that timer. Allow one delayed receipt, then only absorb its immediate repeats.
        if (WaterRetries.TryGetValue(player, out var retry) && retry.Signature == signature && now >= retry.ResumedAt)
        {
            var elapsed = now - retry.ResumedAt;
            if (retry.Status == WaterStatus.Pending && elapsed < LocalReconnect.SessionRegistry.LifetimeMs / 1000)
            {
                WaterRetries.AddOrUpdate(player, new WaterRetry(signature, now, WaterStatus.Replayed));
                return true;
            }
            if (retry.Status == WaterStatus.Replayed && elapsed < WaterRetrySeconds) return true;
        }
        return Math.Abs((long)now - settledAt) < WaterRetrySeconds;
    }

    internal readonly record struct MassageResult(uint Time, uint Evaluation, bool Unlocked);

    public MassageResult? FinishMassage(uint girl, uint difficulty, uint played, uint stars, uint score,
        bool success, uint now)
    {
        var start = 11000 + girl * 50;
        if (sync == null || !GameData.MassageGirls.ContainsKey(girl) ||
            !GameData.MassageDifficulties.TryGetValue(difficulty, out var config) ||
            difficulty > Math.Max(1u, Read(start + 39)) || played >= 0x0fff_ffff)
            return null;
        if (success && (score > 100 || stars == 0 || stars > config.AddExp.Length ||
            GameData.MassageScores.GetValueOrDefault(stars) is not [var from, var to] || score < from || score >= to))
            return null;
        if (!success && (stars != 0 || score != 0))
            return null;

        var record = start + 24 + difficulty;
        var old = Read(record);
        var next = Read(start + 23) % 10;
        if (played + 1 == old >> 3)
        {
            // Reconnect repeats the previous count. Return the same result without adding experience.
            if (!success)
                return new MassageResult(0, 0, false);
            var last = start + 1 + ((next + 9) % 10) * 2;
            var info = Read(last + 1);
            return (info & 0xfffff) == (stars | (difficulty << 10))
                ? new MassageResult(Read(last), info >> 20, false) : null;
        }
        if (played != old >> 3)
            return null;
        Set(record, ((played + 1) << 3) | Math.Max(stars, old & 7));
        if (!success)
            return new MassageResult(0, 0, false);

        var evaluation = (uint)Random.Shared.Next(1, 6);
        var slot = start + 1 + next * 2;
        Set(slot, now);
        Set(slot + 1, stars | (difficulty << 10) | (evaluation << 20));
        Set(start + 23, (next + 1) % 10);
        Set(start + 31 + difficulty, Read(start + 31 + difficulty) + stars);
        var unlocked = stars >= config.UnLockStar && GameData.MassageDifficulties.ContainsKey(difficulty + 1)
            && Read(start + 39) <= difficulty;
        if (unlocked)
            Set(start + 39, difficulty + 1);
        AddLeisureExperience(MassageLevel, config.AddExp[stars - 1], GameData.MassageLevels);
        OfflineActivityQuests.RecordEvent(player, sync, 335, 1, 1);
        return new MassageResult(now, evaluation, unlocked);
    }

    public bool FinishWaterGun(uint mode, uint girl, uint reason, uint rounds, uint[] wins, uint now)
    {
        if (sync == null || mode is not (1 or 2 or 3) || !GameData.WaterGunGirls.Contains(girl) ||
            reason > 2 || rounds > ushort.MaxValue)
            return false;
        if (reason == 2)
        {
            WaterRetries.Remove(player);
            return true; // Manual exit.
        }
        if (!GameData.WaterGunModes.TryGetValue(mode, out var exp) || exp.Length != 3 ||
            wins.Length != 3 || wins.Any(x => x > 1))
            return false;

        // The endless menu needs two story clears and offers only the cleared girls.
        if (mode == 2 && (Read(15101 + girl * 10) == 0 ||
            !GameData.WaterGunGirls.Any(other => other != girl && Read(15101 + other * 10) != 0)))
            return false;
        // This callback has no run ID. Suppress immediate identical retries, keeping later matches playable.
        var signature = (rounds << 16) | (girl << 8) | (mode << 4) | (reason << 3) |
            (wins[2] << 2) | (wins[1] << 1) | wins[0];
        var previous = RewardGrant.GetOrCreateAttr(player, GameReceipts, 5);
        var time = RewardGrant.GetOrCreateAttr(player, GameReceipts, 6);
        if (previous.Val == signature && IsWaterRetry(signature, now, time.Val))
            return true;
        WaterRetries.Remove(player);
        previous.Val = signature;
        time.Val = now;
        Changed = true;

        if (reason == 0 && mode is 1 or 3)
        {
            Set(15100 + girl * 10 + 1, 1);
            if (girl == 5)
                Set(15019, 1);
        }
        if (mode == 2 && rounds > Read(15016))
            Set(15016, rounds);
        AddLeisureExperience(WaterGunLevel, exp[0] * wins[0] + exp[1] * wins[1] + exp[2] * wins[2], GameData.WaterGunLevels);
        RecordWaterGunAchievements(reason == 1 ? mode : 0, rounds);
        OfflineActivityQuests.RecordEvent(player, sync, 336, 1, 1);
        return true;
    }

    public bool CollectWaterGunItems(IEnumerable<uint> items)
    {
        var ids = items.Distinct().ToArray();
        if (ids.Length == 0 || ids.Any(id => id is 0 or >= 60 || !GameData.WaterGunItems.ContainsKey(id)))
            return false;
        foreach (var id in ids)
        {
            var sid = 15017 + id / 30;
            Set(sid, Read(sid) | (1u << (int)(id % 30)));
        }
        RecordWaterGunAchievements();
        return true;
    }

    private void RecordWaterGunAchievements(uint lostMode = 0, uint rounds = 0)
    {
        var (initial, maximum) = GameData.WaterGunMoney;
        uint Prize(uint wins) => wins == 0 ? 0 :
            (uint)Math.Min(maximum, (ulong)initial << (int)Math.Min(31u, wins - 1));

        uint functional = 0, collectible = 0;
        foreach (var (id, type) in GameData.WaterGunItems)
        {
            if ((Read(15017 + id / 30) & (1u << (int)(id % 30))) == 0)
                continue;
            if (type == 1) functional++;
            if (type == 2) collectible++;
        }
        foreach (var entry in GameData.WaterGunAchievements.Values)
        {
            if (entry.VerifyType != 1)
                continue;
            var key = OfflineActivityQuests.Parameters(entry.ID).FirstOrDefault();
            var progress = entry.AchType switch
            {
                264 when GameData.WaterGunGirls.Contains(key) => Read(15101 + key * 10),
                265 when lostMode > 0 && lostMode == key => 1u,
                267 => Prize(Read(15016)),
                268 when lostMode == 2 => Prize(rounds),
                270 => functional,
                276 => collectible,
                _ => 0u
            };
            Changed |= OfflineActivityQuests.RecordGameResult(player, sync, entry.ID, progress);
        }
    }

    private void AddLeisureExperience(uint sid, uint amount, Dictionary<uint, (uint Exp, uint[][] Awards)> levels)
    {
        if (amount == 0)
            return;
        var level = Math.Max(1u, Read(sid));
        var exp = (ulong)Read(sid + 1) + amount;
        while (levels.TryGetValue(level, out var row) && row.Exp > 0 && exp >= row.Exp && levels.ContainsKey(level + 1))
        {
            exp -= row.Exp;
            level++;
        }
        Set(sid, level);
        if (levels.TryGetValue(level, out var current))
            Set(sid + 1, (uint)Math.Min(exp, current.Exp));
    }

    public Task<uint[][]> ClaimMassageStars(uint girl, uint difficulty)
    {
        var start = 11000 + girl * 50;
        if (!GameData.MassageGirls.TryGetValue(girl, out var row) || difficulty is < 1 or > 3 ||
            (Read(start + 24 + difficulty) & 7) < 5)
            return Task.FromResult<uint[][]>([]);
        var reward = difficulty switch { 1 => row.Reward1, 2 => row.Reward2, _ => row.Reward3 };
        return Claim(start + 38, difficulty, [reward]);
    }

    public async Task<List<uint[]>> ClaimLeisureLevels(bool massage, uint? requested)
    {
        var sid = massage ? MassageLevel : WaterGunLevel;
        var levels = massage ? GameData.MassageLevels : GameData.WaterGunLevels;
        var unlocked = Math.Max(1u, Read(sid));
        var result = new List<uint[]>();
        foreach (var (level, row) in levels)
        {
            if (level > unlocked || (massage && level == 1) || (requested.HasValue && requested != level))
                continue;
            result.AddRange(await Claim(sid + 2 + level / 30, level % 30, row.Awards));
        }
        return result;
    }
}
