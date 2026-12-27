using Google.Protobuf;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Festival;
using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server.CallGS.Handlers.DreamCard;
using MikuSB.GameServer.Server.CallGS.Handlers.VirCapture;
using MikuSB.GameServer.Server.Packet.Recv.OnlineLocal;
using MikuSB.Proto;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace MikuSB.GameServer.Tests.OnlineLocal;

public sealed partial class OnlineContracts
{
    [Fact]
    public void SoloLobbySurvivesOtherTrafficUntilCancelExitOrReconnectExpiry()
    {
        long now = 10;
        var rooms = new LocalRooms(() => now);
        var other = fixture.NewPlayer();
        var active = new Dictionary<int, PlayerInstance> { [player.Uid] = player, [other.Uid] = other };
        OnlineReply Ask(int cmd, IMessage? data = null, PlayerInstance? who = null) =>
            Native[cmd].Route(rooms, who ?? player, data?.ToByteArray() ?? [], active);
        var create = new ReqOnlineCreateRoom { Onlineid = 106, LineupIndex = 1 };
        var confirm = new SimpleUint { Data = 2 };
        var cancel = new SimpleUint { Data = 1 };
        ulong Enter() => Assert.IsType<RspOnlineCreateRoom>(Ask(CmdIds.ReqOnlineRoom, create).Body).Roomid;
        void Disconnect()
        {
            active.Remove(player.Uid);
            Ask(CmdIds.ReqChangeWorldChannel, cancel, other);
            active[player.Uid] = player;
            Set(23, 3, 0);
            Set(23, 6, 0);
        }
        var room = Enter();
        var level = Get(23, 6);
        Assert.NotEqual(0u, level);
        Ask(CmdIds.ReqOnlineRoomStart, confirm);
        Assert.Single(Ask(CmdIds.ReqOnlineRoomInvite, new SimpleUint { Data = (uint)other.Uid }).Messages);
        Disconnect();
        now += LocalReconnect.SessionRegistry.LifetimeMs - 1;
        var back = Ask(CmdIds.ReqOnlineRoomReconnect, confirm);
        Assert.Equal(0ul, Assert.IsType<SimpleUint>(back.Body).Data);
        var info = Assert.Single(back.Messages.Select(m => m.Message).OfType<NtfOnlineRoom>());
        Assert.Equal(room, info.RoomId);
        Assert.Equal(2u, Assert.Single(info.Players).Stateflag);
        Assert.Equal(106u, Get(23, 3));
        Assert.Equal(level, Get(23, 6));
        Assert.Empty(Ask(CmdIds.ReqOnlineRoomAccept, new ReqOnlineAccept
            { Onlineid = 106, Otherid = (uint)player.Uid }, other).Messages);
        Disconnect();
        Assert.Equal(room, Enter());
        Assert.Equal(level, Get(23, 6));
        Set(23, 6, 0);
        Assert.Equal(room, Enter());
        Assert.Equal(level, Get(23, 6));
        Disconnect();
        now += LocalReconnect.SessionRegistry.LifetimeMs;
        Assert.Empty(Ask(CmdIds.ReqOnlineRoomReconnect, confirm).Messages);
        Assert.NotEqual(room, Enter());
        Disconnect();
        Ask(CmdIds.ReqOnlineRoomReconnect, cancel);
        Assert.Empty(Ask(CmdIds.ReqOnlineRoomReconnect, confirm).Messages);
        Enter();
        Disconnect();
        Ask(CmdIds.ReqOnlineRoomExit);
        Assert.Empty(Ask(CmdIds.ReqOnlineRoomReconnect).Messages);
        NoCoopParticipation(player);
    }

    [Fact]
    public void MatchCancellationAndUnavailableRoomStartKeepRealLobbyState()
    {
        var other = fixture.NewPlayer();
        var sessions = new MemorySessions(player, other);
        var room = Assert.IsType<RspOnlineCreateRoom>(sessions.Request(player, CmdIds.ReqOnlineRoom,
            new ReqOnlineCreateRoom { Onlineid = 106, LineupIndex = 1 }).Body);
        foreach (var enabled in new[] { true, false })
        {
            var response = sessions.Request(player, CmdIds.ReqMatch, new SimpleBoolean { Data = enabled });
            Assert.False(SimpleBoolean.Parser.ParseFrom(response.Packet(CmdIds.RspMatch).Body).Data);
            var state = Assert.IsType<NtfOnlineState>(Assert.Single(response.Messages).Message);
            Assert.Equal(1u, state.Matchflag);
            Assert.Equal(room.Roomid, state.RoomId);
            Assert.Equal((ulong)player.Uid, Assert.Single(state.Players));
        }
        var start = new ReqRoomStart { RoomId = room.Roomid, IsReday = true };
        Assert.Empty(sessions.Request(other, CmdIds.ReqRoomStart, start).Messages);
        sessions.Number(player, CmdIds.ReqOnlineRoomStart, 2);
        var denied = sessions.Request(player, CmdIds.ReqRoomStart, start);
        Assert.Equal(new byte[] { 0x18, 0 }, denied.Packet(CmdIds.RspRoomStart).Body);
        var ds = RspRoomStart.Parser.ParseFrom(denied.Packet(CmdIds.RspRoomStart).Body);
        Assert.Empty(ds.Players);
        Assert.Empty(ds.Buffinfo);
        Assert.Equal(0u, ds.Pollingweek);
        Assert.Equal(room.Roomid, Assert.Single(denied.Messages.Select(m => m.Message).OfType<NtfStopRoom>()).RoomId);
        var snapshot = Assert.Single(denied.Messages.Select(m => m.Message).OfType<NtfOnlineState>());
        Assert.Equal(0u, Assert.Single(snapshot.Stateflag));
        Assert.DoesNotContain(denied.Messages, m => m.Target == other ||
            m.Opcode is CmdIds.NtfRoomReady or CmdIds.NtfOnlineStart or CmdIds.NtfOnlineOver);
        NoCoopParticipation(player);
    }

