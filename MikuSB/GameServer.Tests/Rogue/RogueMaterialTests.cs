using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Rogue;
using Xunit;

namespace MikuSB.GameServer.Tests.Rogue;

public sealed partial class RogueContracts
{
    private const string MazeTables = "dlc/rogue3d/";

    [Fact]
    public async Task Score_uses_the_clients_last_row_for_overlapping_keys_across_all_eight_battles()
    {
        const string enter = "Rogue3DScoreModel_EnterScoreLevel", settle = "Rogue3DScoreModel_ScoreLevelSettlement";
        await Call("Rogue3D_CheckOpenAct");
        var config = RogueData.Rows(MazeTables + "infinityPoint");
        Dictionary<uint, JsonObject> byId = [];
        foreach (var row in config)
            if (row.U("ID") > 0 && row.U("TypeID") == 2) byId[row.U("ID")] = row;
        Assert.Equal(875, byId.Count);
        var battles = RogueData.Rows(MazeTables + "score_model/score_battle");
        Assert.Equal(8, battles.Length);
        foreach (var battle in battles)
        {
            var id = battle.U("ID");
            var request = new JsonObject { ["nBattleId"] = id, ["nID"] = battle.U("Level"), ["tbBuffList"] = new JsonObject() };
            var seed = (await Call(enter, request.ToJsonString())).U("nSeed");
            request["nSeed"] = seed;
            var rows = byId.Values.Where(r => r.U("LevelID") == id).ToArray();
            var boss = rows.Single(r => r["MonsterId"]!.GetValue<double>() == -3);
            var key = rows[0].U("ID");
            request["tbMonsterList"] = new JsonArray(new JsonArray(key, 1), new JsonArray(key, 2));
            await Call(settle, request.ToJsonString(), true);
            request["tbMonsterList"] = new JsonArray(new JsonArray(id == 4 ? 267 : 370, 1));
            await Call(settle, request.ToJsonString(), true);
            request["tbMonsterList"] = new JsonArray(rows.Select(r => new JsonArray(r.U("ID"), 1)).ToArray());
            foreach (var invalid in new[] { "1", "{\"a\":1}", "[45,-1]", "[45,10001]", "[45,false]" })
            {
                request["tbLastBoss"] = JsonNode.Parse(invalid);
                await Call(settle, request.ToJsonString(), true);
            }
            Assert.Equal(0u, Get(124, 2400 + id));
            request["tbLastBoss"] = new JsonArray(boss.U("ID"), 5000);
            var result = await Call(settle, request.ToJsonString());
            uint Value(JsonObject row) => row["Point"]!.AsObject().Single().Value.Num();
            var expected = (uint)rows.Sum(r => (long)Value(r)) + Value(boss) / 2;
            Assert.Equal(expected, result.U("nNewScore"));
            Assert.Equal(0u, result.U("nOldScore"));
            Assert.Equal(expected, Get(124, 2400 + id));
            ReloadRogue();
            Assert.True(JsonNode.DeepEquals(result, await Call(settle, request.ToJsonString())));
            Assert.Empty(sync.Custom);
        }
        Assert.Equal(8u, Get(124, 9));
    }

    [Fact]
    public async Task Score_accepts_empty_lua_tables_and_clears_a_saved_plan()
    {
        const string plan = "Rogue3DScoreModel_SaveBuffPlan";
        await Call(plan, """{"nIndex":3,"tbPlayerBuff":{},"tbCommonBuff":[1]}""");
        Assert.Equal(1u, Read(56, 9)["tbCommonBuff"].At(0).Num());
        await Call(plan, """{"nIndex":3,"tbPlayerBuff":{},"tbCommonBuff":{"x":1}}""", true);
        await Call(plan, """{"nIndex":3,"tbPlayerBuff":{},"tbCommonBuff":{}}""");
        ReloadRogue();
        Assert.Equal("""{"tbPlayerBuff":[],"tbCommonBuff":[]}""", Read(56, 9).ToJsonString());
        var seed = (await Call("Rogue3DScoreModel_EnterScoreLevel", """{"nBattleId":1,"nID":8476}""")).U("nSeed");
        var report = new JsonObject { ["nBattleId"] = 1, ["nID"] = 8476, ["nSeed"] = seed,
            ["tbMonsterList"] = new JsonObject(), ["tbLastBoss"] = new JsonObject() };
        Assert.Equal(0u, (await Call("Rogue3DScoreModel_ScoreLevelSettlement", report.ToJsonString())).U("nNewScore"));
    }

