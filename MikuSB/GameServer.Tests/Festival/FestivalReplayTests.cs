using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Festival;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.GameServer.Server.CallGS.Handlers.DreamCard;
using MikuSB.Proto;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace MikuSB.GameServer.Tests.Festival;

public sealed partial class FestivalContracts
{
    // Reconstruct just the persisted attributes. Never share references, including private receipts.
    private FestivalPlayer NewPlayer(FestivalPlayer? from = null)
    {
        var other = fixture.NewPlayer();
        if (from != null)
        {
            foreach (var a in from.Player.Data.Attrs) other.Data.Attrs.Add(new() { Gid = a.Gid, Sid = a.Sid, Val = a.Val });
            foreach (var a in from.Player.Data.StrAttrs) other.Data.StrAttrs.Add(new() { Gid = a.Gid, Sid = a.Sid, Val = a.Val });
        }
        FestivalLogin.Initialize(other);
        return new FestivalPlayer(other, new NtfSyncPlayer());
    }

    private static async Task<JsonNode> SendAs(FestivalPlayer target, string api, object args)
    {
        var (response, _) = await Handlers[api].Execute(target.Player, api, JsonSerializer.SerializeToNode(args));
        Assert.Null(response.Parent);
        return response;
    }

    [Theory]
    [InlineData(46, 31, 20000, 25000, 132000, 138000)]
    [InlineData(47, 31, 24000, 30000, 110000, 115000)]
    [InlineData(48, 32, 10000, 15000, 48000, 54000)]
    [InlineData(49, 32, 12000, 18000, 40000, 45000)]
    public async Task FishFinishReceivesMeatAndBaitDimensions(uint bait, uint id, uint minLen, uint maxLen, uint minWt, uint maxWt)
    {
        p.Set(128, 13001, 325);
        p.Set(128, 13007, id == 32 ? 2u : 1u);
        p.Set(1, bait * 2 + 1, 2);
        var cast = new { nNodeID = 140, nSelectBait = bait };
        Assert.Equal(id, (await Send("FishingServer_BeginFishing", cast)).U("nfishid"));
        var attempt = new { nState = 1 };
        Assert.NotNull((await SendAs(NewPlayer(), "FishingServer_EndFishing", attempt))["sError"]);
        Assert.NotNull((await Send("FishingServer_EndFishing", new { nState = 2 }))["sError"]);
        var restored = NewPlayer(p);
        var info = (await SendAs(restored, "FishingServer_EndFishing", attempt))["tbFishInfo"]!;
        Assert.Equal(id, info.U("nID"));
        Assert.Equal(1u, info.U("nCaughtNum"));
        Assert.InRange(info.U("nLength"), minLen, maxLen);
        Assert.InRange(info.U("nWeight"), minWt, maxWt);
        // uw_fight_fish_finish.lua displays tbDrops and directly unpacks tbMeatInfo[2][1].
        Assert.Equal(new uint[] { 5, 25, 1, 3, 1 }, info["tbMeatInfo"]![1]![0].Ids());
        Assert.Equal(2u, Assert.Single(info["tbDrops"]!.AsArray()).At(2));
        Assert.Equal(1u, restored.Get(1, bait * 2 + 1));
        Assert.Equal(2u, p.Get(1, bait * 2 + 1));
        Assert.Equal(0u, restored.Get(32, 1));
        Assert.Equal(0u, restored.Get(32, 5));
        Assert.Equal(info.U("nLength"), restored.Get(32, 20002 + 10 * id));
        Assert.Equal(info.U("nWeight"), restored.Get(32, 20003 + 10 * id));
        Assert.NotNull((await SendAs(NewPlayer(restored), "FishingServer_EndFishing", attempt))["sError"]);
    }

