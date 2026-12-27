using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Rogue;
using Xunit;

namespace MikuSB.GameServer.Tests.Rogue;

public sealed partial class RogueContracts
{
    private JsonNode CurrentBag() => Read(61, 1)["N" + Get(142, 6)]!;

    [Fact]
    public async Task Backpack_run_traverses_all_three_maps_and_finishes_once()
    {
        var open = await Call("BagRogue_CheckOpenAct");
        Assert.Equal(3u, open.U("nId"));
        Assert.True((await Call("BagRogue_FirstEnter"))["bSet"].Yes());
        Assert.False((await Call("BagRogue_FirstEnter"))["bSet"].Yes());
        await Call("BagRogue_SaveTrialCard", """{"tbTrial":[103185,0,0]}""");
        Assert.Equal(103185u, Get(142, 9));
        await Call("BagRogue_CheckNewMapNode");
        await Call("BagRogue_CheckNewMapNode", reject: true);
        await Call("BagRogue_NodeWalk", """{"nNodeId":232020}""", true);
        var maps = RogueData.Rows("dlc/bag_rogue/mapnode");
        HashSet<uint> visited = [];
        for (var step = 0; step < 50; step++)
        {
            var map = Get(142, 4);
            visited.Add(map);
            var previous = Get(142, 6);
            var next = maps.First(r => r.U("Id") == map &&
                (previous == 0 ? r["PreNode"].Ids().Length == 0 : r["PreNode"].Ids().Contains(previous)));
            var node = next.U("NodeId");
            await Call("BagRogue_NodeWalk", $$"""{"nNodeId":{{node}}}""");
            var current = CurrentBag();
            var type = current.U("T");
            if (type == 2)
            {
                await Call("BagRogue_SelectAdventure", """{"nSelectIdx":1}""");
                continue;
            }
            if (type == 3)
            {
                Assert.NotEmpty(current["D"].List());
                await Call("BagRogue_RefreshStore");
                await Call("BagRogue_StoreBuyItem", """{"nSelectIdx":1}""");
                await Call("BagRogue_StoreBuyItem", """{"nSelectIdx":1}""", true);
                continue;
            }
            var level = current["D"].At(type == 6 ? 1 : 0).Num();
            if (type == 5) level = RogueData.Find("dlc/bag_rogue/story", level, "Id").U("BossLevel");
            if (type == 6)
            {
                Assert.Equal(3, visited.Count);
                var save = $$"""{"nNodeId":{{node}},"nUniqueId":1}""";
                await Call("BagRogue_SaveItemToExternStorage", save);
                await Call("BagRogue_SaveItemToExternStorage", save, true);
                var seed = (await Call("BagRogue_EnterLevel", $$"""{"nID":{{level}}}""")).U("nSeed");
                await Call("BagRogue_LevelSettlement",
                    $$"""{"nID":{{level}},"nSeed":{{seed}},"nTime":120,"nScore":12345,"tbRoleFormation":[[103185,true]]}""");
                Assert.Equal(12345u, Read(61, 5).U("TotalBestScore"));
                break;
            }
            if (step == 0)
            {
                await Call("BagRogue_LevelMoppingUp", $$"""{"nID":{{level}}}""");
                Assert.Equal(1u, Get(1, 103));
                await Call("BagRogue_LevelMoppingUp", $$"""{"nID":{{level}}}""", true);
                await Call("BagRogue_AwardRefresh");
                Assert.Equal(2u, Get(142, 13));
            }
            else
            {
                var seed = (await Call("BagRogue_EnterLevel", $$"""{"nID":{{level}}}""")).U("nSeed");
                var input = $$"""{"nID":{{level}},"nSeed":{{seed}},"nStar":1}""";
                await Call("BagRogue_LevelSettlement", input);
                var coins = Get(1, 83);
                await Call("BagRogue_LevelSettlement", input);
                Assert.Equal(coins, Get(1, 83));
            }
            for (var n = 0; n < 4 && CurrentBag().U("C") == 0; n++)
                await Call("BagRogue_LevelSelectAward", """{"nSelectIdx":1}""");
            Assert.Equal(1u, CurrentBag().U("C"));
            // Keep enough warehouse space to exercise the route independently of manual layout.
            while (Get(142, 7) > 5)
            {
                var last = Enumerable.Range(2, 99).Last(i => Get(142, 31 + 3 * (uint)(i - 1)) > 0);
                await Call("BagRogue_SellItem", $$"""{"nUniqueId":{{last}}}""");
            }
        }
        Assert.Equal(6u, CurrentBag().U("T"));
        await Call("BagRogue_ExFightLog", """{"BagRogueLevel":["1","2","3","4","5"]}""");
        var result = await Call("BagRogue_NodeFinish");
        Assert.NotEmpty(result["tbAward"].List());
        var cash = Get(1, 85);
        Assert.True(cash > 0);
        await Call("BagRogue_NodeFinish", reject: true);
        Assert.Equal(cash, Get(1, 85));
        await Call("BagRogue_SelectExternStorageItem", """{"tbUniqueId":[1]}""");
        Assert.Equal(1u, Get(142, 16));
        await Call("BagRogue_CheckNewMapNode");
        Assert.Equal(Get(142, 401), Get(142, 31));
        await Call("BagRogue_NodeFinish");
        await Call("BagRogue_RemoveExternStorageItem", """{"nUniqueId":1}""");
        Assert.Equal(0u, Get(142, 401));
        Assert.Equal(0u, Get(142, 16));
    }

