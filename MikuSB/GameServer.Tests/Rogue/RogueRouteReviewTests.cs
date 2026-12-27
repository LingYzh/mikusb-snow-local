using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Rogue;
using MikuSB.GameServer.Server.CallGS.Handlers.BagRogue;
using MikuSB.GameServer.Server.CallGS.Handlers.RogueLogic;
using Xunit;

namespace MikuSB.GameServer.Tests.Rogue;

public sealed partial class RogueContracts
{
    private void PrepareAdventure(uint activity, uint map, uint cursor, string nodes)
    {
        Set(142, 1, activity);
        Set(142, 4, map);
        Set(142, 6, cursor);
        Set(142, 3, 20);
        player.SetStrAttr(61, 1, nodes);
    }

    [Theory]
    [InlineData(1u)]
    [InlineData(2u)]
    [InlineData(3u)]
    [InlineData(4u)]
    [InlineData(5u)]
    [InlineData(6u)]
    public async Task Adventure_effects_use_remaining_lines_refresh_duplicates_and_expire(uint buff)
    {
        var past = 3015 + buff;
        var choice = 1310 + buff;
        PrepareAdventure(1, 1, 1007, $$"""
            {"N1005":{"T":2,"C":1,"A":{{past}} },"N1007":{"T":2,"C":0,"D":[[{{choice}}]]} }
            """);
        const string select = """{"nSelectIdx":1}""";
        await Call("BagRogue_SelectAdventure", select);
        Assert.Equal(150u, Get(1, 83));
        Assert.Equal(choice, CurrentBag().U("A"));
        Assert.Equal(1u, CurrentBag().U("C"));
        ReloadRogue();
        await Call("BagRogue_SelectAdventure", select, true);
        Assert.Equal(150u, Get(1, 83));
        var state = Read(61, 1).AsObject();
        var active = Backpack.ActiveTeamBuffs(1, 1007, state);
        Assert.Single(active);
        Assert.Equal(5u, active[buff]);
        state["N1020"] = new JsonObject { ["T"] = 2, ["C"] = 0 };
        Assert.Equal(2u, Backpack.ActiveTeamBuffs(1, 1020, state)[buff]);
        state["N1020"]!["C"] = 1;
        Assert.Equal(1u, Backpack.ActiveTeamBuffs(1, 1020, state)[buff]);
        state["N1026"] = new JsonObject { ["T"] = 2, ["C"] = 1 };
        Assert.Empty(Backpack.ActiveTeamBuffs(1, 1026, state));
        Assert.Empty(Backpack.ActiveTeamBuffs(211, 211015, state));
    }

    [Theory]
    [InlineData(211u, 211015u, 9011u, 1013u)]
    [InlineData(221u, 221014u, 9021u, 1014u)]
    public async Task Adventure_key_price_and_template_are_checked_before_awarding(uint map, uint node, uint choice, uint item)
    {
        string Packet(uint id) => new JsonObject { ["N" + node] = new JsonObject
        {
            ["T"] = 2, ["C"] = 0, ["D"] = new JsonArray(new JsonArray(4011), new JsonArray(choice, id)),
            ["JA"] = new JsonObject { ["J2"] = new JsonArray(1, 2) }
        } }.ToJsonString();
        const string select = """{"nSelectIdx":2}""";
        PrepareAdventure(3, map, node, Packet(item));
        await Call("BagRogue_SelectAdventure", select, true);
        Assert.Equal(0u, Get(142, 31));
        Set(1, 103, 1);
        player.SetStrAttr(61, 1, Packet(1011));
        await Call("BagRogue_SelectAdventure", select, true);
        Assert.Equal(1u, Get(1, 103));
        player.SetStrAttr(61, 1, Packet(item));
        await Call("BagRogue_SelectAdventure", select);
        Assert.Equal(0u, Get(1, 103));
        Assert.Equal(65536u | item, Get(142, 31));
        Assert.Equal(65538u, Get(142, 32));
        ReloadRogue();
        await Call("BagRogue_SelectAdventure", select, true);
        Assert.Equal(0u, Get(142, 34));
    }

    [Fact]
    public async Task Backpack_receipt_is_bound_to_the_active_map_node_and_run()
    {
        await Call("BagRogue_CheckOpenAct");
        await Call("BagRogue_CheckNewMapNode");
        var map = Get(142, 4);
        var first = RogueData.Rows("dlc/bag_rogue/mapnode").First(r => r.U("Id") == map && r["PreNode"].Ids().Length == 0);
        await Call("BagRogue_NodeWalk", new JsonObject { ["nNodeId"] = first.U("NodeId") }.ToJsonString());
        var level = CurrentBag()["D"].At(0).Num();
        var seed = (await Call("BagRogue_EnterLevel", $$"""{"nID":{{level}}}""")).U("nSeed");
        var packet = $$"""{"nID":{{level}},"nSeed":{{seed}},"nStar":1,"tbKill":[1,2,3],"tbMonster":[6001003]}""";
        var run = Get(142, 2);
        Set(142, 2, run + 1);
        await Call("BagRogue_LevelSettlement", packet, true);
        Set(142, 2, run);
        Set(142, 4, 1);
        await Call("BagRogue_LevelSettlement", packet, true);
        Set(142, 4, map);
        var result = await Call("BagRogue_LevelSettlement", packet);
        var balance = Get(1, 83);
        Assert.Equal(2u, Get(103, 91));
        ReloadRogue();
        Assert.True(JsonNode.DeepEquals(result, await Call("BagRogue_LevelSettlement", packet)));
        Assert.Equal(balance, Get(1, 83));
        Assert.Empty(sync.Custom);
    }