    [Fact]
    public async Task FishingDailyResetLeavesLifetimeAndClaimFlagsIntact()
    {
        var day = OfflineActivityState.SignDayNow();
        p.Set(32, 1, 100);
        p.Set(32, 5, 2);
        p.Set(32, 20, 6);
        p.Set(32, 10221, 50);
        p.Set(32, 10111, 60);
        p.Set(32, 20011, 9);
        p.Set(1, 77, 1);
        var cast = new { nNodeID = 22, nSelectBait = 38 };
        Assert.NotNull((await Send("FishingServer_BeginFishing", cast))["sError"]);
        Assert.False(FestivalLogin.RefreshDay(p.Player, p.Sync, day));
        p.Player.SessionDay = day;
        var sync = OfflineActivityState.RefreshSessionDay(p.Player, day + 1);
        Assert.NotNull(sync);
        Assert.Equal(0u, sync.Custom[p.Player.ToShiftedAttrKey(32, 10221)]);
        Assert.Equal(0u, p.Get(32, 5));
        Assert.Equal(100u, p.Get(32, 1));
        Assert.Equal(6u, p.Get(32, 20));
        Assert.Equal(60u, p.Get(32, 10111));
        Assert.Equal(9u, p.Get(32, 20011));
        Assert.True((await Send("FishingServer_BeginFishing", cast)).U("nfishid") > 0);
        Assert.Null((await Send("FishingServer_EndFishing", new { nState = 0 }))["tbFishInfo"]);
        Assert.Equal(1u, p.Get(1, 77));
        Assert.NotNull((await Send("FishingServer_EndFishing", new { nState = 1 }))["sError"]);
    }

    [Fact]
    public async Task EndlessArchiveReplayAndOrdinaryRunAreIsolated()
    {
        const string api = "DreamCard_EndlessLevelSettlement";
        Assert.Equal("DreamCard_LevelSettlement", CallGSRouter.FailureCallback(api));
        var start = DreamCard_EnterLevel.Start(p, new JsonObject { ["nID"] = 104, ["nType"] = 3 });
        Assert.NotEqual(0u, start.U("nSeed"));
        var save = JsonNode.Parse("""[{"id":601,"data":{"LevelId":104,"nScore":240,"Stage":3}},{"id":602,"data":[7]},{"id":603,"data":[]},{"id":604,"data":[{"ID":102,"Count":2}]}]""");
        Assert.Null(DreamCard_UpdateData.Save(p, save)["sErr"]);
        var before = p.Str(62, 601);
        Assert.NotNull((await Send("DreamCard_UpdateData3", new object[]
        {
            new { id = 601, data = new { nScore = 99 } }, new { id = 601, data = new { LevelId = 101 } }
        }))["sErr"]);
        Assert.NotNull(DreamCard_UpdateData.Save(p, JsonNode.Parse("""[{"id":601,"data":{"LevelId":104,"nScore":-1}}]"""))["sErr"]);
        Assert.Equal(before, p.Str(62, 601));
        var req = new { nID = 104, nType = 3, nScore = 999, tbUpScore = new[] { 4, 7 } };
        Assert.NotNull((await SendAs(NewPlayer(), api, req))["sErr"]);
        Assert.NotNull((await Send(api, req with { nID = 103 }))["sErr"]);
        Assert.NotNull((await Send(api, new { req.nID, req.nType, nSeed = start.U("nSeed") + 1 }))["sErr"]);
        var ordinary = DreamCard_EnterLevel.Start(p, new JsonObject { ["nID"] = 2, ["nType"] = 1, ["nDiff"] = 1 })!;
        var restored = NewPlayer(p);
        var result = await SendAs(restored, api, req);
        Assert.Equal(240u, result.U("NewRecord"));
        Assert.Equal(104u, result.U("nID"));
        Assert.Equal(3u, result.U("nType"));
        Assert.Equal(1u, result.U("nDiff"));
        Assert.Equal(240u, restored.Get(152, 1045));
        Assert.Equal(0u, p.Get(152, 1045));
        Assert.Equal(2u, restored.Get(7, 20206));
        for (uint i = 601; i <= 604; i++) Assert.Equal("null", restored.Str(62, i));
        var twice = NewPlayer(restored);
        Assert.True(JsonNode.DeepEquals(result, await SendAs(twice, api, req)));
        Assert.Equal(2u, twice.Get(7, 20206));
        Assert.Null((await SendAs(twice, "DreamCard_LevelFail", ordinary))["sErr"]);
        await SendAs(twice, "DreamCard_CleanData", new { });
        Assert.NotNull((await SendAs(twice, api, req))["sErr"]);
        Assert.Equal(240u, twice.Get(152, 1045));
    }
}
