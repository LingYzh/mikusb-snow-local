using System.Text.Json;
using MikuSB.Data;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.House;

internal sealed partial class OfflineHouse
{
    private const uint ClipInboxSlot = 514;
    private const uint LocalIndexBase = 1u << 29; // Separate from the original sign-day × 32 + shape.
    private sealed record Offer(uint Index, uint Day, int Sender, uint Shape)
    {
        internal FriendPieces ToProto() => new()
        {
            Index = Index, Pid = (uint)Sender, Shape = Shape, Expr = (Day + 1) * 86400 - 4 * 3600
        };
    }

    private sealed class Inbox
    {
        public uint LastIndex { get; set; } = LocalIndexBase;
        public List<Offer> Offers { get; set; } = [];
    }

    internal (int Target, FriendPieces Piece)? Delivery { get; private set; }

    // Another request may have created the first counter between dispatch and acquiring the gate.
    private void RefreshClipCounters()
    {
        foreach (var attr in player.Data.Attrs)
            if (attr.Gid == Group && attr.Sid is >= 3000 and <= 3173) attrs[attr.Sid] = attr;
    }

    private static Inbox ReadInbox(PlayerInstance owner)
    {
        var box = OfflineState.Read<Inbox>(owner, ClipInboxSlot);
        if (box.LastIndex is < LocalIndexBase or > int.MaxValue || box.Offers == null ||
            box.Offers.Count > ClipLimit || box.Offers.Any(o => o == null || o.Index <= LocalIndexBase ||
                o.Index > box.LastIndex || o.Sender <= 0) || box.Offers.DistinctBy(o => o.Index).Count() != box.Offers.Count)
            throw new JsonException("Invalid puzzle inbox.");
        return box;
    }

    private static bool HasServerFriend(PlayerInstance owner)
    {
        try
        {
            lock (LocalFriends.Gate)
                return LocalFriends.ServerContact(LocalFriends.ServerId) &&
                    LocalFriends.ContactIds(owner, LocalFriends.Book(owner)).Contains(LocalFriends.ServerId);
        }
        catch (JsonException) { return false; }
    }

    private static List<Offer> Visible(PlayerInstance owner, Inbox box, uint day)
    {
        if (box.Offers.Count == 0) return [];
        var friends = LocalFriends.ContactIds(owner, LocalFriends.Book(owner)).ToHashSet();
        return box.Offers.Where(o => o.Day == day && friends.Contains(o.Sender) && !LocalFriends.ServerContact(o.Sender) &&
            GameData.HouseClipTypes.ContainsKey(o.Shape)).ToList();
    }

    internal static FriendPieces[] PendingLocalPieces(PlayerInstance owner, uint day)
    {
        try
        {
            lock (LocalFriends.Gate)
                return Visible(owner, ReadInbox(owner), day).Select(o => o.ToProto()).ToArray();
        }
        catch (JsonException) { return []; }
    }

    public (bool Sent, bool Rewarded, uint Bonus) SendClip(uint friend, uint clip, uint? today = null)
    {
        Delivery = null;
        if (sync == null || friend is 0 or > int.MaxValue || friend == player.Uid ||
            !GameData.HouseClipTypes.ContainsKey(clip)) return default;
        try
        {
            lock (LocalFriends.Gate)
            {
                var id = (int)friend;
                var day = today ?? OfflineActivityState.SignDayNow();
                if (!LocalFriends.ContactIds(player, LocalFriends.Book(player)).Contains(id)) return default;
                RefreshClipCounters();
                if (LocalFriends.ServerContact(id)) return SendToServerFriend(clip, day);
                var packed = Read(ClipStart + clip);
                if ((packed & FromScene) == 0 || Owned(clip) <= Reserved(clip) || Read(Sent) == uint.MaxValue ||
                    !ReferenceEquals(LocalFriends.Existing(player.Uid)?.Data, player.Data) ||
                    LocalFriends.Existing(id) is not { } peer) return default;

                var box = ReadInbox(peer);
                box.Offers.RemoveAll(o => o.Day < day);
                if (box.Offers.Count >= ClipLimit || box.LastIndex >= int.MaxValue) return default;
                var offer = new Offer(++box.LastIndex, day, player.Uid, clip);
                box.Offers.Add(offer);
                var changes = new Dictionary<(uint Group, uint Sid), uint>
                {
                    [(Group, ClipStart + clip)] = packed - 1,
                    [(Group, Sent)] = Read(Sent) + 1
                };
                var rewarded = Read(WeeklyGifts) != 0;
                uint bonus = 0;
                if (rewarded)
                {
                    changes[(Group, WeeklyGifts)] = Read(WeeklyGifts) - 1;
                    var cash = player.Data.Attrs.FirstOrDefault(a => a.Gid == RewardGrant.CashGroupId && a.Sid == 7)?.Val ?? 0;
                    changes[(RewardGrant.CashGroupId, 7)] = cash + Math.Min(1000u, uint.MaxValue - cash);
                    var wish = peer.Data.Attrs.FirstOrDefault(a => a.Gid == Group && a.Sid == 3167)?.Val ?? 0;
                    if (wish == clip - 1 && Read(3170) < 5 && (bonus = RollClip(true)) != 0)
                    {
                        changes[(Group, 3170)] = Read(3170) + 1;
                        changes[(Group, ClipStart + bonus)] = (bonus == clip ? packed - 1 : Read(ClipStart + bonus)) + (1u << 15);
                    }
                }
                if (!CommitClips(changes, ReadInbox(player), peer, box)) return default;
                Delivery = (id, offer.ToProto());
                OfflineActivityQuests.RecordEvent(player, sync, 119, 0, 1);
                return (true, rewarded, bonus);
            }
        }
        catch (JsonException) { return default; }
    }

