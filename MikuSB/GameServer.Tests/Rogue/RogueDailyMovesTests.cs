using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Rogue;
using Xunit;

namespace MikuSB.GameServer.Tests.Rogue;

public sealed partial class RogueContracts
{
    [Theory]
    [InlineData(1u, "RogueLogic_EnterRogue")]
    [InlineData(2u, "RogueLogic_FetchDailyBuff")]
    [InlineData(3u, "RogueLogic_EnterRogue")]
    public async Task Classic_daily_moves_refill_one_route_without_resetting_progress(uint period, string refresh)
    {
        var day = OfflineActivityState.SignDayNow();
        player.SetStrAttr(25, 1, $$"""{"nID":{{period}}}""");
        await Call("RogueLogic_ResetRogue");
        await Call("RogueLogic_ClientMoveNext", """{"nID":10011}""");
        var checkpoint = Read(25, 2);
        var stock = Read(25, 10);
        Set(7, 8001, 4);
        Set(7, 8046, 3);
        var info = Read(25, 1).AsObject();
        Assert.Equal(day, info.U("nLastActDay"));
        Assert.Equal(34u, info.U("nAvaActTimes"));
        info["nLastActDay"] = day - 3;
        player.SetStrAttr(25, 1, info.ToJsonString());
        ReloadRogue();
        await Call(refresh);
        Assert.Equal(day, Read(25, 1).U("nLastActDay"));
        Assert.Equal(35u, Read(25, 1).U("nAvaActTimes"));
        Assert.Equal(35u, Read(25, 1).U("nUpperActTimes"));
        Assert.Equal(1u, Read(25, 1).U("nUsedActTimes"));
        Assert.True(JsonNode.DeepEquals(checkpoint, Read(25, 2)));
        Assert.True(JsonNode.DeepEquals(stock, Read(25, 10)));
        Assert.Equal(4u, Get(7, 8001));
        Assert.Equal(3u, Get(7, 8046));
        Assert.Equal(200u, Get(1, 19));
        Assert.Contains(player.ToShiftedAttrKey(25, 1), sync.CustomStr.Keys);
        await Call("RogueLogic_FinishNode", """{"nID":10011,"nType":3}""");
        await Call("RogueLogic_ClientMoveNext", """{"nID":10023}""");
        await Call(refresh);
        Assert.Equal(34u, Read(25, 1).U("nAvaActTimes"));
        Assert.False(sync.CustomStr.ContainsKey(player.ToShiftedAttrKey(25, 1)));
        await Call("RogueLogic_ResetRogue");
        Assert.Equal(0u, Get(7, 8001));
        Assert.Equal(3u, Get(7, 8046));
        Assert.Equal(0u, Read(25, 1).U("nUsedActTimes"));
        Assert.Equal(35u, Read(25, 1).U("nAvaActTimes"));
        Assert.Equal(day, Read(25, 1).U("nLastActDay"));
    }

    [Fact]
    public async Task Classic_undated_future_and_overfull_saves_keep_their_balances()
    {
        var day = OfflineActivityState.SignDayNow();
        await Call("RogueLogic_EnterRogue");
        var info = Read(25, 1).AsObject();
        info.Remove("nLastActDay");
        info["nAvaActTimes"] = 3;
        player.SetStrAttr(25, 1, info.ToJsonString());
        await Call("RogueLogic_EnterRogue");
        Assert.Equal(3u, Read(25, 1).U("nAvaActTimes"));
        Assert.Equal(day, Read(25, 1).U("nLastActDay"));
        info["nLastActDay"] = day + 1;
        player.SetStrAttr(25, 1, info.ToJsonString());
        await Call("RogueLogic_EnterRogue");
        Assert.Equal(3u, Read(25, 1).U("nAvaActTimes"));
        Assert.Equal(day + 1, Read(25, 1).U("nLastActDay"));
        info["nLastActDay"] = day - 1;
        info["nAvaActTimes"] = 41;
        info["nUpperActTimes"] = 47;
        player.SetStrAttr(25, 1, info.ToJsonString());
        await Call("RogueLogic_FetchDailyBuff");
        Assert.Equal(41u, Read(25, 1).U("nAvaActTimes"));
        Assert.Equal(47u, Read(25, 1).U("nUpperActTimes"));
    }
}
