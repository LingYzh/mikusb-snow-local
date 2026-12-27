using Google.Protobuf;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.Packet;
using MikuSB.GameServer.Server.Packet.Recv.OnlineLocal;
using MikuSB.Proto;
using System.Reflection;
using Xunit;

namespace MikuSB.GameServer.Tests.OnlineLocal;

public sealed partial class OnlineContracts
{
    private static readonly Dictionary<int, OnlineRequest> Native = typeof(OnlineRequest).Assembly.GetTypes()
        .Where(t => !t.IsAbstract && typeof(OnlineRequest).IsAssignableFrom(t))
        .ToDictionary(t => t.GetCustomAttribute<Opcode>()!.CmdId, t => (OnlineRequest)Activator.CreateInstance(t)!);

    // Nothing in this fixture opens a socket or accesses the live listener.
    private sealed class MemorySessions(params PlayerInstance[] players)
    {
        internal readonly Dictionary<int, PlayerInstance> Active = players.ToDictionary(p => p.Uid);
        internal readonly LocalRooms Rooms = new();
        internal OnlineReply Request(PlayerInstance actor, int opcode, IMessage? body = null) =>
            Native[opcode].Route(Rooms, actor, body?.ToByteArray() ?? [], Active);
        internal OnlineReply Number(PlayerInstance actor, int opcode, ulong value) =>
            Request(actor, opcode, new SimpleUint { Data = value });
        internal void Channel(PlayerInstance actor, uint id) =>
            Assert.Equal((ulong)id, Assert.IsType<SimpleUint>(Number(actor, CmdIds.ReqChangeWorldChannel, id).Body).Data);
    }

    [Fact]
    public void AllSeventeenNativeRoutesDenyMalformedAndUnauthenticatedRequests()
    {
        Assert.Equal(17, Native.Count);
        var peers = new MemorySessions(player);
        var routes = typeof(OnlineRequest).Assembly.GetTypes().Select(t => t.GetCustomAttribute<Opcode>()?.CmdId).ToList();
        foreach (var (id, handler) in Native)
        {
            Assert.Single(routes, cmd => cmd == id);
            Assert.Equal(id + 1, handler.Response);
            var malformed = handler.Route(peers.Rooms, player, [0x80], peers.Active);
            Assert.Empty(malformed.Messages);
            Assert.Equal(handler.Response, malformed.Packet(handler.Response).CmdId);
            Assert.Empty(handler.Route(peers.Rooms, null, [], peers.Active).Messages);
            Assert.Empty(handler.Route(peers.Rooms, player, new byte[8193], peers.Active).Messages);
        }
        peers.Active.Clear();
        var denied = peers.Request(player, CmdIds.ReqOnlineRoom, new ReqOnlineCreateRoom { Onlineid = 108, LineupIndex = 1 });
        Assert.False(Assert.IsType<SimpleBoolean>(denied.Body).Data);
        Assert.Equal(new byte[] { 8, 0 }, denied.Packet(CmdIds.RspOnlineRoom).Body);
        Assert.Equal(0u, Get(23, 3));
    }

    [Fact]
    public void WorldChatFiltersChannelsBlocksAndSpoofedSenderWithoutEcho()
    {
        var peer = fixture.NewPlayer();
        var other = fixture.NewPlayer();
        var sessions = new MemorySessions(player, peer, other);
        var input = new ChatMsg { Sender = 777, ChannelId = 1, Text = "  Hi\n there   ", Profile = new() { Name = "fake" } };
        Assert.Empty(sessions.Request(player, CmdIds.ReqWorldChat, input).Messages);
        sessions.Channel(player, 1);
        sessions.Channel(peer, 1);
        sessions.Channel(other, 2);
        Assert.Equal(0ul, Assert.IsType<SimpleUint>(sessions.Number(player, CmdIds.ReqChangeWorldChannel, 999).Body).Data);
        var output = Assert.Single(sessions.Request(player, CmdIds.ReqWorldChat, input).Messages);
        Assert.Same(peer, output.Target);
        Assert.Equal(CmdIds.NtfWorldChat, output.Opcode);
        var msg = Assert.IsType<ChatMsg>(output.Message);
        Assert.Equal((ulong)player.Uid, msg.Sender);
        Assert.Equal("Hi there", msg.Text);
        Assert.Equal(player.Data.Name, msg.Profile.Name);
        Assert.Equal(1u, msg.ChannelId);
        Assert.Empty(sessions.Request(other, CmdIds.ReqWorldChat, input).Messages);
        var mute = RewardGrant.GetOrCreateAttr(peer, 126, 1);
        mute.Val = 1;
        Assert.Empty(sessions.Request(player, CmdIds.ReqWorldChat, input).Messages);
        mute.Val = 0;
        OfflineState.Write(peer, LocalFriends.Slot, new FriendBook { Blocked = [player.Uid] });
        Assert.Empty(sessions.Request(player, CmdIds.ReqWorldChat, input).Messages);
        Assert.Empty(sessions.Request(peer, CmdIds.ReqWorldChat, input).Messages);
        OfflineState.Clear(peer, LocalFriends.Slot);
        input.Text = new string('a', 101);
        Assert.Empty(sessions.Request(player, CmdIds.ReqWorldChat, input).Messages);
    }