    [Theory]
    [InlineData(211025u, 1u, 1u)]
    [InlineData(212025u, 3u, 2u)]
    [InlineData(213025u, 7u, 3u)]
    [InlineData(221016u, 5u, 2u)]
    [InlineData(222007u, 6u, 2u)]
    [InlineData(232007u, 4u, 1u)]
    public async Task Backpack_star_mask_drives_coin_and_pick_tiers(uint node, uint mask, uint expected)
    {
        var row = RogueData.Find("dlc/bag_rogue/mapnode", node, "NodeId")!;
        Assert.Equal(16u, row.U("LevelGroup"));
        var stage = new JsonObject { ["T"] = 1, ["C"] = 0, ["D"] = new JsonArray(8585) };
        PrepareAdventure(3, row.U("Id"), node, new JsonObject { ["N" + node] = stage }.ToJsonString());
        var seed = (await Call("BagRogue_EnterLevel", """{"nID":8585}""")).U("nSeed");
        const string api = "BagRogue_LevelSettlement";
        await Call(api, $$"""{"nID":8585,"nSeed":{{seed}},"nStar":8}""", true);
        await Call(api, $$"""{"nID":8585,"nSeed":{{seed}},"nStar":-1}""", true);
        Assert.Equal(0u, Get(1, 83));
        var packet = $$"""{"nID":8585,"nSeed":{{seed}},"nStar":{{mask}}}""";
        var result = await Call(api, packet);
        var coin = row["BattleCoin"].At((int)expected - 1);
        Assert.True(JsonNode.DeepEquals(coin, result["tbAward"]));
        Assert.Equal(coin.At(0).At(4).Num(), Get(1, 83));
        Assert.Equal(expected, CurrentBag().U("Star"));
        ReloadRogue();
        await Call(api, packet);
        Assert.Empty(sync.Custom);
        for (uint i = 0; i < expected; i++)
        {
            Assert.Equal(0u, CurrentBag().U("C"));
            await Call("BagRogue_LevelSelectAward", """{"nSelectIdx":1}""");
        }
        Assert.Equal(1u, CurrentBag().U("C"));
        Assert.Equal(expected, Get(142, 7));
        Assert.Equal(coin.At(0).At(4).Num(), Get(1, 83));
    }

    [Fact]
    public async Task Classic_failure_consumes_only_the_battle_receipt_then_allows_a_fresh_attempt()
    {
        await Call("RogueLogic_EnterRogue");
        await Call("RogueLogic_ClientMoveNext", """{"nID":10011}""");
        await Call("RogueLogic_FinishNode", """{"nID":10011,"nType":3}""");
        await Call("RogueLogic_ClientMoveNext", """{"nID":10023}""");
        const string enter = """{"nID":10023,"nType":1,"nState":1,"nLevelID":4302}""";
        const string settle = "Rogue_LevelSettlement";
        var seed = (await Call("RogueLogic_FinishNode", enter)).At(0).U("nSeed");
        var packet = JsonNode.Parse(enter)!.AsObject();
        packet["nSeed"] = seed;
        packet["nState"] = 3;
        Assert.Empty((await Call(settle, packet.ToJsonString())).List());
        ReloadRogue();
        packet["nState"] = 2;
        Assert.Empty((await Call(settle, packet.ToJsonString())).List());
        Assert.Equal(1u, Read(25, 2)["10023"].U("nState"));
        Assert.Equal(200u, Get(1, 19));
        packet["nSeed"] = (await Call("RogueLogic_FinishNode", enter)).At(0).U("nSeed");
        packet["tbHP"] = new JsonObject { ["4"] = 100 };
        await Call(settle, packet.ToJsonString(), true);
        packet["tbHP"] = false;
        await Call(settle, packet.ToJsonString(), true);
        packet["tbHP"] = new JsonObject();
        Assert.Single((await Call(settle, packet.ToJsonString())).List());
        Assert.Equal(230u, Get(1, 19));
        Assert.Equal(33u, Read(25, 1).U("nAvaActTimes"));
    }

