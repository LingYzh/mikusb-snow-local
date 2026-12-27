using System.Text.Json.Nodes;
using MikuSB.Database;
using MikuSB.Database.Character;
using MikuSB.Database.Inventory;
using MikuSB.Database.Lineup;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Character;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.House;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Lineup;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.House;
using MikuSB.Proto;
using SqlSugar;
using Xunit;

namespace MikuSB.GameServer.Tests.Events;

[Collection("Offline progress")]
public sealed class FriendClipTests : IDisposable
{
    private static readonly uint Day = OfflineActivityState.SignDayNow();
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("MikuSB-Event-Clips-");
    private readonly SqlSugarScope? previous = DatabaseHelper.sqlSugarScope;
    private readonly SqlSugarScope db;
    private readonly PlayerInstance a;
    private readonly PlayerInstance b;

    public FriendClipTests()
    {
        db = new SqlSugarScope(new ConnectionConfig
        {
            ConnectionString = $"Data Source={Path.Combine(folder.FullName, "players.db")};Pooling=False;",
            DbType = DbType.Sqlite, IsAutoCloseConnection = true,
            ConfigureExternalServices = new ConfigureExternalServices { SerializeService = new CustomSerializeService() }
        });
        DatabaseHelper.sqlSugarScope = db;
        db.CodeFirst.InitTables<PlayerGameData, CharacterData, InventoryData, LineupData>();
        a = Create(921301);
        b = Create(921302);
        Assert.True(CommunityStore.Write(a, LocalFriends.Slot, new FriendBook { Friends = [b.Uid] },
            b, new FriendBook { Friends = [a.Uid] }));
    }

    private static PlayerInstance Create(int id)
    {
        var data = new PlayerGameData { Uid = id, Name = $"Fixture{id}", Level = 35 };
        DatabaseHelper.CreateInstance(data);
        var player = new PlayerInstance(data) { Uid = id };
        new OfflineHouse(player, new()).RefreshPuzzle(Day);
        return player;
    }

    private static PlayerInstance Reopen(PlayerInstance old)
    {
        DatabaseHelper.UidInstanceMap.TryRemove(old.Uid, out _);
        return new PlayerInstance(DatabaseHelper.GetInstance<PlayerGameData>(old.Uid)!) { Uid = old.Uid };
    }

    public void Dispose()
    {
        DatabaseHelper.UidInstanceMap.TryRemove(a.Uid, out _);
        DatabaseHelper.UidInstanceMap.TryRemove(b.Uid, out _);
        DatabaseHelper.sqlSugarScope = previous;
        db.Dispose();
        folder.Delete(true);
    }

    private static uint Read(PlayerInstance p, uint sid, uint group = 101) =>
        p.Data.Attrs.FirstOrDefault(s => s.Gid == group && s.Sid == sid)?.Val ?? 0;
    private static OfflineHouse House(PlayerInstance p) => new(p, new());
    private static FriendPieces[] Pending(PlayerInstance p) => OfflineHouse.PendingLocalPieces(p, Day);

    [Fact]
    public async Task Send_and_receive_can_resume_after_reload_and_do_not_duplicate_reserved_or_received_pieces()
    {
        var first = House(a);
        Assert.Equal((true, true, 9u), first.SendClip((uint)b.Uid, 1, Day));
        Assert.Equal(b.Uid, first.Delivery!.Value.Target);
        Assert.True(House(a).SendClip((uint)b.Uid, 1, Day).Sent);
        var sender = Reopen(a);
        Assert.Equal(2u, Read(sender, 3031));
        Assert.Equal(2u, Read(sender, 3171));
        Assert.Equal(2000u, Read(sender, 7, 1));
        Assert.False(House(a).SendClip((uint)b.Uid, 1, Day).Sent);
        var recipient = Reopen(b);
        var inbox = Pending(recipient);
        Assert.Equal(2, inbox.Length);
        Assert.Empty(OfflineHouse.PendingLocalPieces(recipient, Day + 1));
        Assert.All(inbox, item => Assert.Equal((ulong)a.Uid, item.Pid));
        var indices = inbox.Select(i => (uint)i.Index).ToArray();
        Assert.Equal(2, indices.Distinct().Count());
        Assert.Empty(House(b).ReceiveClips(indices, Day));
        var sync = new NtfSyncPlayer();
        var response = await HousePuzzle.Process(recipient, new JsonObject
        {
            ["FuncName"] = "GetClipsFromFriend", ["tbIndex"] = new JsonArray(indices[0], indices[0], indices[1])
        }, sync, Day);
        Assert.Equal(2, JsonNode.Parse(response)!["tbPiece"]![0]!["Num"]!.GetValue<int>());
        Assert.Equal(2, sync.Pieces.Count);
        Assert.All(sync.Pieces, piece => Assert.True(piece.Deleted));
        recipient = Reopen(recipient);
        Assert.Equal(4u + (2u << 15), Read(recipient, 3031));
        Assert.Empty(Pending(recipient));
        Assert.Empty(House(recipient).ReceiveClips(indices, Day));
        RewardGrant.GetOrCreateAttr(recipient, 101, 3031).Val = 2u << 15;
        Assert.False(House(recipient).SendClip((uint)a.Uid, 1, Day).Sent);
    }

    [Fact]
    public void Rollback_restores_both_accounts_when_second_write_fails()
    {
        db.Deleteable<PlayerGameData>().Where(row => row.Uid == b.Uid).ExecuteCommand();
        var sync = new NtfSyncPlayer();
        Assert.False(new OfflineHouse(a, sync).SendClip((uint)b.Uid, 1, Day).Sent);
        Assert.Empty(sync.Custom);
        Assert.Empty(Pending(b));
        Assert.Equal(4u, Read(a, 3031));
        Assert.Equal(0u, Read(a, 3171));
        Assert.Equal(10u, Read(a, 3066));
        Assert.Equal(0u, Read(a, 7, 1));
        Assert.Equal(4u, Read(Reopen(a), 3031));
    }