    [Fact]
    public void EmptyRanksAreDecodableByUEWithoutInventingAnEntry()
    {
        var session = new MemorySessions(player);
        var query = session.Request(player, CmdIds.ReqRank, new StringArray { List = { "quest_series1", "1" } });
        var bytes = query.Packet(CmdIds.RspRank).Body;
        Assert.Equal(new byte[] { 8, 0 }, bytes);
        Assert.Equal(new RankInfo(), RankInfo.Parser.ParseFrom(bytes));
        var invalid = session.Request(player, CmdIds.ReqRankList, new SimpleString());
        Assert.Equal(new byte[] { 10, 0 }, invalid.Packet(CmdIds.RspRankList).Body);
        var valid = session.Request(player, CmdIds.ReqRankList, new SimpleString { Data = "VirCapture_Rank17" });
        var list = RankList.Parser.ParseFrom(valid.Packet(CmdIds.RspRankList).Body);
        Assert.Equal("VirCapture_Rank17", list.RankName);
        Assert.Empty(list.List);
    }

    [Fact]
    public async Task TrainingReplayIsBoundToTheIssuedModeAndCannotCancelANewRun()
    {
        const string enter = "OnlineTraining_EnterLevel", settle = "OnlineTraining_LevelSettlement",
            fail = "OnlineTraining_LevelFail";
        var entry = new { nID = 9502, nOnlineId = 95, nTeamID = 1 };
        var seed = (await Send(enter, entry)).Number("nSeed");
        var report = new { entry.nID, nSeed = seed, nDestructibleNum = 3, tbKill = new[] { 1, 2 } };
        await Rejected(settle, new { entry.nID, nSeed = seed, bSuccess = false });
        await Rejected(settle, new { entry.nID, nSeed = seed, bFail = true });
        await Rejected(settle, new { entry.nID, nSeed = seed, nOnlineId = 96 });
        await Rejected(fail, new { entry.nID, nOnlineId = 96 });
        var paid = await Send(settle, report);
        Assert.Equal(2, paid[0]!.AsArray().Count);
        for (var i = 0; i < 5; i++)
        {
            var retry = await Send(settle, new { report.nSeed, report.tbKill, report.nID, report.nDestructibleNum });
            Assert.True(JsonNode.DeepEquals(paid, retry));
            Assert.Null(sync);
        }
        await Rejected(settle, report with { nDestructibleNum = 4 });
        await Rejected(settle, report with { tbKill = [1, 3] });
        await Rejected(fail, new { entry.nID });
        var next = (await Send(enter, entry with { nOnlineId = 96 })).Number("nSeed");
        Assert.NotEqual(seed, next);
        await Rejected(settle, report);
        await Rejected(fail, new { entry.nID, nSeed = seed });
        Assert.Null((await Send(fail, new { entry.nID }))["sErr"]);
        await Rejected(settle, report with { nSeed = next });
        Assert.Equal(1u, Get(24, 9502));
        Assert.Equal(20u, Get(1, 5));
        Assert.Equal(2000u, Get(1, 7));
        NoCoopParticipation(player);
    }

