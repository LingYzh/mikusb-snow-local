using Google.Protobuf;
using MikuSB.Database;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.Packet.Recv.Friend;
using MikuSB.GameServer.Server.Packet.Send.Friend;
using MikuSB.Proto;
using Xunit;

namespace MikuSB.GameServer.Tests.Community;

public sealed partial class CommunityTests
{
    private static async Task Befriend(PlayerInstance first, PlayerInstance second)
    {
        Assert.Equal((ulong)second.Uid, await Number(new HandlerReqAddFriendReq(), first, (ulong)second.Uid));
        Assert.Equal((ulong)first.Uid, await Number(new HandlerReqAgreeFriendReq(), second, (ulong)first.Uid));
    }

    [Fact]
    public async Task Public_search_batch_and_recommendations_show_only_existing_local_profiles()
    {
        var peer = NewPlayer();
        var low = NewPlayer(4);
        RewardGrant.GetOrCreateAttr(peer, BirthdayPolicy.StorageGroupId, BirthdayPolicy.StorageSid).Val = 229;
        RewardGrant.GetOrCreateAttr(peer, BirthdayPolicy.StorageGroupId, ProfileAttributes.BirthdayVisibilitySid).Val = 2;
        peer.Data.ShowItems.Add(0);
        peer.Data.Signature = "Hello";
        var find = new HandlerReqFindPlayer();
        var profile = await Reply<PlayerProfile>(find, owner, Id((ulong)peer.Uid));
        Assert.Equal((ulong)peer.Uid, profile.Pid);
        Assert.Equal("Hello", profile.Sign);
        Assert.Single(profile.ShowItems);
        Assert.Equal((0u, 0u, 2u), (profile.ShowAttrs[21], profile.ShowAttrs[22], profile.ShowAttrs[23]));
        var unknown = 2_000_000_000;
        Assert.Equal(0ul, (await Reply<PlayerProfile>(find, owner, Id((ulong)unknown))).Pid);
        Assert.Equal(0ul, (await Reply<PlayerProfile>(find, owner, Id(ulong.MaxValue))).Pid);
        Assert.False(DatabaseHelper.UidInstanceMap.ContainsKey(unknown));
        var batch = await Reply<PlayerProfileArray>(new HandlerReqPlayerProfile(), owner,
            Ids(peer.Uid, unknown, owner.Uid, peer.Uid).ToByteArray());
        Assert.Equal(new[] { (ulong)peer.Uid, (ulong)owner.Uid }, batch.List.Select(p => p.Pid));
        var recommend = new HandlerReqPlayerRecommend();
        var list = (await Reply<PlayerProfileArray>(recommend, owner, Id(10))).List;
        Assert.Contains(list, p => p.Pid == (ulong)peer.Uid);
        Assert.DoesNotContain(list, p => p.Pid == (ulong)owner.Uid || p.Pid == (ulong)low.Uid);
        Assert.True(await Bool(new HandlerReqBlockFriendReq(), peer, Id(1)));
        Assert.DoesNotContain((await Reply<PlayerProfileArray>(recommend, owner, Id(10))).List, p => p.Pid == (ulong)peer.Uid);
    }

    [Fact]
    public async Task Requests_require_consent_and_remove_and_block_both_sides_after_reloads()
    {
        var peer = NewPlayer();
        var first = (ulong)owner.Uid;
        var second = (ulong)peer.Uid;
        var add = new HandlerReqAddFriendReq();
        var accept = new HandlerReqAgreeFriendReq();
        var refuse = new HandlerReqRefuseFriendReq();
        var blockRequests = new HandlerReqBlockFriendReq();
        Assert.Equal(0ul, await Number(add, owner, first));
        Assert.Equal(0ul, await Number(add, owner, 2_000_000_000));
        Assert.Equal(0ul, await Number(accept, owner, second));
        Assert.True(await Bool(blockRequests, peer, Id(1)));
        peer = Reload(peer);
        Assert.True(CommunitySettings.Read(peer).BlockRequests);
        Assert.Equal(0ul, await Number(add, owner, second));
        Assert.True(await Bool(blockRequests, peer, []));
        Assert.Equal(second, await Number(add, owner, second));
        Assert.Equal(0ul, await Number(add, owner, second));
        peer = Reload(peer);
        Assert.Contains(owner.Uid, LocalFriends.Book(peer).Incoming);
        Assert.Equal(first, await Number(refuse, peer, first));
        Assert.Equal(0ul, await Number(accept, peer, first));
        await Befriend(owner, peer);
        Assert.Equal(0ul, await Number(accept, peer, first));
        Assert.Contains(LocalFriends.Contacts(owner).List, p => p.Pid == second);
        Assert.Contains(LocalFriends.Contacts(peer).List, p => p.Pid == first);
        Assert.Equal(second, await Number(new HandlerReqRemoveFriend(), owner, second));
        Assert.DoesNotContain(owner.Uid, LocalFriends.Book(Reload(peer)).Friends);
        peer = LocalFriends.Existing(peer.Uid)!;
        Connect(peer);
        await Befriend(owner, peer);
        Assert.Equal(second, await Number(new HandlerReqAddBlockList(), owner, second));
        var back = Reload(owner);
        peer = Reload(peer);
        Assert.Contains(peer.Uid, LocalFriends.Book(back).Blocked);
        Assert.DoesNotContain(owner.Uid, LocalFriends.Book(peer).Friends);
        Assert.Null(LocalFriends.Profile(peer, first));
        Assert.NotNull(LocalFriends.Profile(back, second, forBlockList: true));
        Assert.Equal(0ul, await Number(add, peer, first));
        Assert.False(await Bool(new HandlerReqFriendChat(), peer, new ChatMsg { Recver = first, Text = "hello" }.ToByteArray()));
        Assert.Equal(second, await Number(new HandlerReqDelBlockList(), back, second));
        Assert.Equal(0ul, await Number(new HandlerReqDelBlockList(), back, second));
        Assert.DoesNotContain(peer.Uid, LocalFriends.Book(back).Friends);
        Assert.Equal(first, await Number(add, peer, first));
    }

