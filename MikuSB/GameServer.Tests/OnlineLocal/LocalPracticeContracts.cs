using Google.Protobuf;
using MikuSB.Database;
using MikuSB.Database.Character;
using MikuSB.Database.Inventory;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server;
using MikuSB.GameServer.Server.Packet.Recv.OnlineLocal;
using MikuSB.Proto;
using SqlSugar;
using System.Text.Json.Nodes;
using Xunit;

namespace MikuSB.GameServer.Tests.OnlineLocal;

public sealed partial class OnlineContracts
{
    private static void AdvertisePractice(PlayerInstance actor, bool boss = true)
    {
        var response = new JsonObject();
        LocalPractice.Advertise(actor, new JsonObject
        {
            ["nLocalPracticeVersion"] = 1u, ["nLocalBossVersion"] = boss ? 1u : 0u
        }, response);
        Assert.Equal(60208u, response["tbLocalTraining"].Number("nID"));
        Assert.Equal(boss, LocalPractice.Supports(actor, boss: true));
    }

    private static JsonNode RoomOffer(OnlineReply reply, string reason)
    {
        var notice = Assert.Single(reply.Messages.Select(m => m.Message).OfType<NtfCallScript>());
        Assert.Equal("OnlineActivity_Request", notice.Api);
        var data = JsonNode.Parse(notice.Arg)!["tbLocalRoom"]!;
        Assert.Equal(reason, data["sFrom"]!.GetValue<string>());
        Assert.Equal(60208u, data.Number("nID"));
        return data;
    }