    [Fact]
    public async Task TrialAndHistoricalDreamRanksRequireTheMatchingSettledResult()
    {
        var session = new MemorySessions(player);
        RankList List(string name) => Assert.IsType<RankList>(session.Request(player,
            CmdIds.ReqRankList, new SimpleString { Data = name }).Body);
        RankInfo Query(string name) => Assert.IsType<RankInfo>(session.Request(player,
            CmdIds.ReqRank, new StringArray { List = { name, player.Uid.ToString() } }).Body);
        const string trial = "VirCapture_Rank17";
        var capture = new CaptureBattles();
        Set(128, 3, 15);
        Set(128, 6, 17);
        var start = await capture.Execute(player, "VirCaptureTrial_EnterLevel",
            JsonSerializer.SerializeToNode(new { nID = 820, nTeamID = 1 }));
        Assert.Empty(List(trial).List);
        var args = new { nID = 820, nSeed = start.Payload.Number("nSeed"), tbKill = new[] { 10, 20 } };
        var result = await capture.Execute(player, "VirCaptureTrial_LevelSettlement", JsonSerializer.SerializeToNode(args));
        Assert.Equal(1000u, result.Payload.Number("nScore"));
        Assert.Equal(1000u, Assert.Single(List(trial).List).Score);
        Assert.Equal(1u, Query(trial).Rank);
        Assert.Empty(List("VirCapture_Rank16").List);
        Assert.Empty(List("VirCapture_Rank017").List);
        Set(128, 7, 1001);
        Assert.Empty(List(trial).List);
        Set(128, 7, 1000);
        Assert.Equal(1000u, Assert.Single(OnlineRanks.List(RestoreAttributes(player), trial).List).Score);

        var festival = new FestivalPlayer(player, new NtfSyncPlayer());
        foreach (var level in new[] { 21, 24, 27, 30 })
        {
            var period = (uint)(level - 18) / 3;
            var selected = DreamCardPeriods.Open(festival,
                new JsonObject { ["nOfflinePeriod"] = period }, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            Assert.NotNull(selected);
            Assert.Equal(period, selected.Number("nId"));
            Assert.False(DreamCardPeriods.Matches(festival, 2, level == 30 ? 21u : (uint)level + 3));
            var request = DreamCard_EnterLevel.Start(festival,
                JsonSerializer.SerializeToNode(new { nID = level, nType = 2, nDiff = 1 })!.AsObject())!;
            request["nScore"] = (uint)level * 1000;
            Assert.Null(DreamCard_LevelSettlement.HandleSettlement(player, request).Response["sErr"]);
        }
        Assert.Equal(4u, Get(152, 0));
        for (var period = 1; period <= 4; period++)
        {
            var level = 18 + 3 * period;
            var name = $"DreamCard_Rank{period}_{level}";
            Assert.Equal((uint)level * 1000, Assert.Single(List(name).List).Score);
            Assert.Equal(1u, Query(name).Rank);
            Assert.Empty(List($"DreamCard_Rank{period}_{level + 3}").List);
        }
    }

    [Fact]
    public async Task BrokenWorldRecordsDoNotRebuildRanksOrRewards()
    {
        for (uint i = 1; i <= 3; i++)
        {
            var slot = 1000 + i * 10;
            Set(179, slot + 1, i);
            Set(179, slot + 2, i == 1 ? 500_000_001u : 100_000_000u);
            Set(179, slot + 3, i == 1 ? 901u : i == 2 ? 0u : 100_001u);
            Set(179, slot + 6, 1);
            Set(179, slot + 7, 2);
        }
        await Send("WorldBossLogic_CheckOpen");
        Assert.Equal(0u, Get(7, 21015));
        Assert.Equal(0u, Get(7, 21018));
        Assert.Empty(OnlineRanks.List(player, "WorldBoss_Rank_1002").List);
        Assert.Empty(OnlineRanks.List(player, "WorldBoss_Rank_2002").List);
        Assert.Equal(100u, OnlineLogin.WorldDamage(player, "WorldBoss_Global_2511"));
        Assert.Equal(3u, Get(179, 1031));
    }

    [Fact]
    public async Task ConfirmedPersonalRewardsRecoverWithoutCreatingWorldRankMail()
    {
        AddTemplate(5, 29, 18, 1);
        var enter = new { nID = 1, nActID = 2, nLevelID = 2511, nTeamID = 1 };
        var seed = (await Send("WorldBossLogic_EnterLevel", enter)).Number("nSeed");
        await Send("WorldBossLogic_LevelSettlement", new { enter.nID, enter.nActID, enter.nLevelID, enter.nTeamID,
            nSeed = seed, nDamageNum = 32_500_000 });
        await Send("WorldBossLogic_CheckOpen");
        Assert.Equal(0u, Get(7, 21015));
        await Send("WorldBossLogic_Record", new { enter.nID, enter.nActID, enter.nLevelID, nSeed = seed, bRecord = true });
        Set(7, 21015, 0);
        await Send("WorldBossLogic_CheckOpen");
        Assert.Equal(60_000_000u, Get(7, 21015));
        Set(7, 21015, 0);
        var request = new { tbTaskID = new[] { 21015, 21015, 21009 } };
        Assert.Single((await Send("WorldBossLogic_GetReward", request))["tbAward"]!.AsArray());
        Assert.Empty((await Send("WorldBossLogic_GetReward", request))["tbAward"]!.AsArray());
        var owned = Assert.Single(player.InventoryManager.InventoryData.Items.Values).ItemCount;
        foreach (var flag in new[] { 0u, 1u, 2u })
        {
            Set(181, 1002, flag);
            await Rejected("WorldBossLogic_CheckReward", new { tbID = new[] { 1002 }, Rank = 1, TopN = 10 });
            Assert.Equal(flag, Get(181, 1002));
            Assert.Equal(owned, Assert.Single(player.InventoryManager.InventoryData.Items.Values).ItemCount);
        }
    }
}
