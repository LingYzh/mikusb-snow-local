using MikuSB.GameServer.Game.Festival;
using System.Text.Json.Nodes;
using Xunit;

namespace MikuSB.GameServer.Tests.Festival;

public sealed partial class FestivalContracts
{
    private const string RogueRoom = "DonoDuelRogue_RoomSettlement";
    private const string RogueEnd = "DonoDuelRogue_LevelSettlement";

    private async Task<uint> StartRogue()
    {
        await StartDuel();
        var formation = new { nType = 1, tbFormation = new[] { 1 } };
        Assert.Null((await Send("DonoDuel_ChangeFormation", formation))["sError"]);
        var seed = (await Send("DonoDuelRogue_EnterLevel", new { nID = 5500, nTeamID = 1 })).U("nSeed");
        Assert.NotEqual(0u, seed);
        return seed;
    }

    [Fact]
    public async Task AllRogueRoomsUseTheirOwnPoolAndReplayWithoutFreshDrops()
    {
        var seed = await StartRogue();
        p.Set(4, 64107, 1); // No fixed tutorial drop.
        var rooms = FestivalData.Rows("dlc/DonoDuel/DonoRogue/donorogue_level");
        var pools = FestivalData.Rows("dlc/DonoDuel/donoduel_catch_room_heropool");
        var seen = new HashSet<uint>();
        var disabled = new List<uint>();
        uint[] path = [5500, 5501, 6111, 6121, 6131, 6211, 6221, 6241, 6251, 6311, 6321, 6341, 6351, 6412, 6421];
        foreach (var next in path)
        {
            var step = p.Get(185, 502);
            var choices = rooms.Where(r => r.U("CatchID") == step ||
                step == 14 && r.U("Point") == 1 || step == 15 && r.U("Stage") == 4 && r.U("RoomID") == 2);
            foreach (var choice in choices)
            {
                var room = choice.U("LevelID");
                Assert.True(seen.Add(room));
                var copy = NewPlayer(p);
                var count = copy.Get(185, 3);
                var cash = copy.Get(1, 127);
                var args = new { nLevelID = 5500, nRoomId = room, nSeed = seed, nCatchId = step };
                var ack = await SendAs(copy, RogueRoom, args);
                if (choice.U("Weight") == 0)
                {
                    disabled.Add(room);
                    Assert.NotNull(ack["sErr"]);
                    Assert.Equal(step, copy.Get(185, 502));
                    Assert.Equal(count, copy.Get(185, 3));
                    Assert.Equal(cash, copy.Get(1, 127));
                    continue;
                }
                Assert.True(ack["sErr"] == null, $"Room {room} was rejected at checkpoint {step}.");
                var kind = choice.U("RoomType");
                var pool = pools.SingleOrDefault(r => r.U("Phase") == choice.U("Stage") && r.U("RoomType") == kind);
                uint money = 0, cards = 0;
                if (pool == null) Assert.Null(ack["tbAward"]);
                else
                {
                    money = pool["Currency"].At(1);
                    cards = pool.U("Number");
                    var award = ack["tbAward"]!;
                    Assert.Equal(new[] { 63u, money }, award["tbCash"].Ids());
                    var ids = award["tbHeroCard"].Ids();
                    Assert.Equal(cards, (uint)ids.Distinct().Count());
                    Assert.All(ids, id => Assert.NotEqual(0u, copy.Get(185, 1001 + 10 * (id - 1)) >> 16));
                }
                var replay = NewPlayer(copy);
                Assert.True(JsonNode.DeepEquals(ack, await SendAs(replay, RogueRoom, args)));
                Assert.Equal(step + 1, replay.Get(185, 502));
                Assert.Equal(count + cards, replay.Get(185, 3));
                Assert.Equal(cash + money, replay.Get(1, 127));
                if (kind is >= 1 and <= 9) Assert.Equal(p.Get(185, 520 + kind) + 1, replay.Get(185, 520 + kind));
            }
            Assert.Null((await Send(RogueRoom, new { nLevelID = 5500, nRoomId = next, nSeed = seed, nCatchId = step }))["sErr"]);
        }
        Assert.Equal(68, seen.Count);
        Assert.Equal(new uint[] { 6216, 6227, 6248, 6315, 6353, 6429 }, disabled.Order());
    }

