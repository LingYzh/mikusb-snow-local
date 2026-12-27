using MikuSB.GameServer.Game.Festival;
using MikuSB.GameServer.Server.CallGS.Handlers.DreamCard;
using MikuSB.GameServer.Server.CallGS.Handlers.Tower;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace MikuSB.GameServer.Tests.Festival;

public sealed partial class FestivalContracts
{
    [Fact]
    public async Task AllNinetyHandlersRejectMalformedClaimsWithoutGranting()
    {
        var malformed = JsonNode.Parse("""
            {"nID":-1,"nId":[],"nTeamID":4294967296,"nType":"bad","nSeed":{},
             "nScore":-1,"Score":{},"nIndex":true,"nGroup":[],"nState":"0","nChapterID":-2,
             "tbList":[null,-1,4294967295],"tbRecycle":[false],"tbFormation":[[1],true,{}],
             "tbIdList":[false,{},4294967296],"tbTaskID":[null,-1],"nMapId":2.5,"nUniqueId":-1}
            """)!;
        JsonNode[] packets = [malformed, JsonNode.Parse("""[false,null,{},[1],-1]""")!, JsonValue.Create("bad"), JsonValue.Create(false)];
        Assert.Equal(90, Handlers.Count);
        foreach (var (name, handler) in Handlers)
        {
            var actor = NewPlayer();
            actor.Set(1, 127, 11111);
            actor.Set(7, 20207, 2);
            actor.Set(14, 20207, 2);
            foreach (var packet in packets)
            {
                var (response, sync) = await handler.Execute(actor.Player, name, packet);
                Assert.Null(response.Parent);
                Assert.Empty(sync!.Items);
                Assert.Equal(11111u, actor.Get(1, 127));
                Assert.Equal(2u, actor.Get(7, 20207));
                Assert.Equal(2u, actor.Get(14, 20207));
                Assert.Equal(0u, actor.Get(22, 6001));
                Assert.Equal(0u, actor.Get(185, 3));
            }
        }
    }

    [Fact]
    public async Task TowerPositiveSeedCannotUseAnotherPlayersLegacyCombatLog()
    {
        var seed = p.Begin(302, 6001);
        var args = new { nID = 6001, nChapterID = 1, nSeed = seed, tbLog = new { }, nTime = 12 };
        static async Task<JsonNode> Settle(FestivalPlayer actor, object args) =>
            (await TowerEventChapter_LevelSettlement.HandleSettlement(actor.Player, JsonSerializer.SerializeToNode(args))).Response;
        var other = NewPlayer();
        Assert.NotNull((await Settle(other, args))["sErr"]);
        Assert.Equal(0u, other.Get(21, 6001));
        Assert.Equal(0u, other.Get(22, 6001));
        Assert.NotNull((await Settle(p, args with { nSeed = seed + 1 }))["sErr"]);
        Assert.NotNull((await Send("TowerEventChapter_LevelFail", new { args.nID, nSeed = seed + 1 }))["sErr"]);
        Assert.NotNull((await Settle(p, args with { nChapterID = 2 }))["sErr"]);
        Assert.Equal(0u, p.Get(22, 6001));
        var restored = NewPlayer(p);
        var result = await Settle(restored, args);
        Assert.Equal(2, result.AsArray().Count);
        Assert.True(JsonNode.DeepEquals(result, await Settle(restored, args)));
        Assert.Equal(1u, restored.Get(22, 6001));
        Assert.Equal(0u, other.Get(22, 6001));
        Assert.Equal(0u, p.Get(22, 6001));
        Assert.NotNull((await Settle(other, new { args.nID, args.nChapterID, nSeed = "bad", args.nTime, args.tbLog }))["sErr"]);
        Assert.Equal(2, (await Settle(other, args with { nSeed = 0 })).AsArray().Count);
        Assert.Equal(1u, other.Get(22, 6001));
    }