    [Fact]
    public async Task CurrentTutorialRequiresNativeTrialSlotAndAnExitedLobbyThenPaysOnlyOnce()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.True(LocalPractice.Available(now));
        Assert.False(LocalPractice.Available(new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero)));
        Assert.False(LocalPractice.Available(new DateTimeOffset(2100, 1, 1, 0, 0, 0, TimeSpan.Zero)));
        var enter = new { nOnlineId = 106, nID = 60208, nTeamID = 9 };
        const string start = "OnlineTraining_EnterLevel", settle = "OnlineTraining_LevelSettlement";
        await Rejected(start, enter);
        var supported = await Send("OnlineActivity_Request", new { nLocalPracticeVersion = 1 });
        Assert.Equal(106u, supported["tbLocalTraining"].Number("nOnlineId"));
        Assert.Null(supported["bLocalBoss"]);
        Assert.False(LocalPractice.Supports(player, boss: true));
        Assert.False(player.LineupManager.LineupData.LineupInfo.ContainsKey(9));
        await Rejected(start, enter with { nTeamID = 1 });
        await Rejected(start, enter with { nOnlineId = 107 });
        await Rejected(start, enter with { nID = 9200 });
        await Rejected(start, enter with { nID = 9502 });
        var session = new MemorySessions(player);
        var create = new ReqOnlineCreateRoom { Onlineid = 106, LineupIndex = 10 };
        var room = Assert.IsType<RspOnlineCreateRoom>(session.Request(player, CmdIds.ReqOnlineRoom, create).Body);
        var stamina = player.Data.Vigor;
        var match = session.Request(player, CmdIds.ReqMatch, new SimpleBoolean { Data = true });
        Assert.False(Assert.IsType<SimpleBoolean>(match.Body).Data);
        Assert.Equal(room.Roomid, RoomOffer(match, "match")["nRoom"]!.GetValue<ulong>());
        Assert.DoesNotContain(session.Request(player, CmdIds.ReqMatch, new SimpleBoolean()).Messages,
            m => m.Opcode == CmdIds.NtfScript);
        var ready = session.Number(player, CmdIds.ReqOnlineRoomStart, 3);
        Assert.Equal(0ul, Assert.IsType<SimpleUint>(ready.Body).Data);
        Assert.True(RoomOffer(ready, "ready")["bSolo"]!.GetValue<bool>());
        var req = new ReqRoomStart { RoomId = room.Roomid, IsReday = true };
        var stopped = session.Request(player, CmdIds.ReqRoomStart, req);
        Assert.Equal(new byte[] { 24, 0 }, stopped.Packet(CmdIds.RspRoomStart).Body);
        Assert.True(RoomOffer(stopped, "room")["bSolo"]!.GetValue<bool>());
        Assert.Contains(stopped.Messages, m => m.Message is NtfStopRoom { Reason.Length: > 0 });
        Assert.DoesNotContain(match.Messages.Concat(ready.Messages).Concat(stopped.Messages),
            m => m.Opcode is CmdIds.NtfOnlineStart or CmdIds.NtfOnlineOver or CmdIds.NtfRoomReady);
        req.IsReday = false;
        Assert.DoesNotContain(session.Request(player, CmdIds.ReqRoomStart, req).Messages,
            m => m.Opcode == CmdIds.NtfScript);
        await Rejected(start, enter);
        session.Number(player, CmdIds.ReqOnlineRoomExit, 0);
        Assert.Empty(session.Request(player, CmdIds.ReqRoomStart, req).Messages);
        var seed = (await Send(start, enter)).Number("nSeed");
        Assert.NotEqual(0u, seed);
        var report = new { enter.nID, nSeed = seed, nDestructibleNum = 2 };
        await Send("OnlineTraining_LevelFail", new { enter.nID });
        await Rejected(settle, report);
        var next = (await Send(start, enter)).Number("nSeed");
        await Rejected(settle, report);
        await Rejected(settle, new { enter.nID, nSeed = next, bWin = false });
        report = report with { nSeed = next };
        var receipt = await Send(settle, report);
        Assert.Equal(2, receipt[0]!.AsArray().Count);
        Assert.True(JsonNode.DeepEquals(receipt, await Send(settle, report)));
        Assert.Null(sync);
        await Rejected(settle, report with { nDestructibleNum = 3 });
        next = (await Send(start, enter)).Number("nSeed");
        Assert.Empty((await Send(settle, report with { nSeed = next }))[0]!.AsArray());
        Assert.Equal(2u, Get(24, 60208));
        Assert.Equal(20u, Get(1, 5));
        Assert.Equal(2000u, Get(1, 7));
        Assert.Equal(stamina, player.Data.Vigor);
        NoCoopParticipation(player);
    }

    [Fact]
    public async Task MatchingJoinsTwoConsentingLocalCaptainsAndRespectsCancelExpiryAndBlocklists()
    {
        var peer = fixture.NewPlayer();
        AdvertisePractice(player);
        AdvertisePractice(peer);
        var active = new Dictionary<int, PlayerInstance> { [player.Uid] = player, [peer.Uid] = peer };
        long now = 1000;
        var rooms = new LocalRooms(() => now);
        OnlineReply Ask(PlayerInstance who, int cmd, IMessage body) => Native[cmd].Route(rooms, who, body.ToByteArray(), active);
        OnlineReply Match(PlayerInstance who, bool enabled = true) =>
            Ask(who, CmdIds.ReqMatch, new SimpleBoolean { Data = enabled });
        ulong Open(PlayerInstance who) => Assert.IsType<RspOnlineCreateRoom>(Ask(who, CmdIds.ReqOnlineRoom,
            new ReqOnlineCreateRoom { Onlineid = 106, LineupIndex = 10 }).Body).Roomid;
        var first = Open(player);
        var second = Open(peer);
        Assert.NotEqual(first, second);
        Assert.Equal(120u, RoomOffer(Match(player), "wait").Number("nWait"));
        now += 119999;
        var repeated = Match(player);
        Assert.True(Assert.IsType<SimpleBoolean>(repeated.Body).Data);
        Assert.Single(repeated.Messages);
        now++;
        Assert.Equal(120u, RoomOffer(Match(peer), "wait").Number("nWait"));
        Assert.False(Assert.IsType<SimpleBoolean>(Match(peer, false).Body).Data);
        OfflineState.Write(player, LocalFriends.Slot, new FriendBook { Blocked = [peer.Uid] });
        RoomOffer(Match(peer), "match");
        OfflineState.Clear(player, LocalFriends.Slot);
        Ask(peer, CmdIds.ReqOnlineRoomUpdateMap, new SimpleUint { Data = 60201 });
        RoomOffer(Match(player), "match");
        Ask(peer, CmdIds.ReqOnlineRoomUpdateMap, new SimpleUint { Data = 60200 });
        RoomOffer(Match(peer), "wait");
        AdvertisePractice(peer);
        RoomOffer(Match(player), "wait");
        Match(player, false);
        Ask(peer, CmdIds.ReqOnlineRoomExit, new SimpleUint());
        RoomOffer(Match(player), "match");
        var replacement = Open(peer);
        Assert.NotEqual(second, replacement);
        var replies = await Task.WhenAll(Task.Run(() => Match(player)), Task.Run(() => Match(peer)));
        var waiting = Assert.Single(replies, r => Assert.IsType<SimpleBoolean>(r.Body).Data);
        Assert.Equal(2u, Assert.Single(waiting.Messages.Select(m => m.Message).OfType<NtfOnlineState>()).Matchflag);
        var joined = Assert.Single(replies, r => !Assert.IsType<SimpleBoolean>(r.Body).Data);
        var snapshots = joined.Messages.Select(m => m.Message).OfType<NtfOnlineRoom>().ToArray();
        Assert.Equal(2, snapshots.Length);
        Assert.Equal(snapshots[0].RoomId, snapshots[1].RoomId);
        Assert.Equal(2, snapshots[0].Players.Count);
        Assert.False(snapshots[0].Bmatch);
        var leader = Assert.Single(snapshots[0].Players, p => p.Captain);
        var ready = Ask(active[(int)leader.Pid], CmdIds.ReqOnlineRoomStart, new SimpleUint { Data = 3 });
        Assert.False(RoomOffer(ready, "ready")["bSolo"]!.GetValue<bool>());
        Assert.DoesNotContain(joined.Messages.Concat(ready.Messages), m => m.Opcode is
            CmdIds.NtfOnlineStart or CmdIds.NtfRoomReady or CmdIds.NtfOnlineOver);
        Ask(peer, CmdIds.ReqOnlineRoomExit, new SimpleUint());
        Assert.Equal(0u, new OnlineState(peer, null).Get(23, 3));
        RoomOffer(Match(player), "match");
        NoCoopParticipation(player);
        NoCoopParticipation(peer);
    }

    private async Task RecordPersonal(uint damage)
    {
        var begin = new { nID = 1, nActID = 2, nLevelID = 2511, nTeamID = 1, bLocalPersonal = true };
        var token = (await Send("WorldBossLogic_EnterLevel", begin)).Number("nSeed");
        Assert.NotEqual(0u, token);
        var result = new { begin.nID, begin.nActID, begin.nLevelID, begin.nTeamID, nSeed = token, nDamageNum = damage };
        Assert.Null((await Send("WorldBossLogic_LevelSettlement", result))["sErr"]);
        Assert.Equal(damage, (await Send("WorldBossLogic_LevelSettlement", result)).Number("nDamageNum"));
        await Rejected("WorldBossLogic_LevelFail", result);
        await Rejected("WorldBossLogic_LevelSettlement", result with { nDamageNum = damage + 1 });
        var record = new { begin.nID, begin.nActID, begin.nLevelID, nSeed = token, bRecord = true };
        Assert.True((await Send("WorldBossLogic_Record", record))["bRecord"]!.GetValue<bool>());
        await Rejected("WorldBossLogic_Record", record);
    }

    [Fact]
    public async Task PersonalBoardChecksOnlyConfirmedScoresAndRejectsStaleOrReplayedSelections()
    {
        var now = DateTimeOffset.UtcNow;
        var entry = new { nID = 1, nActID = 2, nLevelID = 2511, nTeamID = 1, bLocalPersonal = true };
        var check = new { bLocalPersonal = true, nID = 1, nActID = 2, tbID = new[] { 2002 } };
        var options = () => LocalBossRewards.Options(player, "boss", now).ToArray();
        AddTemplate(5, 29, 18, 1);
        Assert.Equal(6, options().Length);
        Assert.Empty(LocalBossRewards.Options(player, "bad", now));
        Assert.Empty(LocalBossRewards.Options(player, "boss", DateTimeOffset.FromUnixTimeSeconds(OnlineTables.LocalEnd)));
        await Rejected("WorldBossLogic_EnterLevel", entry);
        await Rejected("WorldBossLogic_CheckReward", check);
        AdvertisePractice(player);
        Assert.Equal(7, options().Length);
        Assert.All(options(), row => Assert.Matches("^[A-Za-z0-9_-]{1,64}$", row.Key));
        Assert.Contains("30", options()[0].Detail);
        await Rejected("WorldBossLogic_EnterLevel", entry);
        player.Data.Level = 30;
        var locked = options().Single(o => o.Id == 21015);
        var syncOut = new NtfSyncPlayer();
        var claimed = () => LocalBossRewards.Claim(player, syncOut, "boss", locked.Id, locked.Key, now);
        Assert.Contains("尚未", await claimed());
        Assert.Equal(0, syncOut.CalculateSize());
        Set(7, 21015, 60_000_000);
        Assert.Empty((await Send("WorldBossLogic_GetReward", new { tbTaskID = new[] { 21015 } }))["tbAward"]!.AsArray());
        Set(7, 21015, 0);
        await RecordPersonal(32_500_000);
        Assert.Contains("刷新", await claimed());
        Set(7, 21015, 0);
        var paid = options().Single(o => o.Id == 21015);
        Assert.Equal(0u, Get(7, 21015));
        Assert.Contains("可领取", paid.Detail);
        await Rejected("WorldBossLogic_CheckReward", check with { tbID = [1002] });
        await Rejected("WorldBossLogic_CheckReward", check with { nActID = 1 });
        Assert.Null((await Send("WorldBossLogic_CheckReward", check))["sErr"]);
        Assert.Equal(60_000_000u, Get(7, 21015));
        Assert.NotNull(sync);
        await Send("WorldBossLogic_CheckReward", check);
        Assert.Null(sync);
        Assert.Equal(0u, Get(181, 1002));
        Assert.Contains("刷新", await LocalBossRewards.Claim(player, syncOut, "boss", paid.Id, paid.Key, now.AddDays(1)));
        var gate = new PracticePeer().PlayerActions;
        async Task<string> ClaimOnce()
        {
            await gate.WaitAsync();
            try { return await LocalBossRewards.Claim(player, new NtfSyncPlayer(), "boss", paid.Id, paid.Key, now); }
            finally { gate.Release(); }
        }
        await WithPersonalStorage(async db =>
        {
            var outcomes = await Task.WhenAll(Enumerable.Range(1, 12).Select(_ => Task.Run(ClaimOnce)));
            Assert.Single(outcomes, text => text.Contains("+20"));
            Assert.Equal(20u, db.Queryable<InventoryData>().Single(x => x.Uid == player.Uid).Items.Values.Single().ItemCount);
        });
        Assert.Equal(20u, Assert.Single(player.InventoryManager.InventoryData.Items.Values).ItemCount);
        Assert.Empty((await Send("WorldBossLogic_GetReward", new { tbTaskID = new[] { 21015 } }))["tbAward"]!.AsArray());
        Assert.Single((await Send("WorldBossLogic_GetReward", new { tbTaskID = new[] { 21018 } }))["tbAward"]!.AsArray());
        Assert.Equal(40u, Assert.Single(player.InventoryManager.InventoryData.Items.Values).ItemCount);
        await RecordPersonal(60_000_000);
        await RecordPersonal(100_000_000);
        await Rejected("WorldBossLogic_EnterLevel", entry);
        Assert.Equal(0u, Get(179, 2));
        Assert.Contains("已用完", options()[0].Detail);
        Assert.Equal(0u, Get(181, 1002));
        Assert.Equal(4, options().Count(r => r.Detail.Contains("可领取")));
        player.Connection = new PracticePeer();
        Assert.Equal(6, options().Length);
    }

    private sealed class PracticePeer() : Connection(null!, null!)
    {
        public override void Start() { }
    }

    private async Task WithPersonalStorage(Func<SqlSugarScope, Task> action)
    {
        var directory = Directory.CreateTempSubdirectory("MikuSB-personal-boss-");
        var previous = DatabaseHelper.sqlSugarScope;
        try
        {
            using var db = new SqlSugarScope(new ConnectionConfig
            {
                ConnectionString = $"Data Source={Path.Combine(directory.FullName, "local.db")};Pooling=False;",
                DbType = DbType.Sqlite, IsAutoCloseConnection = true,
                ConfigureExternalServices = new ConfigureExternalServices { SerializeService = new CustomSerializeService() }
            });
            db.CodeFirst.InitTables<PlayerGameData, InventoryData, CharacterData>();
            db.Insertable(player.Data).ExecuteCommand();
            db.Insertable(player.InventoryManager.InventoryData).ExecuteCommand();
            db.Insertable(player.CharacterManager.CharacterData).ExecuteCommand();
            DatabaseHelper.sqlSugarScope = db;
            await action(db);
        }
        finally
        {
            DatabaseHelper.sqlSugarScope = previous;
            directory.Delete(true);
        }
    }

    [Theory]
    [InlineData(false, "Player")]
    [InlineData(false, "inventory_data")]
    [InlineData(true, "Player")]
    [InlineData(true, "inventory_data")]
    public async Task PersonalReceiptAndInventoryRollBackAndRetryAfterSqliteRefusesUpdate(bool existing, string table)
    {
        AddTemplate(5, 29, 18, 1);
        player.Data.Level = 30;
        player.Data.Exp = 321;
        AdvertisePractice(player);
        await RecordPersonal(32_500_000);
        var now = DateTimeOffset.UtcNow;
        var bag = player.InventoryManager.InventoryData;
        if (existing)
            await RewardGrant.GrantAsync(player, new NtfSyncPlayer(), [5, 29, 18, 1, 7]);
        else
            player.Data.Attrs.RemoveAll(a => a.Gid == 7 && a.Sid == 21018);
        var selected = LocalBossRewards.Options(player, "boss", now).Single(row => row.Id == 21018);
        var next = bag.NextUniqueUid;
        var before = player.Data.Attrs.Select(a => (a.Gid, a.Sid, a.Val)).ToArray();
        var records = player.Data.StrAttrs.Select(a => (a.Gid, a.Sid, a.Val)).ToArray();
        var priorCount = existing ? 7u : 0u;
        Task<string> Claim(NtfSyncPlayer target) =>
            LocalBossRewards.Claim(player, target, "boss", selected.Id, selected.Key, now);
        await WithPersonalStorage(async db =>
        {
            PlayerGameData PlayerRow() => db.Queryable<PlayerGameData>().Single(x => x.Uid == player.Uid);
            InventoryData InventoryRow() => db.Queryable<InventoryData>().Single(x => x.Uid == player.Uid);
            // Cover both zero affected rows and an explicit SQLite write error.
            var refusal = existing ? "ABORT, 'test write refused'" : "IGNORE";
            db.Ado.ExecuteCommand($"CREATE TRIGGER refuse BEFORE UPDATE ON {table} BEGIN SELECT RAISE({refusal}); END;");
            var sync = new NtfSyncPlayer();
            Assert.Contains("未保存", await Claim(sync));
            Assert.Equal(0, sync.CalculateSize());
            Assert.Equal(before, player.Data.Attrs.Select(a => (a.Gid, a.Sid, a.Val)));
            Assert.Equal(before, PlayerRow().Attrs.Select(a => (a.Gid, a.Sid, a.Val)));
            Assert.Equal(records, player.Data.StrAttrs.Select(a => (a.Gid, a.Sid, a.Val)));
            Assert.Equal(records, PlayerRow().StrAttrs.Select(a => (a.Gid, a.Sid, a.Val)));
            Assert.Equal((30u, 321), (player.Data.Level, player.Data.Exp));
            Assert.Equal((30u, 321), (PlayerRow().Level, PlayerRow().Exp));
            Assert.Equal(next, bag.NextUniqueUid);
            Assert.Equal(next, InventoryRow().NextUniqueUid);
            Assert.Equal(priorCount, bag.Items.Values.SingleOrDefault()?.ItemCount ?? 0);
            Assert.Equal(priorCount, InventoryRow().Items.Values.SingleOrDefault()?.ItemCount ?? 0);
            Assert.Contains(selected, LocalBossRewards.Options(player, "boss", now));
            db.Ado.ExecuteCommand("DROP TRIGGER refuse;");
            Assert.Contains("+20", await Claim(sync));
            Assert.Equal(priorCount + 20, Assert.Single(sync.Items).Count);
            Assert.Equal(3u, PlayerRow().Attrs.Single(a => a.Gid == 7 && a.Sid == selected.Id).Val);
            var replay = new NtfSyncPlayer();
            Assert.Contains("刷新", await Claim(replay));
            Assert.Equal(0, replay.CalculateSize());
            Assert.Empty((await Send("WorldBossLogic_GetReward", new { tbTaskID = new[] { 21018 } }))["tbAward"]!.AsArray());
            Assert.Equal(priorCount + 20, Assert.Single(InventoryRow().Items.Values).ItemCount);
            Assert.Equal(priorCount + 20, Assert.Single(bag.Items.Values).ItemCount);
            Assert.Equal(existing ? next : next + 1, bag.NextUniqueUid);
        });
    }

    [Fact]
    public async Task PersonalClaimPreservesAConflictingInventoryIdAndAnAlreadyFullStack()
    {
        AddTemplate(5, 29, 18, 1);
        player.Data.Level = 30;
        AdvertisePractice(player);
        await RecordPersonal(32_500_000);
        var now = DateTimeOffset.UtcNow;
        var choice = LocalBossRewards.Options(player, "boss", now).Single(o => o.Id == 21018);
        var bag = player.InventoryManager.InventoryData;
        var next = bag.NextUniqueUid;
        var other = new BaseGameItemInfo { UniqueId = next, TemplateId = 42, ItemCount = 3 };
        bag.Items.Add(next, other);
        await WithPersonalStorage(async db =>
        {
            var sink = new NtfSyncPlayer();
            Task<string> Claim() => LocalBossRewards.Claim(player, sink, "boss", choice.Id, choice.Key, now);
            Assert.Contains("未保存", await Claim());
            Assert.Same(other, Assert.Single(bag.Items.Values));
            Assert.Equal(next, bag.NextUniqueUid);
            Assert.Equal(2u, Get(7, choice.Id));
            bag.NextUniqueUid++;
            await RewardGrant.GrantAsync(player, new NtfSyncPlayer(), [5, 29, 18, 1, uint.MaxValue]);
            var full = bag.Items[next + 1].ItemCount;
            Assert.Contains("空间不足", await Claim());
            Assert.Equal(full, bag.Items[next + 1].ItemCount);
            Assert.Equal(0, sink.CalculateSize());
            Assert.Equal(2u, Get(7, choice.Id));
            Assert.Equal(3u, Assert.Single(db.Queryable<InventoryData>().Single(x => x.Uid == player.Uid).Items.Values).ItemCount);
        });
    }

    [Fact]
    public async Task PersonalRewardAndTutorialClaimBitsAndBalancesSurviveIsolatedSqliteReads()
    {
        AddTemplate(5, 29, 18, 1);
        player.Data.Level = 30;
        await WithPersonalStorage(async db =>
        {
            AdvertisePractice(player);
            var now = DateTimeOffset.UtcNow;
            await RecordPersonal(32_500_000);
            var choice = LocalBossRewards.Options(player, "boss", now).Single(o => o.Id == 21018);
            var extras = new NtfSyncPlayer();
            Assert.Contains("+20", await LocalBossRewards.Claim(player, extras, "boss", choice.Id, choice.Key, now));
            Assert.NotEmpty(extras.Items);
            var disk = db.Queryable<PlayerGameData>().Single(x => x.Uid == player.Uid);
            Assert.Equal(3u, disk.Attrs.Single(a => a.Gid == 7 && a.Sid == 21018).Val);
            Assert.Equal(20u, db.Queryable<InventoryData>().Single(x => x.Uid == player.Uid).Items.Values.Single().ItemCount);
            var cold = new PlayerInstance(disk) { Uid = disk.Uid };
            Assert.Contains("已领取", LocalBossRewards.Options(cold, "boss", now).Single(o => o.Id == choice.Id).Detail);
            Assert.Contains("刷新", await LocalBossRewards.Claim(cold, new NtfSyncPlayer(), "boss", choice.Id, choice.Key, now));
            var entry = new { nOnlineId = 106, nID = 60208, nTeamID = 9 };
            var seed = (await Send("OnlineTraining_EnterLevel", entry)).Number("nSeed");
            var result = new { entry.nID, nSeed = seed };
            Assert.Equal(2, (await Send("OnlineTraining_LevelSettlement", result))[0]!.AsArray().Count);
            disk = db.Queryable<PlayerGameData>().Single(x => x.Uid == player.Uid);
            Assert.Equal(1u, disk.Attrs.Single(a => a.Gid == 24 && a.Sid == 60208).Val);
            Assert.Equal(20u, disk.Attrs.Single(a => a.Gid == 1 && a.Sid == 5).Val);
            Assert.Equal(2000u, disk.Attrs.Single(a => a.Gid == 1 && a.Sid == 7).Val);
            Assert.DoesNotContain(disk.Attrs, a => a.Gid == 181);
        });
    }
}
