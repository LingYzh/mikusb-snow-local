using System.Text.Json.Nodes;
using Google.Protobuf;
using MikuSB.Database;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.Community;
using MikuSB.GameServer.Server.Packet.Recv.Friend;
using MikuSB.GameServer.Server.Packet.Recv.LocalCommunity;
using MikuSB.GameServer.Server.Packet.Recv.Mail;
using MikuSB.Proto;
using MikuSB.TcpSharp;
using MikuSB.Util;
using Xunit;

namespace MikuSB.GameServer.Tests.Community;

public sealed partial class CommunityTests
{
    [Fact]
    public void Channel_switch_failure_keeps_prior_settings_and_returns_no_sync()
    {
        RewardGrant.GetOrCreateAttr(owner, 126, 2).Val = 1;
        db.Deleteable<PlayerGameData>().Where(d => d.Uid == owner.Uid).ExecuteCommand();
        var result = new CommunityActions().Apply(owner, "Chat_BlockSettings", JsonNode.Parse("[1,0,1,1]"));
        Assert.Null(result.Sync);
        Assert.NotNull(result.Payload["sErr"]);
        var original = Assert.Single(owner.Data.Attrs, a => a.Gid == 126);
        Assert.Equal((2u, 1u), (original.Sid, original.Val));
    }

    [Fact]
    public async Task Denials_carry_a_present_zero_and_account_rejection_uses_the_login_required_code()
    {
        var record = new HandlerReqRecord();
        var negative = record.Receipt(await record.Reply(owner.Connection!, Text("unsupported")));
        Assert.Equal(CmdIds.RspRecord, negative.CmdId);
        Assert.Equal(new byte[] { 8, 0 }, negative.Body);
        Assert.False(SimpleBoolean.Parser.ParseFrom(negative.Body).Data);
        var mail = new HandlerReqMailAttachment();
        var missing = mail.Receipt(await mail.Reply(owner.Connection!, Id(Mid)));
        Assert.NotEmpty(missing.Body);
        Assert.Equal(0ul, SimpleUint.Parser.ParseFrom(missing.Body).Data);
        var denied = Assert.IsType<AccountInfo>(await new HandlerReqAccountInfo().Reply(Connect(), []));
        Assert.Equal(301u, Assert.Single(denied.ErrorInfo));
        Assert.Equal(0ul, denied.Pid);
        Assert.Equal("", denied.Account);
    }

