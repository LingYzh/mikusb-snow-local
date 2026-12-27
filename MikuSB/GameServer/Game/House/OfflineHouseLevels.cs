using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Reward;

namespace MikuSB.GameServer.Game.House;

internal sealed partial class OfflineHouse
{
    private const uint HouseLevel = 3100;
    private const uint HouseRemainder = 3101;
    private const uint HouseClaim = 3102;
    private const uint LevelMask = 0x7ff;

    public uint AddedFavor { get; private set; }
    public uint PreviousLevel { get; private set; }
    public uint NewLevel { get; private set; }

    private uint Level(uint sid) => Math.Max(1u, Read(sid) & LevelMask);

    public void RestoreWarmth()
    {
        // Reconcile real saved favor once at login. The lobby's 500 unlock marker is not earned XP.
        uint Points(uint sid, Dictionary<uint, uint> costs)
        {
            var level = Level(sid);
            if (level > costs.Count + 1)
                return 0;
            var points = (Read(sid) >> 11) & 0xfffff;
            for (uint i = 1; i < level; i++)
                points += costs.GetValueOrDefault(i);
            return points;
        }

        long favor = 0;
        foreach (var girl in GameData.BedroomGirls)
            favor += Points(girl * 50, GameData.HouseFavorCosts);
        var missing = favor * 1000 - Points(HouseLevel, GameData.HouseLevelCosts) * 10000L - Read(HouseRemainder);
        if (missing > 0)
            AddWarmth((ulong)missing);
        for (uint i = 2; i <= Math.Min(Level(HouseLevel), GameData.HouseLevelCosts.Count + 1); i++)
            ApplyHouseBonus(i);
    }

    public void RecordProgress()
    {
        Span<uint> residents = stackalloc uint[(int)RoomCount];
        var count = 0;
        foreach (var girl in GameData.BedroomGirls)
            if (IsResident(girl))
                residents[count++] = Level(girl * 50);
        Changed |= OfflineActivityQuests.RecordHouseProgress(player, sync, residents[..count], Level(HouseLevel));
    }

    private void ApplyFavorPoints(uint area, uint favor, uint warmth)
    {
        AddedFavor = PreviousLevel = NewLevel = 0;
        if (favor > 0 && GameData.BedroomGirls.Contains(area))
        {
            var sid = area * 50;
            PreviousLevel = Level(sid);
            AddedFavor = AddPoints(sid, favor, GameData.HouseFavorCosts);
            NewLevel = Level(sid);
        }
        // One house point for every ten favor points, plus any direct house points on a gift.
        if (warmth != 0 || AddedFavor != 0)
            AddWarmth(warmth * 10000UL + AddedFavor * 1000UL);
    }

    private void AddWarmth(ulong amount)
    {
        var total = Read(HouseRemainder) + amount;
        AddPoints(HouseLevel, (uint)(total / 10000), GameData.HouseLevelCosts);
        Set(HouseRemainder, (uint)(total % 10000));
    }

    // Low 11 bits hold the level. Bits 11..30 hold points toward the next level.
    private uint AddPoints(uint sid, uint amount, Dictionary<uint, uint> costs)
    {
        var level = Level(sid);
        var favor = sid != HouseLevel;
        if (!costs.ContainsKey(level) && (!favor || costs.Count == 0 || level != costs.Count + 1 && level != 500))
            return 0;
        var packed = Read(sid);
        var points = ((packed >> 11) & 0xfffff) + (ulong)amount;
        while (costs.TryGetValue(level, out var cost) && cost > 0 && points >= cost)
        {
            points -= cost;
            level++;
            if (sid == HouseLevel)
                ApplyHouseBonus(level);
        }
        // Favor keeps accumulating toward return gifts even at the cap or with the level-500 unlock marker.
        var retained = !favor && !costs.ContainsKey(level) ? 0u : (uint)Math.Min(points, 0xfffff);
        Set(sid, (packed & 0x80000000u) | (retained << 11) | level);
        return amount - (uint)Math.Min(amount, points - retained);
    }

    public async Task<uint[][]> ClaimReturnGift(uint girl)
    {
        var sid = girl * 50;
        var costs = GameData.HouseFavorCosts;
        if (sync == null || !GameData.BedroomGirls.Contains(girl) || costs.Count == 0 ||
            Level(sid) != costs.Count + 1 && Level(sid) != 500)
            return [];
        var value = Read(sid);
        var points = (value >> 11) & 0xfffff;
        if (points < 10000)
            return [];
        uint[][] items = [[4, 3, 1, 1, points / 10000]];
        await RewardGrant.GrantManyAsync(player, sync, items);
        Set(sid, (value & 0x800007ff) | ((points % 10000) << 11));
        return items;
    }

    private void ApplyHouseBonus(uint level)
    {
        if (!GameData.HouseLevelRewards.TryGetValue(level, out var row))
            return;
        Raise(3111, 0, row.TalkAddEx);
        Raise(3111, 10, row.FightAddEx);
        Raise(3111, 20, row.DropNum);
        Raise(3123, 0, row.ClipsInSceneExNum);
        Raise(3123, 10, row.SpClipDropPercentEx);

        void Raise(uint sid, int shift, uint? value)
        {
            var old = Read(sid);
            if (value is > 0 and <= 1023 && value > ((old >> shift) & 1023))
                Set(sid, (old & ~(1023u << shift)) | (value.Value << shift));
        }
    }

    public Task<uint[][]> ClaimStory(uint girl, uint index)
    {
        if (index is 0 or > 30 || !GameData.HouseStories.TryGetValue((girl, index), out var row) ||
            Level(girl * 50) < row.Level)
            return Task.FromResult<uint[][]>([]);
        return Claim(girl * 50 + 2, index, row.TbAward);
    }

    public Task<uint[][]> ClaimLevel(uint level)
    {
        if (level > Level(HouseLevel) || !GameData.HouseLevelRewards.TryGetValue(level, out var row))
            return Task.FromResult<uint[][]>([]);
        return Claim(HouseClaim + level / 30, level % 30, row.Item);
    }

    private async Task<uint[][]> Claim(uint sid, uint bit, uint[][] awards)
    {
        var mask = 1u << (int)bit;
        if (sync == null || (Read(sid) & mask) != 0 || awards.Length == 0)
            return [];
        await RewardGrant.GrantManyAsync(player, sync, awards);
        Set(sid, Read(sid) | mask);
        return awards;
    }
}
