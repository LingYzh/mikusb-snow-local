using System.Text.Json;
using MikuSB.Database;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using MikuSB.Util;

namespace MikuSB.GameServer.Game.Player;

internal static class OfflineFriendVigor
{
    private const uint CalendarGroup = 10009;
    private const uint SentDay = 20035;
    private const uint ReceivedDay = 20037;
    private const uint DailyLimit = 20;

    public static bool HasLocalFriend(PlayerInstance player)
    {
        try
        {
            lock (LocalFriends.Gate)
                return LocalFriends.ContactIds(player, LocalFriends.Book(player)).Any();
        }
        catch (JsonException) { return false; }
    }

    public static PlayerProfile Profile()
    {
        var server = ConfigManager.Config.ServerOption.ServerProfile;
        var displayName = MikuSB.Database.Player.PlayerGameData.NormalizeDisplayName(server.Name);
        return new PlayerProfile
        {
            Pid = (uint)server.Uid,
            Account = displayName,
            Name = displayName,
            Sex = server.Gender,
            Level = (uint)Math.Max(1, server.Level),
            Sign = server.Signature ?? ""
        };
    }

    private static FriendBook Today(PlayerInstance player, uint day)
    {
        var book = LocalFriends.Book(player);
        book.BeginDay(day);
        // Preserve already redeemed gifts from the old, single-server-contact format.
        if (LocalFriends.ServerContact(LocalFriends.ServerId))
            foreach (var attr in player.Data.Attrs.Where(a => a.Gid == CalendarGroup && a.Val == day))
            {
                if (attr.Sid == SentDay) book.Sent.Add(LocalFriends.ServerId);
                if (attr.Sid == ReceivedDay) book.Received.Add(LocalFriends.ServerId);
            }
        return book;
    }

    public static FriendVigorList Status(PlayerInstance player, uint day)
    {
        var status = new FriendVigorList();
        try
        {
            lock (LocalFriends.Gate)
            {
                var book = Today(player, day);
                foreach (var uid in LocalFriends.ContactIds(player, book))
                    status.List.Add(new FriendVigor
                    {
                        Pid = (ulong)uid,
                        HaveVigor = LocalFriends.ServerContact(uid) || book.Available.Contains(uid),
                        VigorGot = book.Received.Contains(uid),
                        ReturnVigor = book.Sent.Contains(uid)
                    });
            }
        }
        catch (JsonException) { return new FriendVigorList(); }
        return status;
    }

    public static bool Apply(PlayerInstance player, NtfSyncPlayer sync, IDArray request, bool receive, uint day) =>
        Transfer(player, sync, request, receive, day, persist: DatabaseHelper.sqlSugarScope != null).Count > 0;

    internal static List<int> Transfer(PlayerInstance player, NtfSyncPlayer sync, IDArray request, bool receive,
        uint day, bool persist = true)
    {
        if (day == 0 || request.Ids.Count is 0 or > 512) return [];
        lock (LocalFriends.Gate)
        {
            var mine = Today(player, day);
            var ids = request.Ids.ToHashSet();
            var contacts = LocalFriends.ContactIds(player, mine).Where(i => ids.Contains((ulong)i)).ToArray();
            if (contacts.Length == 0) return [];
            OfflineDailyMissions.RefreshDay(player, sync, day);
            var total = RewardGrant.GetOrCreateAttr(player, 71, 1);
            var oldAmount = total.Val;
            var oldVigor = player.Data.Vigor;
            mine.ReceivedAmount = Math.Max(mine.ReceivedAmount, oldAmount);
            var initialAmount = mine.ReceivedAmount;
            var changes = new List<int>();
            var books = new List<(PlayerInstance Owner, FriendBook Book)> { (player, mine) };
            foreach (var id in contacts)
            {
                var server = LocalFriends.ServerContact(id);
                if (receive)
                {
                    if (mine.ReceivedAmount >= DailyLimit || oldVigor == uint.MaxValue) break;
                    if (!server && !mine.Available.Contains(id) || mine.Received.Contains(id)) continue;
                    var gain = Math.Min(2u, DailyLimit - mine.ReceivedAmount);
                    if ((ulong)oldVigor + mine.ReceivedAmount - initialAmount + gain > uint.MaxValue) break;
                    mine.ReceivedAmount += gain;
                    mine.Received.Add(id);
                }
                else
                {
                    if (mine.Sent.Contains(id)) continue;
                    if (!server)
                    {
                        if (LocalFriends.Existing(id) is not { } peer) continue;
                        var other = Today(peer, day);
                        if (other.Received.Contains(player.Uid) || !other.Available.Add(player.Uid)) continue;
                        books.Add((peer, other));
                    }
                    mine.Sent.Add(id);
                }
                changes.Add(id);
            }
            if (changes.Count == 0) return [];
            if (receive)
            {
                total.Val = mine.ReceivedAmount;
                player.Data.Vigor += total.Val - initialAmount;
            }
            var originals = books.Select(b => CommunityStore.GetSlot(b.Owner, LocalFriends.Slot)).ToArray();
            foreach (var (owner, book) in books) OfflineState.Write(owner, LocalFriends.Slot, book);
            if (persist && !CommunityStore.Transaction(() => books.All(b => DatabaseHelper.TrySaveDatabaseType(b.Owner.Data))))
            {
                for (var i = 0; i < books.Count; i++)
                    CommunityStore.Restore(books[i].Owner, LocalFriends.Slot, originals[i]);
                total.Val = oldAmount;
                player.Data.Vigor = oldVigor;
                return [];
            }
            if (receive)
            {
                RewardGrant.SyncAttr(player, sync, total);
                sync.Core[(uint)PlayerCoreAttribute.Vigor] = player.Data.Vigor;
            }
            else
            {
                OfflineActivityQuests.RecordEvent(player, sync, 125, 0, (uint)changes.Count);
                if (persist) DatabaseHelper.SaveDatabaseType(player.Data);
            }
            return changes;
        }
    }
}
