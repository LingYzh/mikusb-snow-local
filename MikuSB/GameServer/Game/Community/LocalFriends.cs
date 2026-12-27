using System.Text.Json;
using MikuSB.Database;
using MikuSB.Database.Character;
using MikuSB.Database.Inventory;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Character;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server;
using MikuSB.Proto;
using MikuSB.Util;

namespace MikuSB.GameServer.Game.Community;

internal sealed class FriendBook
{
    public HashSet<int> Friends { get; set; } = [];
    public HashSet<int> Incoming { get; set; } = [];
    public HashSet<int> Blocked { get; set; } = [];
    public bool ServerRemoved { get; set; }
    public uint Day { get; set; }
    public HashSet<int> Sent { get; set; } = [];
    public HashSet<int> Received { get; set; } = [];
    public HashSet<int> Available { get; set; } = [];
    public uint ReceivedAmount { get; set; }

    internal void BeginDay(uint day)
    {
        if (Day == day) return;
        Day = day;
        Sent.Clear();
        Received.Clear();
        Available.Clear();
        ReceivedAmount = 0;
    }
}

internal enum FriendChange { Request, Accept, Refuse, Remove, Block, Unblock }

internal static class LocalFriends
{
    internal const uint Slot = 400;
    internal static readonly object Gate = new();
    internal static int ServerId => ConfigManager.Config.ServerOption.ServerProfile.Uid;

    internal static FriendBook Book(PlayerInstance player)
    {
        var book = OfflineState.Read<FriendBook>(player, Slot);
        if (book.Friends == null || book.Incoming == null || book.Blocked == null ||
            book.Available == null || book.Sent == null || book.Received == null)
            throw new JsonException("Invalid local friend ledger.");
        return book;
    }

    // Only inspect player/game rows already present in this server. A search must never create
    // a character, an account or a missing inventory on behalf of someone else.
    internal static PlayerInstance? Existing(int uid)
    {
        if (uid <= 0 || !DatabaseHelper.UidInstanceMap.TryGetValue(uid, out var rows) ||
            rows.OfType<PlayerGameData>().FirstOrDefault() is not { } data || data.Uid != uid) return null;
        if (Listener.GetActiveConnection(uid)?.Player is { } online && ReferenceEquals(online.Data, data))
            return online;
        var saved = new PlayerInstance(data) { Uid = uid };
        if (rows.OfType<CharacterData>().Any()) saved.CharacterManager = new CharacterManager(saved);
        if (rows.OfType<InventoryData>().Any()) saved.InventoryManager = new InventoryManager(saved);
        return saved;
    }

    internal static bool ServerContact(int uid) => uid > 0 && uid == ServerId &&
        !DatabaseHelper.UidInstanceMap.ContainsKey(uid);

    internal static IEnumerable<int> ContactIds(PlayerInstance owner, FriendBook book)
    {
        if (ServerContact(ServerId) && owner.Uid != ServerId && !book.ServerRemoved && !book.Blocked.Contains(ServerId))
            yield return ServerId;
        foreach (var uid in book.Friends.Order())
            if (uid != owner.Uid && !book.Blocked.Contains(uid) && !ServerContact(uid) && Existing(uid) is { } peer &&
                IsMutual(peer, owner.Uid))
                yield return uid;
    }

    private static bool IsMutual(PlayerInstance peer, int uid)
    {
        var other = PeerBook(peer);
        return other != null && other.Friends.Contains(uid) && !other.Blocked.Contains(uid);
    }

    // An unreadable peer must stay private without suppressing unrelated contacts.
    // Mutations still use Book directly and never replace an unreadable ledger.
    private static FriendBook? PeerBook(PlayerInstance peer, bool forRecommendation = false)
    {
        try
        {
            if (forRecommendation && CommunitySettings.Read(peer).BlockRequests) return null;
            return Book(peer);
        }
        catch (JsonException) { return null; }
    }

    private static PlayerProfile Public(PlayerInstance player, FriendBook book)
    {
        var profile = player.ToServerFriendProto();
        profile.CreateTime = (uint)Math.Clamp(player.Data.RegisterTime, 0, uint.MaxValue);
        if (player.Connection?.IsOnline != true)
            profile.LogoutTime = (uint)Math.Clamp(Math.Max(player.Data.LastActiveTime, player.Data.RegisterTime), 0, uint.MaxValue);
        profile.FriendCount = (uint)(book.Friends.Count + (ServerContact(ServerId) && player.Uid != ServerId &&
            !book.ServerRemoved && !book.Blocked.Contains(ServerId) ? 1 : 0));
        return profile;
    }

    internal static PlayerProfile? Profile(PlayerInstance owner, ulong id, bool forBlockList = false)
        => Profile(owner, Book(owner), id, forBlockList);

    private static PlayerProfile? Profile(PlayerInstance owner, FriendBook mine, ulong id, bool forBlockList)
    {
        if (id is 0 or > int.MaxValue) return null;
        var uid = (int)id;
        if (uid == owner.Uid) return Public(owner, mine);
        if (!forBlockList && mine.Blocked.Contains(uid)) return null;
        if (ServerContact(uid)) return OfflineFriendVigor.Profile();
        if (Existing(uid) is not { } target || PeerBook(target) is not { } other) return null;
        return !forBlockList && other.Blocked.Contains(owner.Uid) ? null : Public(target, other);
    }