    [Fact]
    public void LocalLobbyRequiresInvitesAndValidatesLeaderLineupMapChatAndExit()
    {
        var invited = fixture.NewPlayer();
        var stranger = fixture.NewPlayer();
        var sessions = new MemorySessions(player, invited, stranger);
        var create = new ReqOnlineCreateRoom { Onlineid = 108, LineupIndex = 1 };
        var made = sessions.Request(player, CmdIds.ReqOnlineRoom, create);
        var room = Assert.IsType<RspOnlineCreateRoom>(made.Body).Roomid;
        Assert.NotEqual(0ul, room);
        Assert.Equal(108u, Get(23, 3));
        Assert.Equal(9231u, Get(23, 6));
        Assert.Equal(room, Assert.IsType<RspOnlineCreateRoom>(sessions.Request(player, CmdIds.ReqOnlineRoom, create).Body).Roomid);
        var accept = new ReqOnlineAccept { Otherid = (uint)player.Uid, Onlineid = 108 };
        Assert.Empty(sessions.Request(stranger, CmdIds.ReqOnlineRoomAccept, accept).Messages);
        var invite = sessions.Number(player, CmdIds.ReqOnlineRoomInvite, (uint)invited.Uid);
        Assert.Same(invited, Assert.Single(invite.Messages).Target);
        Assert.Equal(room, Assert.IsType<NtfOnlineInvite>(invite.Messages[0].Message).RoomId);
        var join = sessions.Request(invited, CmdIds.ReqOnlineRoomAccept, accept);
        Assert.Equal(room, Assert.IsType<RspOnlineCreateRoom>(join.Body).Roomid);
        var info = Assert.IsType<NtfOnlineRoom>(join.Messages.Single(m => m.Target == invited &&
            m.Opcode == CmdIds.NtfOnlineRoomInfo).Message);
        Assert.Equal(2, info.Players.Count);
        Assert.Equal((ulong)player.Uid, info.Players.Single(p => p.Captain).Pid);
        Assert.Equal(2, info.Players.Single(p => p.Captain).Items.Count);
        Assert.Empty(sessions.Number(invited, CmdIds.ReqOnlineRoomExit, (uint)player.Uid).Messages);
        Assert.Empty(sessions.Number(invited, CmdIds.ReqOnlineRoomUpdateMap, 9232).Messages);
        Assert.Empty(sessions.Number(player, CmdIds.ReqOnlineRoomUpdateMap, 9510).Messages);
        Assert.Equal(9231u, Get(23, 6));
        sessions.Request(player, CmdIds.ReqOnlineRoomUpdateMap);
        Assert.Equal(9232u, Get(23, 6));
        Assert.Equal(10ul, Assert.IsType<SimpleUint>(sessions.Number(player, CmdIds.ReqOnlineRoomUpdate, 10).Body).Data);
        Assert.Empty(sessions.Number(player, CmdIds.ReqOnlineRoomUpdate, 999).Messages);
        var chat = new ChatMsg { Recver = room, Text = "room only" };
        Assert.Empty(sessions.Request(stranger, CmdIds.ReqOnlineChat, chat).Messages);
        var meeting = sessions.Request(player, CmdIds.ReqOnlineChat, chat);
        Assert.Equal(2, meeting.Messages.Count);
        Assert.DoesNotContain(meeting.Messages, m => m.Target == stranger);
        RewardGrant.GetOrCreateAttr(invited, 126, 2).Val = 1;
        Assert.Same(player, Assert.Single(sessions.Request(player, CmdIds.ReqOnlineChat, chat).Messages).Target);
        chat.Recver++;
        Assert.Empty(sessions.Request(player, CmdIds.ReqOnlineChat, chat).Messages);
        var kicked = sessions.Number(player, CmdIds.ReqOnlineRoomExit, (uint)invited.Uid);
        Assert.Contains(kicked.Messages, m => m.Target == invited && m.Opcode == CmdIds.NtfOnlineKickout);
        Assert.Empty(sessions.Request(invited, CmdIds.ReqOnlineRoomAccept, accept).Messages);
        sessions.Number(player, CmdIds.ReqOnlineRoomExit, 0);
        Assert.Equal(0u, Get(23, 3));
        Assert.Equal(0u, Get(23, 6));
    }