    [Fact]
    public async Task ClassicAndSeasonBossAttemptsKeepTheirOwnInputsAndReceipts()
    {
        const string enter = "BossLogic_EnterLevel", end = "BossLogic_LevelSettlement";
        var classic = new { nID = 33, nTeamID = 15, nDifficulty = 4, tbEntrie = new[] { 1, 4 } };
        foreach (var invalid in new int[][] { [1, 1], [1, 2], [3], [15], [-1], [999999] })
            Assert.NotNull((await Send(enter, classic with { tbEntrie = invalid }))["sErr"]);
        Assert.NotNull((await Send(enter, new { classic.nID, classic.nTeamID, classic.nDifficulty, tbEntrie = "x" }))["sErr"]);
        var seed = (await Send(enter, classic)).U("nSeed");
        var victory = new { classic.nID, nSeed = seed, nDiff = 4 };
        var other = NewPlayer();
        Assert.NotNull((await SendAs(other, end, victory))["sErr"]);
        Assert.NotNull((await Send("BossLogic_LevelFail", victory with { nSeed = seed + 1 }))["sErr"]);
        Assert.NotNull((await Send(end, victory with { nDiff = 3 }))["sErr"]);
        Assert.Null((await Send(end, victory))["sErr"]);
        Assert.Null((await Send(end, victory))["sErr"]);
        Assert.NotNull((await Send("BossLogic_LevelFail", victory))["sErr"]);
        var record = new { classic.nID, nSeed = seed, nTime = 31.5, bRecord = true };
        Assert.True((await Send("BossLogic_Record", record))["bRecord"]!.GetValue<bool>());
        var restored = NewPlayer(p);
        await SendAs(restored, "BossLogic_Record", record with { nTime = 10 });
        Assert.Equal("1288", restored.Str(50, 434)); // (500 + 30 + 30) * 2.3
        Assert.Equal("31.5", restored.Str(50, 435));
        Assert.Equal("1", restored.Str(50, 436));
        Assert.Equal("1", restored.Str(50, 437));
        Assert.Null(other.Str(50, 436));
        Assert.NotEmpty((await SendAs(restored, "BossLogic_OneClicReward", new { }))["tbAward"]!.AsArray());
        Assert.Empty((await SendAs(restored, "BossLogic_GetReward", new { Mileage = 1 }))["tbAward"]!.AsArray());
        var seasonal = new { nID = 3531, nZoneID = 2, nTeamID = 16, nDifficulty = 1 };
        Assert.NotNull((await Send("SeasonBoss_EnterLevel", seasonal with { nZoneID = 1 }))["err"]);
        var seasonalSeed = (await Send("SeasonBoss_EnterLevel", seasonal)).U("nSeed");
        var settle = new { seasonal.nID, nSeed = seasonalSeed, seasonal.nZoneID, nDiff = 1, nDamage = 999999 };
        Assert.NotNull((await SendAs(other, "SeasonBoss_LevelSettlement", settle))["err"]);
        Assert.NotNull((await Send("SeasonBoss_LevelSettlement", settle with { nDamage = -1 }))["err"]);
        Assert.NotNull((await Send("SeasonBoss_LevelSettlement", settle with { nZoneID = 1 }))["err"]);
        Assert.NotNull((await Send("SeasonBoss_LevelFail", settle with { nDiff = 2 }))["err"]);
        Assert.Null((await Send("SeasonBoss_LevelSettlement", settle))["err"]);
        Assert.Null((await Send("SeasonBoss_LevelSettlement", settle))["err"]);
        Assert.Equal("1", p.Str(26, 35416));
        Assert.Equal(0u, other.Get(18, 3));
        Assert.Equal("1288", p.Str(50, 434));
    }

