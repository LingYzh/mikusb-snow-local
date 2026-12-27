using MikuSB.GameServer.Game.Festival;
using MikuSB.GameServer.Server.CallGS;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace MikuSB.GameServer.Tests.Festival;

public sealed partial class FestivalContracts
{
    [Fact]
    public async Task ReturningBoardsUseSeparateMissionLedgersAndSingleGameBuildingCounts()
    {
        const string open = "RichmanLogic_EnterMap", finish = "RichmanLogic_MapSettlement";
        var board = new { nId = 4, nMapId = 1, bContinue = false };
        var seed = (await Send(open, board)).U("nSeed");
        var args = new { nSeed = seed, activityId = 4, mapId = 1, nRank = 1,
            tbLog = new[] { 0, 0, 0, 0, 10000000 }, tbLevelNum = new Dictionary<int, int> { [2] = 2, [3] = 1 } };
        p.Set(121, 11, 5400);
        Assert.NotNull((await Send(open, new { board.nId, board.nMapId, bContinue = "invalid" }))["sErr"]);
        Assert.Equal(5400u, p.Get(121, 11));
        Assert.NotNull((await SendAs(NewPlayer(), finish, args))["sErr"]);
        Assert.NotNull((await Send(finish, args with { nRank = 0 }))["sErr"]);
        Assert.NotNull((await Send(finish, args with { nRank = 3 }))["sErr"]); // Map 1 has only two players.
        Assert.Equal(0u, p.Get(14, 20798));
        Assert.Equal(20u, (await Send(finish, args)).U("RewardNum"));
        await Send(finish, args);
        Assert.Equal(5400u << 1, p.Get(14, 20798));
        Assert.Equal(4u, p.Get(14, 20802));
        Assert.Equal(2u, p.Get(14, 20803));
        Assert.Equal(2u, p.Get(14, 20804));
        Assert.Equal(40u, p.Get(14, 20806));
        Assert.Equal(0u, p.Get(14, 30025));

        seed = (await Send(open, board)).U("nSeed");
        Assert.Equal(0u, p.Get(121, 11));
        p.Set(121, 11, 4800);
        seed = (await Send(open, board with { bContinue = true })).U("nSeed");
        Assert.Equal(4800u, p.Get(121, 11));
        var restored = NewPlayer(p);
        var again = new { nSeed = seed, args.activityId, args.mapId, args.nRank, tbLevelNum = new[] { 0, 1, 3 } };
        Assert.NotNull((await SendAs(restored, finish, args))["sErr"]);
        Assert.Equal(20u, (await SendAs(restored, finish, again)).U("RewardNum"));
        Assert.Equal(10000u << 1, restored.Get(14, 20798));
        Assert.Equal(4u, restored.Get(14, 20802));
        Assert.Equal(6u, restored.Get(14, 20803));
        Assert.Equal(4u, restored.Get(14, 20804));
        Assert.Equal(80u, restored.Get(14, 20806));
        var third = await SendAs(restored, open, board);
        var loss = args with { nSeed = third.U("nSeed"), nRank = 2, tbLog = new[] { 2, 1, 0, 4, 100 } };
        Assert.Equal(10u, (await SendAs(restored, finish, loss)).U("RewardNum"));
        Assert.Equal(4u, restored.Get(14, 20805));
        Assert.Equal(100u, restored.Get(14, 20806));
        var old = await SendAs(restored, open, board with { nId = 2 });
        restored.Set(121, 11, 250);
        await SendAs(restored, finish, args with { nSeed = old.U("nSeed"), activityId = 2 });
        Assert.Equal(500u, restored.Get(14, 30025));
        Assert.Equal(4u, restored.Get(14, 30031));
        Assert.Equal(4u, restored.Get(14, 20804));
        Assert.Equal(0u, p.Get(14, 30025));
    }

    [Fact]
    public async Task LoveEndingsClaimThroughDlcEvenWhenDreamQuestHasTheSameId()
    {
        const string quick = "RichManLoveLogic_QuickGetReward";
        var claim = new { tbIdList = new[] { 20207, 20211, 20211, 7150, 7322 } };
        var periods = FestivalData.Rows("challenge/chess/chess");
        Assert.Equal(4, periods.Length);
        p.Set(7, 20207, 200);
        foreach (var period in periods)
        {
            Assert.All(new[] { "Daily", "Weekly", "Normal" }, key => Assert.Empty(period[key].Ids()));
            p.Set(12, 0, period.U("ID"));
            Assert.NotNull((await Send(quick, claim))["sErr"]);
        }
        var begin = await Send("RichManLoveLogic_EnterMap", new { nId = 3, nMapId = 1 });
        var ending = new { nId = 20, nMapId = 1 };
        Assert.NotNull((await Send("RichManLoveLogic_SettlementUnlockEnd", ending with { nMapId = 2 }))["sErr"]);
        Assert.Null((await Send("RichManLoveLogic_SettlementUnlockEnd", ending))["sErr"]);
        Assert.Equal(2u, p.Get(14, 20207));
        Assert.Equal(0u, p.Get(14, 20208));
        var settle = new { mapId = 1, nSeed = begin.U("nSeed"), activityId = 2 };
        await Send("RichManLoveLogic_MapSettlement", settle);
        await Send("RichManLoveLogic_MapSettlement", settle);
        Assert.NotNull((await Send("RichManLoveLogic_SettlementUnlockEnd", ending with { nId = 21 }))["sErr"]);
        Assert.Equal(0u, p.Get(14, 20208));
        Assert.Null((await Send("RichManLoveLogic_SettlementUnlockEnd", ending))["sErr"]);
        Assert.Equal(2u, p.Get(14, 20211));
        Assert.Equal(2u, p.Get(14, 20212));
        Assert.NotNull((await Send(quick, claim))["sErr"]);
        var restored = NewPlayer(p);
        var dlc = new ExplorationAchievement();
        var args = JsonSerializer.SerializeToNode(claim);
        using var data = new BoardClaimFixture(restored.Player);
        data.RejectInventory();
        var (rejected, sync) = await dlc.Execute(restored.Player, "AchievementDLC_QuickGetReward", args);
        Assert.NotNull(rejected["sErr"]);
        Assert.Empty(rejected["tbRewards"]!.AsArray());
        Assert.Equal(0, sync?.CalculateSize() ?? 0);
        Assert.Equal(2u, restored.Get(14, 20207));
        Assert.Equal(2u, restored.Get(14, 20211));
        Assert.Empty(restored.Player.InventoryManager.InventoryData.Items);
        data.CheckSaved(false);
        data.AllowInventory();
        var (receipt, _) = await dlc.Execute(restored.Player, "AchievementDLC_QuickGetReward", args);
        data.CheckSaved(true);
        Assert.Equal(2, receipt["tbRewards"]!.AsArray().Count);
        Assert.Equal(3u, restored.Get(14, 20207));
        Assert.Equal(3u, restored.Get(14, 20211));
        Assert.Equal(200u, restored.Get(7, 20207));
        Assert.Equal(2u, p.Get(14, 20207));
        var (again, _) = await dlc.Execute(NewPlayer(restored).Player, "AchievementDLC_QuickGetReward", args);
        Assert.NotNull(again["sErr"]);
        Assert.Empty(again["tbRewards"]!.AsArray());
    }
}
