using Google.Protobuf;
using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Database;
using MikuSB.Database.Inventory;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.Packet.Recv.Friend;
using MikuSB.GameServer.Server.Packet.Recv.LocalCommunity;
using MikuSB.GameServer.Server.Packet.Recv.Mail;
using MikuSB.Proto;
using Xunit;

namespace MikuSB.GameServer.Tests.Community;

public sealed partial class CommunityTests
{
    [Fact]
    public async Task Failed_guide_update_preserves_an_absent_attribute_and_the_saved_roster()
    {
        var roster = new StringArray { List = { "monster:7", "Snow" } };
        Assert.True(await Bool(new HandlerReqSetCustomRoster(), owner, roster.ToByteArray()));
        var before = CommunityStore.GetSlot(owner, CommunitySettings.Slot);
        db.Deleteable<PlayerGameData>().Where(row => row.Uid == owner.Uid).ExecuteCommand();
        Assert.False(await Bool(new HandlerReqSetNewGuide(), owner, Id(1)));
        Assert.Equal(before, CommunityStore.GetSlot(owner, CommunitySettings.Slot));
        Assert.DoesNotContain(owner.Data.Attrs, a => a.Gid == 4 && a.Sid == 0);
        Assert.Equal(0u, CommunitySettings.Account(owner).NewGuide);
        var guide = RewardGrant.GetOrCreateAttr(owner, 4, 0);
        guide.Val = 3;
        Assert.False(await Bool(new HandlerReqSetNewGuide(), owner, Id(1)));
        Assert.Equal(3u, guide.Val);
        Assert.Equal(before, CommunityStore.GetSlot(owner, CommunitySettings.Slot));
    }

    [Fact]
    public async Task A_nullable_signature_projects_as_empty_without_rewriting_the_profile()
    {
        var back = Reload(owner);
        // PlayerGameData permits null in memory, although new SQLite tables require a value.
        back.Data.Signature = null;
        Assert.Equal("", back.ToPlayerProto().Sign);
        Assert.Equal("", LocalFriends.Contacts(back).List.First().Sign);
        var peer = NewPlayer();
        var profile = await Reply<PlayerProfile>(new HandlerReqFindPlayer(), peer, Id((ulong)back.Uid));
        Assert.Equal((ulong)back.Uid, profile.Pid);
        Assert.Equal("", profile.Sign);
        Assert.Null(back.Data.Signature);
    }

    [Fact]
    public async Task One_broken_peer_cannot_hide_other_contacts_or_prevent_their_vigor_gifts()
    {
        var broken = NewPlayer();
        var good = NewPlayer();
        await Befriend(owner, broken);
        await Befriend(owner, good);
        const string invalid = """{"Friends":null}""";
        broken.SetStrAttr(OfflineState.ServerGroup, LocalFriends.Slot, invalid);
        Assert.True(DatabaseHelper.TrySaveDatabaseType(broken.Data));
        broken = Reload(broken);
        var profiles = LocalFriends.Contacts(owner).List;
        Assert.Contains(profiles, p => p.Pid == (ulong)good.Uid);
        Assert.DoesNotContain(profiles, p => p.Pid == (ulong)broken.Uid);
        var batch = await Reply<PlayerProfileArray>(new HandlerReqPlayerProfile(), owner,
            Ids(broken.Uid, good.Uid).ToByteArray());
        Assert.Equal((ulong)good.Uid, Assert.Single(batch.List).Pid);
        Assert.Contains(OfflineFriendVigor.Status(owner, today).List, v => v.Pid == (ulong)good.Uid);
        Assert.True(await Bool(new HandlerReqGiveFriendVigor(), owner, Ids(good.Uid).ToByteArray()));
        Assert.True(await Bool(new HandlerReqRecvFriendVigor(), good, Ids(owner.Uid).ToByteArray()));
        Assert.Equal(242u, Reload(good).Data.Vigor);
        Assert.Equal(invalid, CommunityStore.GetSlot(Reload(broken), LocalFriends.Slot));
    }

    [Theory]
    [InlineData(LocalFriends.Slot)]
    [InlineData(CommunitySettings.Slot)]
    public async Task Recommendations_skip_only_the_candidate_with_unreadable_privacy_state(uint slot)
    {
        var broken = NewPlayer();
        var good = NewPlayer();
        broken.SetStrAttr(OfflineState.ServerGroup, slot, "{");
        var candidates = await Reply<PlayerProfileArray>(new HandlerReqPlayerRecommend(), owner, Id(10));
        Assert.Equal((ulong)good.Uid, Assert.Single(candidates.List).Pid);
        Assert.Equal(0ul, await Number(new HandlerReqAddFriendReq(), owner, (ulong)broken.Uid));
        Assert.Equal("{", CommunityStore.GetSlot(broken, slot));
    }

