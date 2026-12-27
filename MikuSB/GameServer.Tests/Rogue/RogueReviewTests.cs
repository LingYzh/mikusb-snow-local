using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Character;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Rogue;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.GameServer.Server.CallGS.Handlers.Rogue3D;
using Xunit;

namespace MikuSB.GameServer.Tests.Rogue;

public sealed partial class RogueContracts
{
    [Fact]
    public void Router_recognizes_only_the_six_battle_settlements_and_uses_the_right_callbacks()
    {
        string[] settlements =
        [
            "Rogue3D_LevelSettlement", "Rogue3D_SeasonLevelSettlement", "BagRogue_LevelSettlement",
            "Rogue3DScoreModel_BuffLevelSettlement", "Rogue3DScoreModel_ScoreLevelSettlement", "Rogue_LevelSettlement"
        ];
        foreach (var (api, action) in Routes)
        {
            Assert.Equal(action.ResponseApi(api), CallGSRouter.FailureCallback(api));
            var handler = CallGSRouter.FindSettlement(api);
            Assert.Equal(settlements.Contains(api), handler != null);
            if (handler != null) Assert.Equal(api, handler.Api);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Claim_callbacks_keep_score_and_monster_threshold_groups(bool score)
    {
        Set(124, score ? 2401u : 3001u, score ? 10000u : 20u);
        var api = score ? "Rogue3DScoreModel_LevelScoreAward" : "Rogue3D_MonsterRikiAward";
        var req = score ? """{"nLevelId":1,"tbIdList":[1,2,2,99]}""" : "[1,2,2,3,99]";
        var rows = RogueData.Rows("dlc/rogue3d/" + (score ? "score_model/score_reward" : "monster_riki_rewards"));
        var result = (await Call(api, req))["tbAwardList"].List();
        Assert.Equal(2, result.Count);
        for (var i = 0; i < result.Count; i++)
            Assert.True(JsonNode.DeepEquals(rows[i][score ? "Reward" : "Rewards"], result[i]));
        Assert.Equal(score ? 11000u : 5000u, Get(1, 7));
        Assert.Equal(6u, Get(124, score ? 2421u : 2962u));
        ReloadRogue();
        Assert.Empty((await Call(api, req))["tbAwardList"].List());
        Assert.Equal(score ? 11000u : 5000u, Get(1, 7));
    }

    // Round-trip the two JSON columns into a fresh request owner. No production database is opened.
    private void ReloadRogue()
    {
        var data = new PlayerGameData
        {
            Uid = player.Uid, Level = player.Data.Level,
            Attrs = JsonSerializer.Deserialize<List<PlayerAttr>>(JsonSerializer.Serialize(player.Data.Attrs))!,
            StrAttrs = JsonSerializer.Deserialize<List<PlayerStrAttr>>(JsonSerializer.Serialize(player.Data.StrAttrs))!
        };
        player = new PlayerInstance(data) { Uid = data.Uid };
        player.CharacterManager = new CharacterManager(player);
        player.InventoryManager = new InventoryManager(player);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Room_report_validates_before_consuming_and_survives_reload(bool season)
    {
        var enter = season ? "Rogue3D_EnterSeasonLevel" : "Rogue3D_EnterLevel";
        var room = season ? "Rogue3D_SeasonRoomSettlement" : "Rogue3D_RoomSettlement";
        var finish = season ? "Rogue3D_SeasonLevelSettlement" : "Rogue3D_LevelSettlement";
        var diff = season ? 100u : 1u;
        var position = season ? 1010u : 10u;
        var slot = season ? 101u : 100u;
        var cur = season ? 14u : 6u;
        Set(124, 1001, 7);
        var seed = (await Call(enter, $$"""{"nDiffId":{{diff}}}""")).U("nSeed");
        foreach (var bad in new[]
        {
            """{"nNodeId":2,"tbKill":{"enemy":-1},"tbMonster":[6001003]}""",
            """{"nNodeId":2,"tbKill":{"enemy":4294967295}}""",
            """{"nNodeId":2,"tbKill":{"enemy":1},"tbMonster":[{}]}""",
            """{"nNodeId":2,"tbKill":false}""", """{"nNodeId":2,"nSeed":0}""",
            """{"nNodeId":99}"""
        })
            await Call(room, bad, true);
        Assert.Equal(0u, Get(124, position));
        Assert.Empty(Read(OfflineState.ServerGroup, slot)["Cleared"].List());
        Assert.Equal(0u, Get(103, 91));

        const string packet = """{"nNodeId":2,"tbKill":{"enemy":3,"unit":2},"tbMonster":[6001003,6002003,9999999]}""";
        if (season)
        {
            Set(124, 1001, 6);
            await Call(room, packet, true);
            Set(124, 1001, 7);
        }
        var first = await Call(room, packet);
        Assert.Empty(first.AsObject());
        Assert.Equal(2u, Get(124, position));
        Assert.Equal(2u, Get(103, 91));
        Assert.Equal(2u, Get(103, 591));
        Assert.Equal(0u, Get(124, 3001));
        ReloadRogue();
        await Call(room, packet);
        Assert.Empty(sync.Custom);
        Assert.Single(Read(OfflineState.ServerGroup, slot)["Cleared"].List());
        await Call(room, $$"""{"nNodeId":{{cur}},"tbMonster":[6001004]}""");
        var complete = new JsonObject { ["nDiffId"] = diff, ["nSeed"] = seed,
            ["tbFightData"] = new JsonObject { ["g"] = true, ["q"] = cur },
            ["tbMonster"] = new JsonArray(6001002) };
        var response = await Call(finish, complete.ToJsonString());
        Assert.Equal(6u, Get(103, 91)); // Last room was already transmitted and cleared by the task actor.
        var coins = Get(1, 51);
        ReloadRogue();
        Assert.True(JsonNode.DeepEquals(response, await Call(finish, complete.ToJsonString())));
        Assert.Equal(coins, Get(1, 51));
        await Call(room, packet, true);
        var stranger = new PlayerInstance(new PlayerGameData());
        var replay = await Routes[finish].Execute(stranger, finish, complete);
        Assert.NotNull(replay.Payload["sErr"]);
        Assert.Empty(stranger.Data.Attrs);
    }

    [Fact]
    public async Task Compressed_monster_kills_validate_unique_templates_before_awards()
    {
        var seed = (await Call("Rogue3D_EnterLevel", """{"nDiffId":1}""")).U("nSeed");
        await Call("Rogue3D_SaveFightData", """{"tbData":{"q":2,"2H":[[1,40],[1,40]]}}""", true);
        var data = new JsonObject { ["g"] = true, ["q"] = 6 };
        var report = new JsonObject { ["nDiffId"] = 1, ["nSeed"] = seed, ["tbFightData"] = data };
        foreach (var bad in new[] { "[[1,40],[1,40]]", "[[1111,1]]", "[[1,0]]", "[[1,65536]]", "[[1,{}]]" })
        {
            data["2H"] = JsonNode.Parse(bad);
            await Call("Rogue3D_LevelSettlement", report.ToJsonString(), true);
        }
        Assert.Equal(0u, Get(124, 2));
        Assert.Equal(0u, Get(124, 3001));
        data["2H"] = new JsonArray(new JsonArray(1, "1a"));
        var award = await Call("Rogue3D_LevelSettlement", report.ToJsonString());
        Assert.Equal(new uint[] { 1 }, award["tbMonsterDropRiki"].Ids());
        Assert.Equal(1000u, Get(124, 2501) >> 11 & 1023u);
        ReloadRogue();
        await Call("Rogue3D_LevelSettlement", report.ToJsonString());
        Assert.Equal(1u, Get(124, 3001));
    }

    [Fact]
    public async Task Existing_unlocks_preserve_progress_and_daily_limit_stops_only_new_entries()
    {
        Set(124, 21, 8);
        Set(124, 113, 3);
        await Call("Rogue3D_CheckOpenAct");
        var baseline = player.Data.Attrs.Select(a => (a.Gid, a.Sid, a.Val)).ToArray();
        await Call("Rogue3D_SelectMode", """{"nModeID":2}""");
        await Call("Rogue3D_CheckOpenAct");
        Assert.Equal(baseline, player.Data.Attrs.Select(a => (a.Gid, a.Sid, a.Val)));
        Assert.Equal(8u, Get(124, 21));
        Assert.Equal(3u, Get(124, 113));
        Assert.DoesNotContain(player.Data.Attrs, a => a.Gid is 1 or 7);
        var limit = RogueData.Find("dlc/rogue3d/server_04_timelist", 1).U("DailyCount");
        const string enter = """{"nDiffId":1}""";
        var seed = (await Call("Rogue3D_EnterLevel", enter)).U("nSeed");
        Set(124, 9, limit);
        Assert.Equal(seed, (await Call("Rogue3D_EnterLevel", enter)).U("nSeed"));
        await Call("Rogue3D_LevelReset", enter);
        await Call("Rogue3D_EnterLevel", enter, true);
        await Call("Rogue3D_EnterSeasonLevel", """{"nDiffId":100}""", true);
        await Call("Rogue3DScoreModel_EnterBuffLevel", """{"nBattleId":1,"nID":8473}""", true);
        await Call("Rogue3D_LevelSettlement", $$"""{"nSeed":{{seed}},"nDiffId":1,"tbFightData":{"q":6,"g":true} }""", true);
    }

    [Fact]
    public async Task Journey_recovers_every_ten_minutes_preserves_remainder_and_charges_once()
    {
        var rule = RogueData.Find("dlc/rogue3d/server_10_season", 2, "SeasonID")!["EnergyRecover"].Ids();
        Assert.Equal(new uint[] { 300, 10 }, rule);
        (uint, uint) Tick(uint energy, uint last, uint now) => Maze.RecoverEnergy(rule[0], rule[1], energy, last, now);
        Assert.Equal((300u, 2000u), Tick(0, 0, 2000));
        Assert.Equal((17u, 1000u), Tick(17, 1000, 1599));
        Assert.Equal((18u, 1600u), Tick(17, 1000, 1600));
        Assert.Equal((19u, 2200u), Tick(17, 1000, 2799));
        Assert.Equal((300u, 2800u), Tick(299, 1000, 2800));
        Assert.Equal((17u, 2000u), Tick(17, 2000, 1000));
        Assert.Equal((300u, 3000u), Tick(uint.MaxValue, 1000, 3000));
        Set(124, 1001, 2);
        await Call("Rogue3D_RecoverJourneySan");
        var seed = (await Call("Rogue3D_EnterLevel", """{"nDiffId":1}""")).U("nSeed");
        var end = $$"""{"nSeed":{{seed}},"nDiffId":1,"tbFightData":{"q":6,"g":true} }""";
        Assert.Equal(20u, (await Call("Rogue3D_LevelSettlement", end)).U("nConsumeSan"));
        ReloadRogue();
        await Call("Rogue3D_LevelSettlement", end);
        Assert.Equal(280u, Get(124, 2301));
        Set(124, 2301, 19);
        await Call("Rogue3D_EnterLevel", """{"nDiffId":1}""");
        await Call("Rogue3D_SaveFightData", """{"tbData":{"q":3,"r":2}}""");
        Assert.Equal(0u, (await Call("Rogue3D_LevelReset", """{"nDiffId":1}""")).U("nConsumeSan"));
        Assert.Equal(19u, Get(124, 2301));
        Set(124, 1001, 3);
        await Call("Rogue3D_RecoverJourneySan", reject: true);
    }
}