    [Fact]
    public async Task Classic_daily_refresh_uses_three_unique_roles_and_one_buff_per_team_size()
    {
        const string root = "dlc/dlc1/rogue/";
        var reset = new DateTimeOffset(2026, 12, 26, 4, 0, 0, TimeSpan.FromHours(8)).ToUnixTimeSeconds();
        var today = OfflineActivityState.SignDay(reset);
        var before = OfflineActivityState.SignDay(reset - 1);
        Assert.Equal(before + 1, today);
        var day = ClassicRun.Daily(today);
        Assert.False(JsonNode.DeepEquals(day, ClassicRun.Daily(before)));
        Assert.True(JsonNode.DeepEquals(day, ClassicRun.Daily(OfflineActivityState.SignDay(reset + 86399))));
        var seen = new HashSet<uint>();
        for (uint n = 0; n < 35; n++)
        {
            var data = ClassicRun.Daily(today + n);
            var cards = data["tbDailyBuffRole"].List().Select(r => r.U("nID")).ToArray();
            Assert.Equal(3, cards.Distinct().Count());
            Assert.All(cards, id => Assert.NotNull(RogueData.Find(root + "role", id)));
            seen.UnionWith(cards);
            var tiers = data["tbDailyBuff"].List().Select(r => RogueData.Find(root + "dayupbuff", r.U("nID"), "Id").U("Lv"));
            Assert.Equal(new uint[] { 1, 2, 3 }, tiers);
        }
        Assert.Equal(RogueData.Rows(root + "role").Length, seen.Count);
        var wire = await Call("RogueLogic_FetchDailyBuff");
        await Call("RogueLogic_EnterRogue");
        ReloadRogue();
        await Call("RogueLogic_ResetRogue");
        Assert.True(JsonNode.DeepEquals(wire, await Call("RogueLogic_FetchDailyBuff")));
    }

    [Theory]
    [InlineData(1u, 10001u)]
    [InlineData(2u, 10002u)]
    [InlineData(3u, 10003u)]
    public async Task Classic_resume_preserves_moves_and_reset_clears_only_unpaid_run_progress(uint period, uint map)
    {
        player.SetStrAttr(25, 1, $$"""{"nID":{{period}}}""");
        await Call("RogueLogic_ResetRogue");
        Assert.Equal(map, Read(25, 1).U("nMapID"));
        Assert.Equal(35u, Read(25, 1).U("nAvaActTimes"));
        Assert.Equal(35u, Read(25, 1).U("nUpperActTimes"));
        await Call("RogueLogic_ClientMoveNext", """{"nID":10011}""");
        ReloadRogue();
        await Call("RogueLogic_EnterRogue");
        Assert.Equal(34u, Read(25, 1).U("nAvaActTimes"));
        Assert.Equal(1u, Read(25, 1).U("nUsedActTimes"));
        await Call("RogueLogic_ClientMoveNext", """{"nID":10011}""", true);
        Set(7, 8001, 4);
        Set(7, 8046, 3);
        Set(7, 18233, 4);
        await Call("RogueLogic_ResetRogue");
        Assert.Equal(0u, Get(7, 8001));
        Assert.Equal(3u, Get(7, 8046));
        Assert.Equal(4u, Get(7, 18233));
        Assert.Equal(0u, Read(25, 1).U("nUsedActTimes"));
        Assert.Equal(35u, Read(25, 1).U("nAvaActTimes"));
        Assert.Equal(200u, Get(1, 19));
    }

    [Fact]
    public async Task Classic_shop_refill_caps_moves_and_reset_invalidates_battle_receipt()
    {
        await Call("RogueLogic_EnterRogue");
        await Call("RogueLogic_ClientMoveNext", """{"nID":10011}""");
        const string stock = """{"10011":[{"nGoodsID":2001,"nBuyState":0}]}""";
        const string buy = """{"nID":10011,"nType":3,"nGoodsID":2001}""";
        player.SetStrAttr(25, 10, stock);
        await Call("RogueLogic_FinishNode", buy);
        Assert.Equal(35u, Read(25, 1).U("nAvaActTimes"));
        player.SetStrAttr(25, 10, stock);
        await Call("RogueLogic_FinishNode", buy, true);
        Assert.Equal(180u, Get(1, 19));
        await Call("RogueLogic_FinishNode", """{"nID":10011,"nType":3}""");
        await Call("RogueLogic_ClientMoveNext", """{"nID":10023}""");
        var seed = (await Call("RogueLogic_FinishNode",
            """{"nID":10023,"nType":1,"nState":1,"nLevelID":4302}""")).At(0).U("nSeed");
        var receipt = $$"""{"nID":10023,"nType":1,"nLevelID":4302,"nState":2,"nSeed":{{seed}},"tbKill":{"1":2,"3":1} }""";
        ReloadRogue();
        await Call("Rogue_LevelSettlement", receipt);
        Assert.Equal(210u, Get(1, 19));
        ReloadRogue();
        await Call("Rogue_LevelSettlement", receipt);
        Assert.Equal(210u, Get(1, 19));
        await Call("RogueLogic_ResetRogue");
        await Call("Rogue_LevelSettlement", receipt, true);
        Assert.Equal(200u, Get(1, 19));
    }
}