    [Fact]
    public async Task Inconsistent_saved_stack_identity_keeps_the_mail_and_restores_earlier_grants()
    {
        var bag = owner.InventoryManager.InventoryData;
        var id = bag.NextUniqueUid++;
        bag.Items[id] = new BaseGameItemInfo
        {
            UniqueId = id - 1, TemplateId = GameResourceTemplateId.FromGdpl(5, 5, 1, 1), ItemCount = 4
        };
        Assert.True(DatabaseHelper.TrySaveDatabaseType(bag));
        Assert.True(LocalMailbox.Deliver(owner, Letter(Mid, Silver(9), Supply(2))));
        var back = Reload(owner);
        Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), back, Mid));
        Assert.Equal(4u, back.InventoryManager.InventoryData.Items[id].ItemCount);
        Assert.DoesNotContain(back.Data.Attrs, a => a.Gid == 1 && a.Sid == 7);
        back = Reload(back);
        Assert.Equal(4u, back.InventoryManager.InventoryData.Items[id].ItemCount);
        Assert.Equal(MailStat.New, Assert.Single(LocalMailbox.Visible(back)).Stat);
    }

    [Fact]
    public async Task A_stale_item_counter_cannot_assign_the_same_guid_to_a_weapon_and_a_mail_reward()
    {
        var bag = owner.InventoryManager.InventoryData;
        var id = bag.NextUniqueUid;
        bag.Weapons[id] = new GameWeaponInfo { UniqueId = id, ItemCount = 1 };
        Assert.True(DatabaseHelper.TrySaveDatabaseType(bag));
        Assert.True(LocalMailbox.Deliver(owner, Letter(Mid, Supply(2))));
        var back = Reload(owner);
        Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), back, Mid));
        Assert.Empty(back.InventoryManager.InventoryData.Items);
        Assert.Equal(id, Assert.Single(back.InventoryManager.InventoryData.Weapons).Key);
        Assert.Equal(MailStat.New, Assert.Single(LocalMailbox.Visible(Reload(back))).Stat);
    }

    [Fact]
    public async Task Dlc_cash_only_templates_keep_separate_balances_and_rollback_as_one_mail()
    {
        var first = new SimpleItem { G = 4, D = 1, P = 6, L = 2, Count = 3 };
        var second = new SimpleItem { G = 4, D = 1, P = 6, L = 3, Count = 5 };
        RewardGrant.GetOrCreateAttr(owner, 1, 3).Val = 27;
        RewardGrant.GetOrCreateAttr(owner, 1, 23).Val = uint.MaxValue - 4;
        Assert.True(LocalMailbox.Deliver(owner, Letter(Mid, first, second)));
        Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), owner, Mid));
        Assert.DoesNotContain(owner.Data.Attrs, a => a.Gid == 1 && a.Sid == 21);
        var back = Reload(owner);
        Assert.Equal(MailStat.New, Assert.Single(LocalMailbox.Visible(back)).Stat);
        RewardGrant.GetOrCreateAttr(back, 1, 23).Val = 4;
        var (receipt, sync) = await LocalMailbox.Change(back, Mid, MailChange.Collect);
        Assert.Equal(MailStat.Geted, receipt?.Stat);
        Assert.NotNull(sync);
        Assert.Empty(sync.Items);
        Assert.Equal(3u, sync.Custom[back.ToShiftedAttrKey(1, 21)]);
        Assert.Equal(9u, sync.Custom[back.ToShiftedAttrKey(1, 23)]);
        back = Reload(back);
        Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), back, Mid));
        Assert.Equal(27u, back.Data.Attrs.Single(a => a.Gid == 1 && a.Sid == 3).Val);
        Assert.Equal(3u, back.Data.Attrs.Single(a => a.Gid == 1 && a.Sid == 21).Val);
        Assert.Equal(9u, back.Data.Attrs.Single(a => a.Gid == 1 && a.Sid == 23).Val);
    }

    [Fact]
    public async Task Reconnect_keeps_sparse_ledgers_and_skips_only_a_damaged_mail_payload()
    {
        var peer = NewPlayer();
        owner.SetStrAttr(OfflineState.ServerGroup, LocalFriends.Slot, $$"""{"Friends":[{{peer.Uid}}]}""");
        peer.SetStrAttr(OfflineState.ServerGroup, LocalFriends.Slot, $$"""{"Friends":[{{owner.Uid}}]}""");
        owner.SetStrAttr(OfflineState.ServerGroup, CommunitySettings.Slot, """{"BlockRequests":true}""");
        Assert.True(DatabaseHelper.TrySaveDatabaseType(peer.Data));
        Assert.True(LocalMailbox.Deliver(owner, Letter(Mid, Supply(3))));
        var inbox = JsonNode.Parse(CommunityStore.GetSlot(owner, 402)!)!.AsObject();
        inbox.Remove("Removed");
        var invalid = Convert.ToBase64String([0x80]);
        inbox["Letters"]!["55"] = invalid;
        owner.SetStrAttr(OfflineState.ServerGroup, 402, inbox.ToJsonString());
        var old = owner.Connection!;
        var request = ResumeRequest(old);
        LocalReconnect.Register(old);
        LocalReconnect.Detach(old, revoke: false);
        old.IsOnline = false;
        var current = Connect();
        await new HandlerReqReconnect().OnHandle(current, request.ToByteArray(), 0);
        Assert.Same(owner, current.Player);
        Assert.True(CommunitySettings.Read(owner).BlockRequests);
        Assert.Empty(CommunitySettings.Read(owner).Roster);
        Assert.Contains(LocalFriends.Contacts(owner).List, p => p.Pid == (ulong)peer.Uid);
        Assert.Equal(Mid, Assert.Single(owner.ToPlayerProto().MailBox).Key);
        Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), owner, 55));
        Assert.Equal(Mid, await Number(new HandlerReqMailAttachment(), owner, Mid));
        var back = Reload(owner);
        Assert.Equal(3u, Assert.Single(back.InventoryManager.InventoryData.Items.Values).ItemCount);
        Assert.Equal(invalid, JsonNode.Parse(CommunityStore.GetSlot(back, 402)!)!["Letters"]!["55"]!.GetValue<string>());
        Assert.False(LocalMailbox.Deliver(back, Letter(55, Supply(4))));
        Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), back, Mid));
        Assert.True(CommunitySettings.Read(back).BlockRequests);
    }
}
