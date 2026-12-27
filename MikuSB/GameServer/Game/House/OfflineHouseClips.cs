using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using MikuSB.Util;

namespace MikuSB.GameServer.Game.House;

internal sealed partial class OfflineHouse
{
    private const uint ClipStart = 3030;
    private const uint ClipLimit = 200;
    private const uint DropLimit = 28;
    private const uint MapState = 3061;
    private const uint MapId = 3062;
    private const uint MapsLeft = 3063;
    private const uint WeeklyGifts = 3066;
    private const uint Redraws = 3168;
    private const uint Sent = 3171;
    private const uint SentClaims = 3172;
    private const uint FromScene = 0x7fff;
    private const uint FriendReceipt = 14;
    private const uint Collected = 1u << 31;

    private uint Owned(uint clip)
    {
        var packed = Read(ClipStart + clip);
        return (packed & FromScene) + (packed >> 15);
    }

    private uint TotalClips()
    {
        uint count = 0;
        foreach (var id in GameData.HouseClipTypes.Keys)
            count += Owned(id);
        return count;
    }

    private void SpendClips(uint clip, uint count)
    {
        // Consume non-transferable pieces first.
        var packed = Read(ClipStart + clip);
        var received = Math.Min(packed >> 15, count);
        Set(ClipStart + clip, packed - (received << 15) - (count - received));
    }

    public uint ExchangeClips(IReadOnlyList<(uint Id, uint Count)> selected)
    {
        const uint output = 9, cost = 5;
        if (selected.Count == 0 || selected.Count > GameData.HouseClipTypes.Count ||
            !GameData.HouseClipTypes.ContainsKey(output))
            return 0;
        var seen = new HashSet<uint>();
        uint total = 0;
        foreach (var (id, count) in selected)
        {
            if (count is 0 or > ClipLimit || !seen.Add(id) || id == output ||
                GameData.HouseClipTypes.GetValueOrDefault(id)?.CanGC != 1 ||
                (ulong)Reserved(id) + count > Owned(id))
                return 0;
            total += count;
        }
        var give = total / cost;
        if (give == 0)
            return 0;
        var remaining = give * cost;
        foreach (var (id, count) in selected)
        {
            var take = Math.Min(remaining, count);
            SpendClips(id, take);
            remaining -= take;
            if (remaining == 0)
                break;
        }
        Set(ClipStart + output, Read(ClipStart + output) + (give << 15));
        return give;
    }

    public void RefreshPuzzle(uint day)
    {
        if (GameData.HousePuzzleMaps.Count == 0 || GameData.HouseClipTypes.Count == 0)
            return;

        var week = (day + 3) / 7; // The sign-day epoch is Thursday. A week starts Monday at 04:00 UTC+8.
        var period = week * 3 + Math.Min(2u, (day + 3) % 7 / 2);
        var previous = RewardGrant.GetOrCreateAttr(player, CalendarGroup, 20117);
        if (previous.Val >= day)
            return;
        var first = previous.Val == 0 && Read(3029) == 0 && Read(MapId) == 0 && TotalClips() == 0;
        var oldWeek = (previous.Val + 3) / 7;
        var oldPeriod = oldWeek * 3 + Math.Min(2u, (previous.Val + 3) % 7 / 2);
        if (first)
        {
            foreach (var clip in GameData.HouseClipTypes.Values)
                Set(ClipStart + clip.ClipId, clip.DefaultNum ?? 0);
            Set(3029, 1);
        }
        if (oldWeek != week)
        {
            Set(WeeklyGifts, 10);
            Set(Redraws, 2);
            Set(3173, 0);
            Set(3170, 0);
            Set(Sent, 0);
            Set(SentClaims, 0);
            if (previous.Val != 0 || Read(MapId) == 0)
            {
                Set(MapsLeft, 1);
                StartMap(first && GameData.HousePuzzleMaps.ContainsKey(17) ? 17u : NextMap());
            }
        }
        if (period > oldPeriod)
        {
            var existing = new HashSet<uint>();
            for (uint i = 1; i <= DropLimit; i++)
                if (Read(3000 + i) != 0) existing.Add(Read(3000 + i));
            var available = GameData.HouseDropPositions.Where(id => !existing.Contains(id)).ToArray();
            Random.Shared.Shuffle(available);
            var capacity = Math.Min(DropLimit, Math.Max(15u, Read(3123) & 1023));
            // A returning resident can miss more than one scheduled drop. First visits get one batch.
            var batches = previous.Val == 0 ? 1u : Math.Min(period - oldPeriod, capacity);
            var perBatch = Math.Max(5u, (Read(3111) >> 20) & 1023);
            var count = Math.Min(perBatch * batches, (uint)available.Length);
            for (uint i = 1, n = 0; i <= capacity && n < count; i++)
                if (Read(3000 + i) == 0) Set(3000 + i, available[n++]);
        }
        Set(3166, 0);
        previous.Val = day;
        Changed = true;
    }

    private uint RollClip(bool wish)
    {
        var special = (Read(3123) >> 10) & 1023;
        int Weight(HouseClipExcel clip) => wish
            ? (clip.CanGetFromSendWish == 1 ? (int)(clip.SendWishDropWeight ?? 0) : 0)
            : (clip.CanGetByDrop == 1 ? (int)(clip.DropWeight ?? 0) : 0);
        var pieces = GameData.HouseClipTypes.Values;
        if (!wish && special > 0 && Random.Shared.Next(100) < special)
            return pieces.FirstOrDefault(c => c.IsSp == 1 && Weight(c) > 0)?.ClipId ?? 0;
        var total = pieces.Sum(Weight);
        if (total == 0) return 0;
        var roll = Random.Shared.Next(total);
        foreach (var piece in pieces)
            if ((roll -= Weight(piece)) < 0) return piece.ClipId;
        return 0;
    }