    [Fact]
    public void Mutual_friendship_and_available_capacity_are_required_at_claim_time()
    {
        Assert.True(House(a).SendClip((uint)b.Uid, 9, Day).Sent);
        Assert.True(House(a).SendClip((uint)b.Uid, 1, Day).Sent);
        var indices = Pending(b).Select(i => (uint)i.Index).ToArray();
        var book = LocalFriends.Book(b);
        book.Blocked.Add(a.Uid);
        Assert.True(CommunityStore.Write(b, LocalFriends.Slot, book));
        Assert.Empty(Pending(b));
        Assert.Empty(House(b).ReceiveClips(indices, Day));
        Assert.False(House(a).SendClip((uint)b.Uid, 1, Day).Sent);
        book.Blocked.Clear();
        Assert.True(CommunityStore.Write(b, LocalFriends.Slot, book));
        RewardGrant.GetOrCreateAttr(b, 101, 3031).Val = 198;
        Assert.Equal(9u, Assert.Single(House(b).ReceiveClips(indices, Day)));
        Assert.Single(Pending(b));
        Assert.Empty(House(b).ReceiveClips(indices, Day));
        RewardGrant.GetOrCreateAttr(b, 101, 3031).Val = 197;
        Assert.Equal(1u, Assert.Single(House(b).ReceiveClips(indices, Day)));
        Assert.Empty(Pending(b));
    }

    [Fact]
    public void Login_snapshot_contains_both_kinds_of_friend_and_removing_friendship_invalidates_only_that_sender()
    {
        var receiver = House(b);
        Assert.True(receiver.SetWish(1));
        Assert.True(receiver.SendClip((uint)LocalFriends.ServerId, 9, Day).Sent);
        Assert.True(House(a).SendClip((uint)b.Uid, 1, Day).Sent);
        var reopened = Reopen(b);
        reopened.CharacterManager = new CharacterManager(reopened);
        reopened.InventoryManager = new InventoryManager(reopened);
        reopened.LineupManager = new LineupManager(reopened);
        var snapshot = reopened.ToPlayerProto();
        Assert.Equal(2, snapshot.FriendPieces.Count);
        Assert.Contains(snapshot.FriendPieces.Values, i => i.Pid == (ulong)LocalFriends.ServerId);
        Assert.Contains(snapshot.FriendPieces.Values, i => i.Pid == (ulong)a.Uid);
        Assert.True(CommunityStore.Write(a, LocalFriends.Slot, new FriendBook()));
        Assert.Empty(Pending(reopened));
        Assert.Single(reopened.ToPlayerProto().FriendPieces);
        var selected = snapshot.FriendPieces.Keys.Select(i => (uint)i).ToArray();
        Assert.Equal(1u, Assert.Single(House(reopened).ReceiveClips(selected, Day)));
        Assert.Empty(reopened.ToPlayerProto().FriendPieces);
        Assert.Empty(House(reopened).ReceiveClips(selected, Day));
    }

    [Fact]
    public void Full_inbox_rejects_without_debit_and_day_rollover_preserves_unique_receipt_ids()
    {
        RewardGrant.GetOrCreateAttr(a, 101, 3031).Val = 200;
        RewardGrant.GetOrCreateAttr(a, 101, 3039).Val = 0;
        var house = House(a);
        for (var i = 0; i < 200; i++)
            Assert.True(house.SendClip((uint)b.Uid, 1, Day).Sent);
        var full = Pending(b);
        Assert.Equal(200, full.Length);
        RewardGrant.GetOrCreateAttr(a, 101, 3031).Val = 1;
        Assert.False(house.SendClip((uint)b.Uid, 1, Day).Sent);
        Assert.Equal(1u, Read(a, 3031));
        Assert.Equal(200u, Read(a, 3171));
        Assert.True(house.SendClip((uint)b.Uid, 1, Day + 1).Sent);
        var next = Assert.Single(OfflineHouse.PendingLocalPieces(b, Day + 1));
        Assert.True(next.Index > full.Max(i => i.Index));
        Assert.Empty(House(b).ReceiveClips(full.Select(i => (uint)i.Index), Day + 1));
        Assert.Equal(1u, House(b).ReceiveClip([(uint)next.Index], Day + 1));
    }

    [Fact]
    public async Task Simultaneous_mutual_gifts_and_duplicate_claims_serialize()
    {
        var handlers = new[] { House(a), House(a), House(b), House(b) };
        var outcomes = await Task.WhenAll(handlers.Select((h, n) =>
            Task.Run(() => h.SendClip((uint)(n < 2 ? b.Uid : a.Uid), 1, Day))));
        Assert.All(outcomes, result => Assert.True(result.Sent));
        foreach (var owner in new[] { a, b })
        {
            Assert.Equal(2u, Read(owner, 3031));
            Assert.Equal(2u, Read(owner, 3171));
            var indices = Pending(owner).Select(i => (uint)i.Index).ToArray();
            Assert.Equal(2, indices.Length);
            var claims = new[] { House(owner), House(owner) };
            var gained = await Task.WhenAll(claims.Select(h => Task.Run(() => h.ReceiveClips(indices, Day))));
            Assert.Equal(2, gained.Sum(x => x.Count));
            Assert.Empty(Pending(owner));
            Assert.Equal(2u + (2u << 15), Read(Reopen(owner), 3031));
        }
    }
}