    [Fact]
    public async Task Damaged_private_rows_do_not_break_login_or_turn_into_reset_ledgers()
    {
        owner.SetStrAttr(OfflineState.ServerGroup, LocalFriends.Slot, """{"Friends":null}""");
        owner.SetStrAttr(OfflineState.ServerGroup, CommunitySettings.Slot, """{"Roster":null}""");
        owner.SetStrAttr(OfflineState.ServerGroup, 402, """{"Letters":null}""");
        owner.SetStrAttr(OfflineState.ServerGroup, CommunityActions.Slot, "{");
        var original = owner.Data.StrAttrs.Select(s => s.Val).ToArray();
        Assert.Single(LocalFriends.Contacts(owner).List);
        Assert.False(OfflineFriendVigor.HasLocalFriend(owner));
        Assert.Empty(OfflineFriendVigor.Status(owner, today).List);
        Assert.False(LocalMailbox.Deliver(owner, Letter(Mid, Supply(1))));
        Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), owner, Mid));
        Assert.Equal(0ul, await Number(new HandlerReqAddFriendReq(), owner, (ulong)NewPlayer().Uid));
        Assert.False(await Bool(new HandlerReqSetNewGuide(), owner, Id(1)));
        Assert.Empty(owner.ToPlayerProto().MailBox);
        await CommunityLogin.Sync(owner.Connection!);
        var logs = new CommunityActions();
        Assert.NotNull(logs.Apply(owner, "FavMailLog", JsonNode.Parse("""{"tbLog":{"AnimePlay":[1,"x",1]}}""")).Payload["sErr"]);
        Assert.Equal(original, owner.Data.StrAttrs.Select(s => s.Val));
    }

    [Fact]
    public async Task Actual_limit_is_taken_from_the_matching_level_and_counts_the_configured_server_friend()
    {
        var path = ConfigManager.Config.Path.ResourcePath;
        try
        {
            var root = Directory.CreateDirectory(Path.Combine(folder.FullName, "player"));
            File.WriteAllText(Path.Combine(root.FullName, "levels.json"), """[{"Level":35,"MaxFriends":2}]""");
            ConfigManager.Config.Path.ResourcePath = folder.FullName;
            var first = NewPlayer();
            var second = NewPlayer();
            await Befriend(owner, first);
            Assert.Equal(0ul, await Number(new HandlerReqAddFriendReq(), owner, (ulong)second.Uid));
            Assert.DoesNotContain(owner.Uid, LocalFriends.Book(second).Incoming);
            Assert.Equal(0ul, await Number(new HandlerReqAddFriendReq(), second, (ulong)owner.Uid));
            Assert.DoesNotContain(second.Uid, LocalFriends.Book(owner).Incoming);
        }
        finally { ConfigManager.Config.Path.ResourcePath = path; }
    }

    [Fact]
    public async Task The_request_body_never_controls_what_a_mail_grants_and_currency_overflow_leaves_it_claimable()
    {
        Assert.True(LocalMailbox.Deliver(owner, Letter(Mid, Silver(8), Supply(2))));
        RewardGrant.GetOrCreateAttr(owner, 1, 7).Val = uint.MaxValue - 7;
        Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), owner, Mid));
        Assert.Equal(uint.MaxValue - 7, RewardGrant.GetOrCreateAttr(owner, 1, 7).Val);
        Assert.Empty(owner.InventoryManager.InventoryData.Items);
        Assert.Equal(MailStat.New, Assert.Single(LocalMailbox.Visible(owner)).Stat);
        RewardGrant.GetOrCreateAttr(owner, 1, 7).Val = 0;
        var forged = Letter(Mid, Silver(900), Supply(999));
        var response = await Reply<SimpleUint>(new HandlerReqMailAttachment(), owner, forged.ToByteArray());
        Assert.Equal(Mid, response.Data);
        Assert.Equal(8u, RewardGrant.GetOrCreateAttr(owner, 1, 7).Val);
        Assert.Equal(2u, Assert.Single(owner.InventoryManager.InventoryData.Items.Values).ItemCount);
    }

    [Fact]
    public void Pending_login_prevents_an_older_detached_session_from_taking_over()
    {
        var registry = new LocalReconnect.SessionRegistry();
        var old = owner.Connection!;
        var request = ResumeRequest(old);
        registry.Register(old);
        registry.Detach(old, false, _ => true, 10);
        old.IsOnline = false;
        var newer = Connect();
        newer.State = SessionStateEnum.WAITING_FOR_LOGIN;
        newer.Player = new PlayerInstance(owner.Data) { Uid = owner.Uid };
        lock (SocketListener.Connections) SocketListener.Connections.Add(-101, newer);
        try
        {
            Assert.Null(registry.Resume(Connect(), request, 11));
            Assert.Same(old, owner.Connection);
        }
        finally { lock (SocketListener.Connections) SocketListener.Connections.Remove(-101); }
    }

    [Fact]
    public async Task A_disconnected_or_stale_connection_cannot_mutate_either_profile_or_mail()
    {
        var old = owner.Connection!;
        Assert.True(LocalMailbox.Deliver(owner, Letter(Mid, Supply(1))));
        var current = Connect(owner);
        var handler = new HandlerReqMailAttachment();
        Assert.Equal(0ul, Assert.IsType<SimpleUint>(await handler.Reply(old, Id(Mid))).Data);
        current.IsOnline = false;
        Assert.Equal(0ul, Assert.IsType<SimpleUint>(await handler.Reply(current, Id(Mid))).Data);
        Assert.False(Assert.IsType<SimpleBoolean>(await new HandlerReqResign().Reply(current, Text("new"))).Data);
        Assert.Equal(MailStat.New, Assert.Single(LocalMailbox.Visible(owner)).Stat);
        Assert.Empty(owner.InventoryManager.InventoryData.Items);
        Assert.NotEqual("new", owner.Data.Signature);
    }
}