    public List<(uint Position, uint Clip)> CollectClips(IEnumerable<uint> positions)
    {
        var result = new List<(uint, uint)>();
        if (sync == null)
            return result;
        var owned = TotalClips();
        var requested = positions.ToHashSet();
        for (uint i = 1; i <= DropLimit && owned < ClipLimit; i++)
        {
            var position = Read(3000 + i);
            if (position == 0 || !requested.Remove(position) || !GameData.HouseDropPositions.Contains(position))
                continue;
            var clip = RollClip(false);
            if (clip == 0)
                break;
            Set(3000 + i, 0);
            Set(ClipStart + clip, Read(ClipStart + clip) + 1);
            result.Add((position, clip));
            owned++;
        }
        if (result.Count > 0)
            OfflineActivityQuests.RecordEvent(player, sync, 117, 0, (uint)result.Count);
        return result;
    }

    private (bool Sent, bool Rewarded, uint Bonus) SendToServerFriend(uint clip, uint today)
    {
        if (sync == null) return default;
        var packed = Read(ClipStart + clip);
        if ((packed & FromScene) == 0 || Owned(clip) <= Reserved(clip))
            return default;

        Set(ClipStart + clip, packed - 1);
        Set(Sent, Read(Sent) + 1);
        OfflineActivityQuests.RecordEvent(player, sync, 119, 0, 1);
        if (Read(WeeklyGifts) == 0)
            return (true, false, 0);
        Set(WeeklyGifts, Read(WeeklyGifts) - 1);
        RewardGrant.GrantCash(player, sync, 3, 1000);
        uint bonus = 0;
        // The local friend uses the client's default wish, piece 1.
        if (clip == 1 && Read(3170) < 5 && (bonus = RollClip(true)) != 0)
        {
            Set(3170, Read(3170) + 1);
            Set(ClipStart + bonus, Read(ClipStart + bonus) + (1u << 15));
        }
        else if (Read(3166) == 1 && Read(3170) < 5)
        {
            // A local friend can reciprocate today's explicit wish once, using the same weekly
            // allowance as the immediate wish bonus. A single send never earns both.
            var day = today;
            var wanted = Read(3167) + 1;
            var receipt = RewardGrant.GetOrCreateAttr(player, GameReceipts, FriendReceipt);
            if (((receipt.Val & ~Collected) >> 5) < day && wanted is >= 1 and <= 7 &&
                GameData.HouseClipTypes.GetValueOrDefault(wanted)?.CanGetFromSendWish == 1)
            {
                receipt.Val = (day << 5) | wanted;
                Set(3170, Read(3170) + 1);
                sync.Pieces.Add(FriendPiece(receipt.Val));
            }
        }
        return (true, true, bonus);
    }

    public bool SetWish(uint id)
    {
        if (Read(3166) != 0 || !GameData.HouseClipTypes.TryGetValue(id, out var clip) || clip.CanGetFromSendWish != 1)
            return false;
        Set(3166, 1);
        Set(3167, id - 1); // The client adds one to the stored wish when displaying it.
        return true;
    }

    internal static FriendPieces? PendingPiece(PlayerInstance owner, uint day)
    {
        var index = owner.Data.Attrs.FirstOrDefault(a => a.Gid == GameReceipts && a.Sid == FriendReceipt)?.Val ?? 0;
        var clip = index & 31;
        if (index >> 5 != day || clip is < 1 or > 7 || !HasServerFriend(owner) ||
            GameData.HouseClipTypes.GetValueOrDefault(clip)?.CanGetFromSendWish != 1)
            return null;
        return FriendPiece(index);
    }

    private static FriendPieces FriendPiece(uint index) => new()
    {
        Index = index, Shape = index & 31, Pid = (ulong)ConfigManager.Config.ServerOption.ServerProfile.Uid,
        Expr = ((index >> 5) + 1) * 86400 - 4 * 3600
    };

    private uint ReceiveServerClip(IEnumerable<uint> indices, uint today)
    {
        if (sync == null || PendingPiece(player, today) is not { } piece ||
            !indices.Contains((uint)piece.Index) || TotalClips() >= ClipLimit)
            return 0;
        Set(ClipStart + piece.Shape, Read(ClipStart + piece.Shape) + (1u << 15));
        RewardGrant.GetOrCreateAttr(player, GameReceipts, FriendReceipt).Val |= Collected;
        piece.Deleted = true;
        sync.Pieces.Add(piece);
        return piece.Shape;
    }

    public uint ClaimSentClips(uint index)
    {
        if (index is 0 or > 30 || !GameData.HouseSendClipRewards.TryGetValue(index, out var row) ||
            Read(Sent) < row.NeedSendCount || TotalClips() >= ClipLimit ||
            !GameData.HouseClipTypes.ContainsKey(row.ClipId))
            return 0;
        var flag = 1u << (int)index;
        if ((Read(SentClaims) & flag) != 0)
            return 0;
        Set(SentClaims, Read(SentClaims) | flag);
        Set(ClipStart + row.ClipId, Read(ClipStart + row.ClipId) + (1u << 15));
        return row.ClipId;
    }
}