    [Fact]
    public void RecruitmentRequiresSameChannelValidRoomAndAnUnblockedOffer()
    {
        var participant = fixture.NewPlayer();
        var stranger = fixture.NewPlayer();
        var sessions = new MemorySessions(player, participant, stranger);
        sessions.Channel(player, 1);
        sessions.Channel(participant, 1);
        sessions.Channel(stranger, 2);
        var create = new ReqOnlineCreateRoom { Onlineid = 108, LineupIndex = 1 };
        var room = Assert.IsType<RspOnlineCreateRoom>(sessions.Request(player, CmdIds.ReqOnlineRoom, create).Body);
        var recruit = new ReqOnlineRecruit { RoomId = room.Roomid, OnlineId = 108 };
        var accept = new ReqOnlineChatAccept { Otherid = (uint)player.Uid, Onlineid = 108, Roomid = room.Roomid };
        Assert.Empty(sessions.Request(participant, CmdIds.ReqOnlineRoomChatAccept, accept).Messages);
        var mute = RewardGrant.GetOrCreateAttr(participant, 126, 4);
        mute.Val = 1;
        Assert.Empty(sessions.Request(player, CmdIds.ReqOnlineRecruit, recruit).Messages);
        mute.Val = 0;
        var offered = Assert.Single(sessions.Request(player, CmdIds.ReqOnlineRecruit, recruit).Messages);
        Assert.Same(participant, offered.Target);
        Assert.Equal(room.Roomid, Assert.IsType<NtfOnlineRecruit>(offered.Message).RoomId);
        sessions.Channel(stranger, 1);
        Assert.Empty(sessions.Request(stranger, CmdIds.ReqOnlineRoomChatAccept, accept).Messages);
        accept.Roomid++;
        Assert.Empty(sessions.Request(participant, CmdIds.ReqOnlineRoomChatAccept, accept).Messages);
        accept.Roomid--;
        OfflineState.Write(player, LocalFriends.Slot, new FriendBook { Blocked = [participant.Uid] });
        Assert.Empty(sessions.Request(participant, CmdIds.ReqOnlineRoomChatAccept, accept).Messages);
        OfflineState.Clear(player, LocalFriends.Slot);
        var joined = sessions.Request(participant, CmdIds.ReqOnlineRoomChatAccept, accept);
        Assert.Equal(room.Roomid, Assert.IsType<RspOnlineCreateRoom>(joined.Body).Roomid);
        Assert.Equal(3ul, Assert.IsType<SimpleUint>(sessions.Number(participant, CmdIds.ReqOnlineRoomStart, 3).Body).Data);
        sessions.Active.Remove(player.Uid);
        var remaining = sessions.Number(participant, CmdIds.ReqOnlineRoomReconnect, 0);
        var snapshot = Assert.IsType<NtfOnlineRoom>(remaining.Messages.Single(m => m.Opcode == CmdIds.NtfOnlineRoomInfo).Message);
        Assert.True(Assert.Single(snapshot.Players).Captain);
        Assert.Equal((ulong)participant.Uid, snapshot.Players[0].Pid);
    }