    public uint ReceiveClip(IEnumerable<uint> indices, uint today) => ReceiveClips(indices, today).FirstOrDefault();

    public List<uint> ReceiveClips(IEnumerable<uint> indices, uint day)
    {
        if (sync == null) return [];
        var requested = indices.Distinct().Take((int)ClipLimit + 1).ToArray();
        if (requested.Length == 0) return [];
        try
        {
            lock (LocalFriends.Gate)
            {
                var result = new List<uint>();
                RefreshClipCounters();
                if (requested.Any(i => i > LocalIndexBase))
                {
                    if (!ReferenceEquals(LocalFriends.Existing(player.Uid)?.Data, player.Data)) return [];
                    var box = ReadInbox(player);
                    var offers = Visible(player, box, day).ToDictionary(o => o.Index);
                    var capacity = ClipLimit - Math.Min(ClipLimit, TotalClips());
                    var accepted = new List<Offer>();
                    var changes = new Dictionary<(uint Group, uint Sid), uint>();
                    foreach (var index in requested)
                    {
                        if (accepted.Count >= capacity) break;
                        if (!offers.TryGetValue(index, out var offer)) continue;
                        var sid = ClipStart + offer.Shape;
                        changes[(Group, sid)] = changes.GetValueOrDefault((Group, sid), Read(sid)) + (1u << 15);
                        accepted.Add(offer);
                    }
                    if (accepted.Count > 0)
                    {
                        var taken = accepted.Select(o => o.Index).ToHashSet();
                        box.Offers.RemoveAll(o => o.Day < day || taken.Contains(o.Index));
                        if (!CommitClips(changes, box)) return [];
                        foreach (var offer in accepted)
                        {
                            var deleted = offer.ToProto();
                            deleted.Deleted = true;
                            sync.Pieces.Add(deleted);
                            result.Add(offer.Shape);
                        }
                    }
                }
                if (ReceiveServerClip(requested, day) is > 0 and var serverClip) result.Add(serverClip);
                return result;
            }
        }
        catch (JsonException) { return []; }
    }

    // Save the debit/credit in the same SQLite transaction as its receipt. Only publish a
    // successful change. A failed write restores both the receipt(s) and the numeric attributes.
    private bool CommitClips(Dictionary<(uint Group, uint Sid), uint> values, Inbox mine,
        PlayerInstance? peer = null, Inbox? theirs = null)
    {
        var staged = new List<(PlayerAttr Entry, uint Previous, bool New)>();
        foreach (var ((group, sid), value) in values)
        {
            var old = player.Data.Attrs.FirstOrDefault(a => a.Gid == group && a.Sid == sid);
            var entry = old ?? RewardGrant.GetOrCreateAttr(player, group, sid);
            staged.Add((entry, entry.Val, old == null));
            entry.Val = value;
        }
        if (!CommunityStore.Write(player, ClipInboxSlot, mine, peer, theirs))
        {
            foreach (var (entry, previous, added) in staged)
                if (added) player.Data.Attrs.Remove(entry);
                else entry.Val = previous;
            return false;
        }
        foreach (var (entry, _, _) in staged)
        {
            if (entry.Gid == Group) attrs[entry.Sid] = entry;
            RewardGrant.SyncAttr(player, sync!, entry);
        }
        Changed = true;
        return true;
    }
}