    internal static PlayerProfileArray Profiles(PlayerInstance owner, IEnumerable<ulong> ids, bool forBlockList = false)
    {
        var result = new PlayerProfileArray();
        var mine = Book(owner);
        foreach (var id in ids.Distinct().Take(256))
            if (Profile(owner, mine, id, forBlockList) is { } profile) result.List.Add(profile);
        return result;
    }

    internal static PlayerProfileArray Contacts(PlayerInstance owner)
    {
        lock (Gate)
        {
            try
            {
                var ids = ContactIds(owner, Book(owner)).Prepend(owner.Uid).Select(i => (ulong)i);
                return Profiles(owner, ids);
            }
            catch (JsonException)
            {
                // Keep a damaged ledger intact, publish no peers and allow the owner to log in.
                return new PlayerProfileArray { List = { owner.ToServerFriendProto() } };
            }
        }
    }

    internal static PlayerProfileArray Recommend(PlayerInstance owner, ulong count)
    {
        var profiles = new PlayerProfileArray();
        if (count == 0) return profiles;
        lock (Gate)
        {
            var mine = Book(owner);
            var excluded = ContactIds(owner, mine).Append(owner.Uid).Concat(mine.Blocked).Concat(mine.Incoming).ToHashSet();
            foreach (var uid in DatabaseHelper.UidInstanceMap.Keys.Append(ServerId).Distinct().Order())
            {
                if (uid <= 0 || excluded.Contains(uid)) continue;
                PlayerProfile profile;
                if (ServerContact(uid)) profile = OfflineFriendVigor.Profile();
                else
                {
                    if (Existing(uid) is not { } target || target.Data.Level < 5 ||
                        PeerBook(target, forRecommendation: true) is not { } other)
                        continue;
                    if (other.Incoming.Contains(owner.Uid) || other.Blocked.Contains(owner.Uid) || Full(target, other)) continue;
                    profile = Public(target, other);
                }
                if (profile.Level >= 5) profiles.List.Add(profile);
                if ((ulong)profiles.List.Count == Math.Min(count, 60UL)) break;
            }
        }
        return profiles;
    }

    private static bool Full(PlayerInstance owner, FriendBook book)
    {
        var row = LocalTables.Rows("player/levels").FirstOrDefault(x => LocalTables.Value(x, "Level") == owner.Data.Level);
        var max = LocalTables.Value(row, "MaxFriends");
        return ContactIds(owner, book).Count() >= (max > 0 ? max : 60);
    }

    internal static bool Change(PlayerInstance owner, ulong id, FriendChange operation)
    {
        if (id is 0 or > int.MaxValue || (int)id == owner.Uid) return false;
        var uid = (int)id;
        lock (Gate)
        {
            var mine = Book(owner);
            if (operation == FriendChange.Unblock)
            {
                if (!mine.Blocked.Remove(uid)) return false;
                return CommunityStore.Write(owner, Slot, mine);
            }
            var server = ServerContact(uid);
            var peer = server ? null : Existing(uid);
            var other = peer == null ? null : Book(peer);
            if (!server && peer == null && operation is not (FriendChange.Remove or FriendChange.Refuse)) return false;
            switch (operation)
            {
                case FriendChange.Request:
                    if (mine.Blocked.Contains(uid) || mine.Friends.Contains(uid) || mine.Incoming.Contains(uid) ||
                        Full(owner, mine)) return false;
                    if (server)
                    {
                        if (!mine.ServerRemoved) return false;
                        mine.ServerRemoved = false;
                        break;
                    }
                    if (CommunitySettings.Read(peer!).BlockRequests || other!.Blocked.Contains(owner.Uid) ||
                        Full(peer!, other) || !other.Incoming.Add(owner.Uid)) return false;
                    return CommunityStore.Write(peer!, Slot, other);
                case FriendChange.Accept:
                    if (peer == null || !mine.Incoming.Remove(uid) || mine.Blocked.Contains(uid) ||
                        other!.Blocked.Contains(owner.Uid) || Full(owner, mine) || Full(peer, other)) return false;
                    mine.Friends.Add(uid);
                    other.Friends.Add(owner.Uid);
                    other.Incoming.Remove(owner.Uid);
                    break;
                case FriendChange.Refuse:
                    if (!mine.Incoming.Remove(uid)) return false;
                    return CommunityStore.Write(owner, Slot, mine);
                case FriendChange.Block:
                case FriendChange.Remove:
                    if (operation == FriendChange.Block)
                    {
                        if (mine.Blocked.Count >= 128 || !mine.Blocked.Add(uid)) return false;
                    }
                    else if (server ? mine.ServerRemoved : !mine.Friends.Contains(uid)) return false;
                    if (server) mine.ServerRemoved = true;
                    Disconnect(mine, uid);
                    if (other != null) Disconnect(other, owner.Uid);
                    break;
                default:
                    return false;
            }
            return CommunityStore.Write(owner, Slot, mine, peer, other);
        }
    }

    private static void Disconnect(FriendBook book, int uid)
    {
        book.Friends.Remove(uid);
        book.Incoming.Remove(uid);
        book.Available.Remove(uid);
        // Keep Sent and Received until the day rolls over, even if a friend is added again.
    }
}