    [Fact]
    public async Task RogueLoopUsesCarriedTemplatesAndCashSkillsWithoutDoubleDisplayingTotals()
    {
        var seed = await StartRogue();
        p.Set(186, 202, 7);
        p.Set(185, 91, (1u << 19) - 1); // Includes three +10% exploration currency nodes.
        var args = new { nLevelID = 5500, nRoomId = 5500, nSeed = seed, nCatchId = 1, tbIdList = new[] { 1 } };
        Assert.NotNull((await SendAs(NewPlayer(), RogueRoom, args))["sErr"]);
        await Send(RogueRoom, args);
        args = args with { nRoomId = 6412, nCatchId = 2 };
        Assert.NotNull((await Send(RogueRoom, args with { tbIdList = new[] { 1, 5 } }))["sErr"]);
        Assert.NotNull((await Send(RogueRoom, args with { tbIdList = new[] { 1, 1 } }))["sErr"]);
        Assert.NotNull((await Send(RogueRoom, args with { nSeed = seed + 1 }))["sErr"]);
        Assert.NotNull((await Send(RogueRoom, args with { nCatchId = 14 }))["sErr"]);
        Assert.Equal(2u, p.Get(185, 502));
        Assert.Equal(2000u, p.Get(1, 127));
        var restored = NewPlayer(p);
        for (var step = 14; step <= 23; step++)
        {
            if (step > 14) args = args with { nRoomId = 6421, nCatchId = step };
            var award = (await SendAs(restored, RogueRoom, args))["tbAward"]!;
            Assert.Equal(new uint[] { 63, 780 }, award["tbCash"].Ids());
            Assert.Equal(6, award["tbHeroCard"]!.AsArray().Count);
            foreach (var id in award["tbHeroCard"].Ids()) Assert.Equal(1u, restored.Get(185, 1001 + (id - 1) * 10) >> 16);
            restored = NewPlayer(restored);
        }
        var final = args with { nRoomId = 6411, nCatchId = 24 };
        var result = await SendAs(restored, RogueEnd, final);
        Assert.Empty(result["tbAward"]!["tbHeroCard"]!.AsArray());
        Assert.Equal(new uint[] { 63, 0 }, result["tbAward"]!["tbCash"].Ids());
        Assert.True(JsonNode.DeepEquals(result, await SendAs(restored, RogueEnd, final)));
        Assert.Equal(9800u, restored.Get(1, 127)); // Task 101 and ten 780-currency drops.
        Assert.Equal(63u, restored.Get(185, 3));
        Assert.Equal(1u, restored.Get(185, 5));
        Assert.Equal(2000u, p.Get(1, 127));
    }

    [Fact]
    public async Task RogueUnfinishedRoomPaysNothingAndCanOnlyFinishAsFailed()
    {
        var seed = await StartRogue();
        var args = new { nLevelID = 5500, nRoomId = 5500, nSeed = seed, nCatchId = 1 };
        await Send(RogueRoom, args);
        args = args with { nRoomId = 5501, nCatchId = 2 };
        var failed = new { args.nLevelID, args.nRoomId, args.nSeed, args.nCatchId, bUnfinished = true };
        Assert.NotNull((await Send(RogueRoom, new { args.nLevelID, args.nRoomId, args.nSeed, args.nCatchId, bUnfinished = 0 }))["sErr"]);
        Assert.Empty((await Send(RogueRoom, failed)).AsObject());
        Assert.Empty((await Send(RogueRoom, failed)).AsObject());
        Assert.NotNull((await Send(RogueRoom, args))["sErr"]);
        Assert.NotNull((await Send(RogueRoom, args with { nRoomId = 6111, nCatchId = 3 }))["sErr"]);
        Assert.NotNull((await Send(RogueEnd, args))["sErr"]);
        var exit = new { args.nLevelID, args.nRoomId, args.nSeed, nCatchId = 3, bFail = true };
        var restored = NewPlayer(p);
        var receipt = await SendAs(restored, RogueEnd, exit);
        Assert.NotNull(receipt["tbAward"]);
        Assert.True(JsonNode.DeepEquals(receipt, await SendAs(restored, RogueEnd, exit)));
        Assert.NotNull((await SendAs(restored, RogueEnd, exit with { bFail = false }))["sErr"]);
        Assert.Equal(2000u, restored.Get(1, 127));
        Assert.Equal(3u, restored.Get(185, 3));
        Assert.Equal(1u, restored.Get(185, 5));
        Assert.Equal(0u, restored.Get(185, 521));
        Assert.Equal(0u, restored.Get(185, 502));
    }
}