    [Fact]
    public async Task Backpack_layout_upgrade_craft_and_reforge()
    {
        await Call("BagRogue_CheckOpenAct");
        Set(142, 4, 1);
        Set(142, 6, 1055);
        Set(142, 3, 20);
        Set(1, 83, 1000);
        player.SetStrAttr(61, 1, """{"N1055":{"T":3,"C":1}}""");
        for (uint uid = 1; uid <= 4; uid++)
        {
            Set(142, 31 + (uid - 1) * 3, (uid << 16) | 1011);
            Set(142, 32 + (uid - 1) * 3, 1 << 16);
        }
        await Call("BagRogue_EquipBag", """{"tbList":[[1,false,21,0],[2,false,22,1]]}""");
        await Call("BagRogue_EquipBag", """{"tbList":[[2,false,21,0]]}""", true);
        Assert.Equal(22u, Read(61, 2)["A2"].At(0).Num());
        await Call("BagRogue_UpgradeItem", """{"nUniqueA":1,"nUniqueB":2}""");
        Assert.Equal(1012u, Get(142, 31) & 65535);
        Assert.Equal(0u, Get(142, 34));
        await Call("BagRogue_ReforgeItem", """{"nUniqueId":1,"tbAffixIdx":[1]}""");
        Assert.Equal(1u, Get(142, 18));
        await Call("BagRogue_DoCraftItem", """{"nUniqueIdA":3,"nUniqueIdB":4}""");
        Assert.Equal(3, CurrentBag()["CD"].List().Count);
        Assert.All(CurrentBag()["CD"].Ids(), id => Assert.Equal(2u, RogueData.Find("dlc/bag_rogue/jigsaw", id).U("Quality")));
        await Call("BagRogue_SelectCraftItem", """{"nIndex":2}""");
        await Call("BagRogue_SelectCraftItem", """{"nIndex":2}""", true);
        Assert.Equal(1u, Get(142, 17));
        Set(142, 40, (4u << 16) | 1013);
        await Call("BagRogue_DoCraftItem", """{"nUniqueIdA":1,"nUniqueIdB":4}""");
        Assert.Equal(3, CurrentBag()["CD"].List().Count);
        Assert.All(CurrentBag()["CD"].Ids(), id => Assert.Equal(3u, RogueData.Find("dlc/bag_rogue/jigsaw", id).U("Quality")));
    }

    [Fact]
    public async Task Classic_shop_formation_move_fight_retry_and_reset()
    {
        await Call("RogueLogic_ShowOpenStory");
        var daily = await Call("RogueLogic_FetchDailyBuff");
        Assert.NotEmpty(daily["tbDailyBuff"].List());
        await Call("RogueLogic_EnterRogue");
        await Call("RogueLogic_ClientMoveNext", """{"nID":10023}""", true);
        await Call("RogueLogic_ClientMoveNext", """{"nID":10011}""");
        await Call("RogueLogic_VisitShop", """{"nNodeID":10011}""");
        await Call("RogueLogic_RefreshShopGoods", """{"nNodeID":10011}""");
        var goods = Read(25, 10)["10011"].At(0).U("nGoodsID");
        var trial = RogueData.Find("dlc/dlc1/rogue/goods", goods).U("TrialID");
        var buy = $$"""{"nID":10011,"nType":3,"nGoodsID":{{goods}}}""";
        await Call("RogueLogic_FinishNode", buy);
        await Call("RogueLogic_FinishNode", buy, true);
        Assert.Equal(1u, Read(25, 10)["10011"].At(0).U("nBuyState"));
        await Call("RogueLogic_ChangeFormation", $$"""{"tbFormation":[[{{trial}},true],[0],[0]]}""");
        Assert.Equal(trial, Read(25, 5).At(0).U("RoleID"));
        await Call("RogueLogic_FinishNode", """{"nID":10011,"nType":3}""");
        await Call("RogueLogic_ClientMoveNext", """{"nID":10023}""");
        var seed = (await Call("RogueLogic_FinishNode", """{"nID":10023,"nType":1,"nState":1,"nLevelID":4302}""")).At(0).U("nSeed");
        Assert.True(seed > 0);
        var settle = $$"""{"nID":10023,"nType":1,"nState":2,"nLevelID":4302,"nSeed":{{seed}},"tbHP":[0]}""";
        var before = Get(1, 19);
        await Call("Rogue_LevelSettlement", settle);
        await Call("Rogue_LevelSettlement", settle);
        Assert.Equal(before + 30, Get(1, 19));
        Assert.Equal(1u, Read(25, 3)[trial + "_T"].U("nIsDead"));
        Assert.Equal(2u, Read(25, 2)["10023"].U("nState"));
        await Call("RogueLogic_ResetRogue");
        Assert.Equal(10001u, Read(25, 1).U("nCurNode"));
        Assert.Empty(Read(25, 5).List());
        Assert.Equal(200u, Get(1, 19));
    }
}