    [Fact]
    public async Task FailedAttemptsCannotTurnIntoVictoriesAfterReload()
    {
        var challenge = new { nId = 4, nTeamId = 30, nBuffId = 4 };
        Assert.NotNull((await Send("ClimbTower_EnterLevel", challenge with { nBuffId = 999 }))["sErr"]);
        var seed = (await Send("ClimbTower_EnterLevel", challenge)).U("nSeed");
        var loss = new { nId = 4, nSeed = seed, bSuccess = false, nStar = 7 };
        Assert.NotNull((await Send("ClimbTower_LevelSettlement", loss with { nSeed = seed + 1 }))["sErr"]);
        Assert.Empty((await Send("ClimbTower_LevelSettlement", loss))["tbAward"]!.AsArray());
        var next = NewPlayer(p);
        Assert.NotNull((await SendAs(next, "ClimbTower_LevelSettlement", loss with { bSuccess = true }))["sErr"]);
        Assert.Equal(0u, next.Get(21, 8864));
        Assert.Equal(0u, next.Get(22, 8864));
        Assert.Empty((await SendAs(next, "ClimbTower_Award", new { tbList = new[] { 1 } }))["tbList"]!.AsArray());
        var arena = new { nID = 5505, nTeamID = 1 };
        var duelSeed = (await Send("DonoDuelArena_EnterLevel", arena)).U("nSeed");
        var finish = new { arena.nID, nSeed = duelSeed };
        Assert.NotNull((await Send("DonoDuelArena_LevelFail", finish with { nSeed = duelSeed + 1 }))["sErr"]);
        Assert.Null((await Send("DonoDuelArena_LevelFail", arena))["sErr"]);
        Assert.NotNull((await SendAs(NewPlayer(p), "DonoDuelArena_LevelSettlement", finish))["sErr"]);
        Assert.Equal(0u, p.Get(22, 5505));
        var ordinary = DreamCard_EnterLevel.Start(p, new JsonObject { ["nID"] = 2, ["nType"] = 1, ["nDiff"] = 1 })!;
        Assert.Null((await Send("DreamCard_LevelFail", ordinary))["sErr"]);
        var retry = NewPlayer(p);
        var (receipt, _) = DreamCard_LevelSettlement.HandleSettlement(retry.Player, ordinary);
        Assert.NotNull(receipt["sErr"]);
        Assert.Equal(0u, retry.Get(152, 21));
        Assert.Equal(0u, retry.Get(1, 105));
    }

    [Fact]
    public async Task OptionalSeedsProtectNewArcadeAndChessAttempts()
    {
        var timed = new { nID = 8406, nSession = 1, nTeamID = 1 };
        var seed = (await Send("FunTimed_EnterLevel", timed)).U("nSeed");
        var settle = new { timed.nID, nSeed = seed, nScore = 400, nStar = 2 };
        Assert.NotNull((await Send("FunTimed_LevelExit", settle with { nSeed = seed + 1 }))["sErr"]);
        Assert.NotNull((await Send("FunTimed_LevelSettlement", settle with { nStar = 4 }))["sErr"]);
        Assert.NotNull((await SendAs(NewPlayer(), "FunTimed_LevelSettlement", settle))["sErr"]);
        Assert.Equal(2, (await Send("FunTimed_LevelSettlement", settle))["tbAwards"]!.AsArray().Count);
        Assert.Equal(3u, p.Get(21, 8406));
        var rush = new { nID = 8656 };
        seed = (await Send("GirlRush_EnterLevel", rush)).U("nSeed");
        var rank = new { rush.nID, nSeed = seed, nScoreLevel = 1 };
        Assert.NotNull((await Send("GirlRush_LevelFail", rank with { nSeed = seed + 1 }))["sErr"]);
        Assert.NotNull((await Send("GirlRush_LevelSettlement", rank with { nScoreLevel = 11 }))["sErr"]);
        Assert.Null((await Send("GirlRush_LevelSettlement", rank))["sErr"]);
        Assert.NotNull((await Send("GirlRush_SaveData", new { nLeveId = 8656, nRoleId = 1, nSkillIdx = 1,
            nWeaponIdx = 1, nFireModel = -1 }))["sErr"]);
        Assert.Equal(1u << 26, p.Get(158, 8656));
        await Send("ChessLogic_EnterMap", new { nId = 1, nMapId = 1 });
        var formation = new { tbFormation = new object[] { new object[] { 12, false }, new[] { 0 }, new[] { 0 } } };
        Assert.Null((await Send("ChessLogic_ChangeFormation", formation))["sErr"]);
        formation.tbFormation[0] = new object[] { 12, "bad" };
        Assert.NotNull((await Send("ChessLogic_ChangeFormation", formation))["sErr"]);
        Assert.Equal("[[12,false],[0],[0]]", p.Str(12, 51));
        var enter = new { activityId = 1, activityType = 1, moduleName = "dlc1", fightId = 1, nTeamID = 19 };
        seed = (await Send("Chess_EnterLevel", enter)).U("nSeed");
        var battle = new { enter.activityId, enter.activityType, enter.moduleName, enter.fightId, nSeed = seed };
        Assert.NotNull((await Send("Chess_LevelFail", battle with { nSeed = seed + 1 }))["sErr"]);
        Assert.IsType<JsonArray>(await Send("Chess_LevelSettlement", battle));
        Assert.NotNull((await Send("Chess_LevelFail", battle))["sErr"]);
        Assert.IsType<JsonArray>(await Send("Chess_LevelSettlement", battle));
        Assert.Equal(1u, p.Get(12, 11));
    }
}