    private JsonObject AssertPart(uint slot)
    {
        Assert.InRange(slot, 0u, 260u);
        var packed = Get(124, 3105 + slot);
        Assert.Equal(0u, packed >> 28);
        var part = Assert.IsType<JsonObject>(RogueData.Find(MazeTables + "uav/uav_part", packed & 63));
        var buff = Assert.IsType<JsonObject>(RogueData.Find(MazeTables + "uav/uav_buff", (packed >> 6) & 4095));
        Assert.Equal(part.U("BuffGroupId"), buff.U("GroupId"));
        Assert.True(buff.U("Weight") > 0);
        var value = (packed >> 18) & 1023;
        if (buff.U("Type") == 1)
        {
            var range = buff["ValueRange"]!.ToString().Split(['{', '}', ','], StringSplitOptions.RemoveEmptyEntries);
            Assert.InRange(value, uint.Parse(range[1]), uint.Parse(range[2]));
        }
        else
        {
            Assert.Equal(2u, buff.U("Type"));
            Assert.Equal(0u, value);
        }
        return part;
    }

    [Theory]
    [InlineData(1u, 8473u)]
    [InlineData(2u, 8474u)]
    [InlineData(3u, 8475u)]
    public async Task Material_all_wave_rules_currency_and_parts_match_tables(uint battle, uint level)
    {
        await Call("Rogue3D_CheckOpenAct");
        var enter = $$"""{"nBattleId":{{battle}},"nID":{{level}},"tbBuffList":[]}""";
        var seed = (await Call("Rogue3DScoreModel_EnterBuffLevel", enter)).U("nSeed");
        var packet = new JsonObject
        {
            ["nBattleId"] = battle, ["nID"] = level, ["nSeed"] = seed, ["nWaves"] = 9, ["tbLog"] = new JsonObject(),
            ["tbSelectBuff"] = new JsonArray(), ["tbSaveBuff"] = new JsonArray(), ["tbKillMons"] = new JsonArray(new JsonArray(1, 40))
        };
        var rows = RogueData.Rows(MazeTables + "score_model/materialbuffdrop")
            .Where(r => r.U("MaterialBuffBattleID") == battle).OrderBy(r => r.U("Waves")).ToArray();
        Assert.Equal(9, rows.Length);
        var result = await Call("Rogue3DScoreModel_BuffLevelSettlement", packet.ToJsonString());
        Assert.Equal(9u, result.U("nWaves"));
        var slots = result["tbUavPart"].Ids();
        Assert.Equal(17, slots.Length);
        Assert.Equal(17u, Get(124, 3103));
        Assert.Equal(17u, Get(124, 3104));
        Assert.Equal(slots.Length, slots.Distinct().Count());
        var source = 0;
        foreach (var wave in rows)
        {
            var rule = wave["ComponentReward"]!;
            var allowed = rule.At(2).List().Where(pair => pair.At(1).Num() > 0).Select(pair => pair.At(0).Num()).ToArray();
            for (var i = 0; i < rule.At(0).Num(); i++)
            {
                var part = AssertPart(slots[source++]);
                Assert.Contains(part.U("Type"), rule.At(1).Ids());
                Assert.Contains(part.U("Quality"), allowed);
            }
        }
        Assert.Equal(slots.Length, source);
        Assert.Equal(3u, AssertPart(slots[^1]).U("Quality"));
        Assert.Equal(27, result["tbAward"].List().Count);
        Assert.Equal(300u, Get(1, 101));
        Assert.Equal(210u, Get(124, 2));
        Assert.Equal(35u, Get(1, 51));
        Assert.Equal(1u, Get(124, 9));
        Assert.Equal(new uint[] { 1 }, result["tbMonsterDropRiki"].Ids());
        Assert.Equal(1u, Get(124, 3001));
        ReloadRogue();
        Assert.True(JsonNode.DeepEquals(result, await Call("Rogue3DScoreModel_BuffLevelSettlement", packet.ToJsonString())));
        Assert.Empty(sync.Custom);
        Assert.Equal(17u, Get(124, 3104));
        Assert.Equal(300u, Get(1, 101));
        Assert.Equal(1u, Get(124, 9));
        Set(124, 1001, 6);
        await Call("Rogue3DScoreModel_BuffLevelSettlement", packet.ToJsonString(), true);
    }