    [Fact]
    public void LobbyReconnectReplacesOnlyTheAuthenticatedSessionAndNeverReopensAnExitedRoom()
    {
        var member = fixture.NewPlayer();
        var sessions = new MemorySessions(player, member);
        var creation = new ReqOnlineCreateRoom { Onlineid = 106, LineupIndex = 1 };
        var room = Assert.IsType<RspOnlineCreateRoom>(sessions.Request(player, CmdIds.ReqOnlineRoom, creation).Body);
        sessions.Number(player, CmdIds.ReqOnlineRoomInvite, (uint)member.Uid);
        var accept = new ReqOnlineAccept { Otherid = (uint)player.Uid, Onlineid = 106 };
        Assert.Equal(room.Roomid, Assert.IsType<RspOnlineCreateRoom>(
            sessions.Request(member, CmdIds.ReqOnlineRoomAccept, accept).Body).Roomid);
        for (uint state = 0; state <= 3; state++)
            Assert.Equal((ulong)state, Assert.IsType<SimpleUint>(
                sessions.Number(member, CmdIds.ReqOnlineRoomStart, state).Body).Data);
        Assert.Empty(sessions.Number(member, CmdIds.ReqOnlineRoomStart, 4).Messages);

        var replacement = fixture.NewPlayer();
        replacement.Data.Uid = replacement.Uid = member.Uid;
        sessions.Active[member.Uid] = replacement;
        Assert.Empty(sessions.Number(member, CmdIds.ReqOnlineRoomReconnect, 1).Messages);
        var reply = sessions.Number(replacement, CmdIds.ReqOnlineRoomReconnect, 2);
        Assert.Equal(0ul, Assert.IsType<SimpleUint>(reply.Body).Data);
        var snapshot = Assert.IsType<NtfOnlineRoom>(reply.Messages.Single(
            msg => msg.Target == replacement && msg.Opcode == CmdIds.NtfOnlineRoomInfo).Message);
        Assert.Equal(room.Roomid, snapshot.RoomId);
        Assert.Equal(3u, snapshot.Players.Single(row => row.Pid == (ulong)member.Uid).Stateflag);
        Assert.DoesNotContain(reply.Messages, msg => msg.Target == member || msg.Opcode == CmdIds.NtfOnlineStart);
        var restored = new OnlineState(replacement, null);
        Assert.Equal(106u, restored.Get(23, 3));
        sessions.Number(replacement, CmdIds.ReqOnlineRoomReconnect, 1);
        Assert.Equal(0u, restored.Get(23, 3));
        Assert.Equal(0u, restored.Get(23, 6));
        Assert.Empty(sessions.Number(replacement, CmdIds.ReqOnlineRoomReconnect, 2).Messages);
        Assert.Empty(sessions.Request(replacement, CmdIds.ReqOnlineRoomAccept, accept).Messages);
        NoCoopParticipation(replacement);
    }

    [Fact]
    public void UnavailableMatchAndDsNeverStartChargeOrSettle()
    {
        var sessions = new MemorySessions(player);
        var create = new ReqOnlineCreateRoom { Onlineid = 113, LineupIndex = 1 };
        var room = Assert.IsType<RspOnlineCreateRoom>(sessions.Request(player, CmdIds.ReqOnlineRoom, create).Body);
        var stamina = player.Data.Vigor;
        var match = sessions.Request(player, CmdIds.ReqMatch, new SimpleBoolean { Data = true });
        Assert.False(Assert.IsType<SimpleBoolean>(match.Body).Data);
        Assert.Equal(1u, Assert.IsType<NtfOnlineState>(Assert.Single(match.Messages).Message).Matchflag);
        var start = sessions.Number(player, CmdIds.ReqOnlineRoomStart, 3);
        Assert.Equal(0ul, Assert.IsType<SimpleUint>(start.Body).Data);
        var ds = sessions.Request(player, CmdIds.ReqRoomStart, new ReqRoomStart { RoomId = room.Roomid, IsReday = true });
        var rejected = Assert.IsType<RspRoomStart>(ds.Body);
        Assert.Empty(rejected.Players);
        Assert.Empty(rejected.Buffinfo);
        Assert.Equal(0u, rejected.Pollingweek);
        Assert.Contains(ds.Messages, m => m.Message is NtfStopRoom { Reason.Length: > 0 });
        var reconnect = sessions.Number(player, CmdIds.ReqOnlineRoomReconnect, 2);
        Assert.Equal(0ul, Assert.IsType<SimpleUint>(reconnect.Body).Data);
        Assert.DoesNotContain(match.Messages.Concat(start.Messages).Concat(ds.Messages).Concat(reconnect.Messages),
            m => m.Opcode is CmdIds.NtfOnlineStart or CmdIds.NtfOnlineOver or CmdIds.NtfRoomReady);
        Assert.Equal(stamina, player.Data.Vigor);
        Assert.Empty(player.InventoryManager.InventoryData.Items);
        Assert.Equal(0u, Get(23, 1));
        sessions.Number(player, CmdIds.ReqOnlineRoomReconnect, 1);
        Assert.Equal(0u, Get(23, 3));
    }