    [Fact]
    public async Task Vigor_gifts_are_delivered_once_per_peer_and_survive_a_database_reload()
    {
        var peer = NewPlayer();
        await Befriend(owner, peer);
        var toPeer = Ids(peer.Uid, peer.Uid, owner.Uid, 2_000_000_000).ToByteArray();
        var toOwner = Ids(owner.Uid, owner.Uid).ToByteArray();
        var send = new HandlerReqGiveFriendVigor();
        var claim = new HandlerReqRecvFriendVigor();
        Assert.False(await Bool(claim, peer, toOwner));
        Assert.True(await Bool(send, owner, toPeer));
        Assert.False(await Bool(send, owner, toPeer));
        peer = Reload(peer);
        Assert.True(Assert.Single(OfflineFriendVigor.Status(peer, today).List, v => v.Pid == (ulong)owner.Uid).HaveVigor);
        Assert.True(await Bool(claim, peer, toOwner));
        peer = Reload(peer);
        Assert.False(await Bool(claim, peer, toOwner));
        Assert.Equal(242u, peer.Data.Vigor);
        Assert.Equal(2u, peer.Data.Attrs.Single(a => a.Gid == 71 && a.Sid == 1).Val);
        Assert.True(LocalFriends.Change(owner, (ulong)peer.Uid, FriendChange.Remove));
        await Befriend(owner, peer);
        Assert.False(await Bool(send, owner, toPeer));
        Assert.False(await Bool(claim, peer, toOwner));
        Assert.Empty(OfflineFriendVigor.Transfer(peer, new NtfSyncPlayer(), Ids(owner.Uid), true, today + 1));
        Assert.Single(OfflineFriendVigor.Transfer(owner, new NtfSyncPlayer(), Ids(peer.Uid), false, today + 1));
        Assert.Single(OfflineFriendVigor.Transfer(peer, new NtfSyncPlayer(), Ids(owner.Uid), true, today + 1));
        Assert.Equal(244u, peer.Data.Vigor);
        Assert.Equal(2u, peer.Data.Attrs.Single(a => a.Gid == 71 && a.Sid == 1).Val);
    }

    [Fact]
    public async Task Batch_vigor_caps_twenty_and_rejects_unfunded_or_overflowing_claims()
    {
        var peers = Enumerable.Range(0, 11).Select(_ => NewPlayer()).ToArray();
        foreach (var peer in peers)
        {
            await Befriend(owner, peer);
            Assert.Single(OfflineFriendVigor.Transfer(peer, new NtfSyncPlayer(), Ids(owner.Uid), false, today));
        }
        var ids = Ids(peers.Select(p => p.Uid).ToArray());
        var sync = new NtfSyncPlayer();
        Assert.Equal(10, OfflineFriendVigor.Transfer(owner, sync, ids, true, today).Count);
        Assert.Equal(260u, sync.Core[(uint)PlayerCoreAttribute.Vigor]);
        Assert.Equal(20u, sync.Custom[owner.ToShiftedAttrKey(71, 1)]);
        Assert.Empty(OfflineFriendVigor.Transfer(owner, sync, ids, true, today));
        Assert.Equal(260u, Reload(owner).Data.Vigor);
        var peer0 = peers[0];
        peer0.Data.Vigor = uint.MaxValue;
        Assert.Empty(OfflineFriendVigor.Transfer(peer0, new NtfSyncPlayer(), Ids(LocalFriends.ServerId), true, today));
        Assert.Equal(uint.MaxValue, peer0.Data.Vigor);
    }

    [Fact]
    public async Task Default_server_friend_can_be_removed_and_restored_without_resetting_prior_claims()
    {
        var id = (ulong)LocalFriends.ServerId;
        var old = RewardGrant.GetOrCreateAttr(owner, 10009, 20037);
        old.Val = today;
        Assert.False(await Bool(new HandlerReqRecvFriendVigor(), owner, Id(id)));
        Assert.Equal(id, await Number(new HandlerReqRemoveFriend(), owner, id));
        var back = Reload(owner);
        Assert.Single(PlayerProfileArray.Parser.ParseFrom(new PacketNtfUpdateFriend(back).Body).List);
        Assert.False(OfflineFriendVigor.HasLocalFriend(back));
        Assert.Equal(id, await Number(new HandlerReqAddFriendReq(), back, id));
        Assert.True(OfflineFriendVigor.HasLocalFriend(back));
        Assert.True(Assert.Single(OfflineFriendVigor.Status(back, today).List).VigorGot);
    }

    [Fact]
    public async Task Missing_peer_row_rolls_back_both_halves_of_acceptance()
    {
        var peer = NewPlayer();
        Assert.True(LocalFriends.Change(owner, (ulong)peer.Uid, FriendChange.Request));
        db.Deleteable<PlayerGameData>().Where(d => d.Uid == owner.Uid).ExecuteCommand();
        Assert.Equal(0ul, await Number(new HandlerReqAgreeFriendReq(), peer, (ulong)owner.Uid));
        Assert.DoesNotContain(peer.Uid, LocalFriends.Book(owner).Friends);
        Assert.Contains(owner.Uid, LocalFriends.Book(peer).Incoming);
        Assert.Contains(owner.Uid, LocalFriends.Book(Reload(peer)).Incoming);
    }
}