    [Fact]
    public async Task Material_distinguishes_starting_discarded_owned_and_impossible_choices()
    {
        const string enter = "Rogue3DScoreModel_EnterBuffLevel", settle = "Rogue3DScoreModel_BuffLevelSettlement";
        await Call("Rogue3D_CheckOpenAct");
        await Call(enter, """{"nBattleId":1,"nID":8473,"tbBuffList":[5]}""", true);
        var seed = (await Call(enter, """{"nBattleId":1,"nID":8473,"tbBuffList":[1]}""")).U("nSeed");
        JsonObject Make(uint[] picks, uint[] kept) => new()
        {
            ["nBattleId"] = 1, ["nID"] = 8473, ["nSeed"] = seed, ["nWaves"] = 2,
            ["tbSelectBuff"] = new JsonArray(picks.Select(x => (JsonNode?)x).ToArray()),
            ["tbSaveBuff"] = new JsonArray(kept.Select(x => (JsonNode?)x).ToArray())
        };
        foreach (var bad in new[]
        {
            Make([100], [100]), Make([401], [401]), Make([2, 5, 10], [2]),
            Make([2], [5]), Make([9999], []), Make([2], [2, 2]),
            new JsonObject { ["nBattleId"] = 1, ["nID"] = 8473, ["nSeed"] = seed, ["nWaves"] = 10 },
            new JsonObject { ["nBattleId"] = 1, ["nID"] = 8473, ["nSeed"] = seed, ["nWaves"] = 2,
                ["tbKillMons"] = new JsonArray(new JsonArray(1, 40), new JsonArray(1, 40)) }
        })
            await Call(settle, bad.ToJsonString(), true);
        Assert.Equal(0u, Get(124, 3104));
        Assert.Equal(0u, Get(1, 101));
        Assert.Equal(0u, Get(124, 2441));
        await Call(settle, Make([5, 2], [1, 5]).ToJsonString());
        Assert.Equal(32u, Get(124, 2441)); // Carrying a starting buff alone never earns compensation.
        Assert.Equal(30u, Get(1, 101));
        seed = (await Call(enter, """{"nBattleId":1,"nID":8473}""")).U("nSeed");
        var paid = await Call(settle, Make([5, 1], []).ToJsonString());
        Assert.Equal(90u, Get(1, 101)); // another 30 + owned buff compensation of 20 and 10
        Assert.Equal(8, paid["tbAward"].List().Count);
        await Call(settle, Make([5, 1], []).ToJsonString());
        Assert.Equal(90u, Get(1, 101));
        Assert.Equal(2u, Get(124, 9));
    }

    [Theory]
    [InlineData(7u, 55u, 2u)]
    [InlineData(4u, 28u, 3u)]
    [InlineData(1u, 1u, 3u)]
    public async Task Merge_promotes_four_parts_caps_high_and_reuses_sparse_slots(uint part, uint buff, uint expected)
    {
        await Call("Rogue3D_CheckOpenAct");
        var value = part switch { 7 => 160u, 4 => 360u, _ => 560u };
        foreach (var i in new uint[] { 260, 2, 0, 4 }) Set(124, 3105 + i, part | buff << 6 | value << 18);
        Set(124, 3108, (expected == 2 ? 4u : 7u) | 55u << 6);
        await Call("Rogue3DUav_Merge", "[260,2,0,3]", true);
        await Call("Rogue3DUav_Merge", "[261,2,0,4]", true);
        await Call("Rogue3DUav_Merge", "[260,2,0,4294967295]", true);
        await Call("Rogue3DUav_Merge", "[260,2,0,0]", true);
        Assert.Equal(part, Get(124, 3365) & 63);
        var result = await Call("Rogue3DUav_Merge", "[260,2,0,4]");
        Assert.Equal(260u, result.U("nIdx"));
        Assert.Equal(expected, AssertPart(260).U("Quality"));
        Assert.Equal(0u, Get(124, 3103));
        Assert.Equal(2u, Get(124, 3104));
        foreach (var i in new uint[] { 2, 0, 4 }) Assert.Equal(0u, Get(124, 3105 + i));
        var saved = Get(124, 3365);
        ReloadRogue();
        await Call("Rogue3DUav_Merge", "[260,2,0,4]", true);
        Assert.Equal(saved, Get(124, 3365));
    }

    [Theory]
    [InlineData(199u, 17)]
    [InlineData(200u, 0)]
    [InlineData(261u, 0)]
    public async Task Part_inventory_warns_at_display_limit_and_never_overwrites(uint count, int expected)
    {
        await Call("Rogue3D_CheckOpenAct");
        const uint data = 7u | 55u << 6 | 160u << 18;
        for (uint i = 0; i < count; i++) Set(124, 3105 + i, data);
        var seed = (await Call("Rogue3DScoreModel_EnterBuffLevel", """{"nBattleId":1,"nID":8473}""")).U("nSeed");
        var result = await Call("Rogue3DScoreModel_BuffLevelSettlement",
            $$"""{"nBattleId":1,"nID":8473,"nSeed":{{seed}},"nWaves":9}""");
        Assert.Equal(expected, result["tbUavPart"].List().Count);
        Assert.Equal(count + (uint)expected, Get(124, 3104));
        Assert.Equal(300u, Get(1, 101));
        for (uint i = 0; i < count; i++) Assert.Equal(data, Get(124, 3105 + i));
        Assert.Equal(0u, Get(124, 3366));
    }
}