    [Fact]
    public void RanksUseOnlyThisSavesBestTeamAndMemberResults()
    {
        var sessions = new MemorySessions(player, fixture.NewPlayer());
        RankList List(string name) => Assert.IsType<RankList>(sessions.Request(player, CmdIds.ReqRankList,
            new SimpleString { Data = name }).Body);
        RankInfo Query(string name, string member) => Assert.IsType<RankInfo>(sessions.Request(player, CmdIds.ReqRank,
            new StringArray { List = { name, member } }).Body);
        Assert.Empty(List("WorldBoss_Rank_1002").List);
        for (uint i = 1; i <= 3; i++)
        {
            var sid = 1000 + 10 * i;
            Set(179, sid + 1, 1);
            Set(179, sid + 2, i * 100);
            Set(179, sid + 3, i == 2 ? 901u : 902u);
            Set(179, sid + 4, 801);
            Set(179, sid + 6, 1);
            Set(179, sid + 7, 2);
            Set(179, sid + 9, 1000 + i);
        }
        var teams = List("WorldBoss_Rank_1002");
        Assert.Equal(2, teams.List.Count);
        Assert.Equal("0080100902", teams.List[0].MemberName);
        Assert.Equal(300u, teams.List[0].Score);
        Assert.Equal("1003", teams.List[0].Info);
        Assert.Equal(2u, Query(teams.RankName, "0080100901").Rank);
        Assert.Equal(1u, Query("WorldBoss_Rank_2002", player.Uid.ToString()).Rank);
        Assert.Equal(0u, Query("WorldBoss_Rank_2002", "99999").Rank);
        Assert.Empty(List("WorldBoss_Rank_1001").List);
        Set(119, 2020, 213);
        Set(119, 2021, 895);
        Assert.Equal(1108u, Assert.Single(List("OnlineBossCoop_Rank10").List).Score);
        Assert.Empty(List("OnlineBossCoop_Rank9").List);
        Set(118, 5, 34);
        Assert.Equal(34u, Query("RichmanGirlFansRank", "2").Score);
        player.SetStrAttr(51, 0, "1");
        player.SetStrAttr(51, 104 + 247 * 10, "150");
        player.SetStrAttr(51, 104 + 219 * 10, "70");
        Assert.Equal(220u, Query("BossChallenge_Rank1", player.Uid.ToString()).Score);
        Set(18, 1, 11);
        Set(18, 2, 2);
        player.SetStrAttr(26, 104 + 3501 * 10, "720");
        player.SetStrAttr(26, 104 + 3521 * 10, "240");
        player.SetStrAttr(26, 104 + 3531 * 10, "510");
        Assert.Equal(720u, Query("SeasonBossChallenge_Rank19", player.Uid.ToString()).Score);
        Assert.Equal(750u, Query("SeasonBossChallenge_Rank20", player.Uid.ToString()).Score);
        Assert.Empty(List("SeasonBossChallenge_Rank18").List);
        Assert.Empty(List("unknown").List);
    }

    [Fact]
    public async Task PartyLobbyAppliesTutorialAndSelectedMapInSeparateMapUpdate()
    {
        var local = new MemorySessions(player);
        var room = new ReqOnlineCreateRoom { Onlineid = 105, LineupIndex = 10 };
        local.Request(player, CmdIds.ReqOnlineRoom, room);
        await Send("PartyLogic_CheckFirstSign", new { nId = 105, nTeach = 1 });
        local.Request(player, CmdIds.ReqOnlineRoomUpdateMap);
        Assert.Equal(9632u, Get(23, 6));
        await Send("PartyLogic_SetFirstSign", new { nId = 105 });
        local.Request(player, CmdIds.ReqOnlineRoomUpdateMap);
        Assert.Contains(Get(23, 6), new uint[] { 9626, 9634 });
        local.Number(player, CmdIds.ReqOnlineRoomExit, 0);
        room.Onlineid = 124;
        local.Request(player, CmdIds.ReqOnlineRoom, room);
        await Send("PartyLogic_SetRandomMapId", new { nId = 124, nSingle = 1, tbMapId = new[] { 9606 } });
        local.Request(player, CmdIds.ReqOnlineRoomUpdateMap);
        Assert.Equal(9606u, Get(23, 6));
        Assert.Empty(local.Number(player, CmdIds.ReqOnlineRoomUpdateMap, 9611).Messages);
        Assert.Equal(9606u, Get(23, 6));
    }
}
