using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Festival;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server.CallGS.Handlers.DreamCard;
using MikuSB.Proto;
using Xunit;

namespace MikuSB.GameServer.Tests.Festival;

public sealed partial class FestivalContracts
{
    private static async Task<(JsonNode Payload, NtfSyncPlayer Sync)> WithSync(
        FestivalPlayer target, string api, object args)
    {
        var (payload, sync) = await Handlers[api].Execute(target.Player, api, JsonSerializer.SerializeToNode(args));
        return (payload, Assert.IsType<NtfSyncPlayer>(sync));
    }

    [Fact]
    public async Task RoomRetryRecoversTheLostSnapshotWithoutRollingBackLaterUpgrades()
    {
        await StartDuel();
        const string api = "DonoDuelRogue_RoomSettlement";
        var seed = (await Send("DonoDuelRogue_EnterLevel", new { nID = 5500, nTeamID = 1 })).U("nSeed");
        await Send("DonoDuelRogue_SelectBondTag", new { nBondTag = 1 });
        var start = new { nLevelID = 5500, nRoomId = 5500, nSeed = seed, nCatchId = 1 };
        var (_, open) = await WithSync(p, api, start);
        var (_, retryOpen) = await WithSync(p, api, start);
        uint Key(uint group, uint sid) => p.Player.ToShiftedAttrKey(group, sid);
        Assert.Equal(2u, open.Custom[Key(185, 502)]);
        Assert.Equal(2u, retryOpen.Custom[Key(185, 502)]);

        var room = start with { nRoomId = 5501, nCatchId = 2 };
        var (payload, initial) = await WithSync(p, api, room);
        var restored = NewPlayer(p);
        var (receipt, retry) = await WithSync(restored, api, room);
        Assert.True(JsonNode.DeepEquals(payload, receipt));
        Assert.Equal(3, payload["tbAward"]!["tbHeroCard"]!.AsArray().Count);
        Assert.NotEmpty(initial.Custom);
        foreach (var (key, value) in initial.Custom) Assert.Equal(value, retry.Custom[key]);
        Assert.Empty(retry.Items);
        Assert.Empty(retry.CustomStr);
        Assert.Equal(2100u, retry.Custom[Key(1, 127)]);
        Assert.Equal(6u, restored.Get(185, 3));

        await SendAs(restored, "DonoDuel_UpgradeStar", new { nUniqueId = 4, tbMaterial = new[] { 5, 6 }, nSourStar = 2 });
        restored.Set(1, 127, 123);
        var (_, updated) = await WithSync(restored, api, room);
        Assert.Equal(123u, updated.Custom[Key(1, 127)]);
        Assert.Equal(65538u, updated.Custom[Key(185, 1031)]);
        Assert.Equal(0u, updated.Custom[Key(185, 1041)]);
        Assert.Equal(0u, updated.Custom[Key(185, 1051)]);
        Assert.Equal(4u, restored.Get(185, 3));

        var (invalid, ignored) = await WithSync(restored, api, room with { nSeed = seed + 1 });
        Assert.NotNull(invalid["sErr"]);
        Assert.Empty(ignored.Custom);

        const string finish = "DonoDuelRogue_LevelSettlement";
        var end = room with { nRoomId = 6411, nCatchId = 3 };
        var (_, final) = await WithSync(restored, finish, end);
        var (_, retryFinal) = await WithSync(restored, finish, end);
        Assert.Equal(1u, retryFinal.Custom[Key(185, 5)]);
        foreach (var (key, value) in final.Custom) Assert.Equal(value, retryFinal.Custom[key]);
        Assert.Equal(1u, restored.Get(185, 5));
    }

    [Theory]
    [InlineData(240, 0)]
    [InlineData(120, 300)]
    public async Task EndlessRetryAfterRelogRestoresTheClearedArchiveAndTheBestScore(uint score, uint best)
    {
        const string api = "DreamCard_EndlessLevelSettlement";
        DreamCard_EnterLevel.Start(p, new JsonObject { ["nID"] = 104, ["nType"] = 3 });
        p.Set(152, 1045, best);
        var save = JsonNode.Parse($$$"""[{"id":1,"data":{"Value":1}},{"id":601,"data":{"LevelId":104,"nScore":{{{score}}},"Stage":3}},{"id":602,"data":[]},{"id":603,"data":[]},{"id":604,"data":[]}]""");
        Assert.Null(DreamCard_UpdateData.Save(p, save)["sErr"]);
        var req = new { nID = 104, nType = 3 };
        var (first, changes) = await WithSync(p, api, req);
        var restored = NewPlayer(p);
        var (receipt, sync) = await WithSync(restored, api, req);
        Assert.True(JsonNode.DeepEquals(first, receipt));
        Assert.Equal(score > best, receipt["NewRecord"] != null);
        foreach (var (key, value) in changes.Custom) Assert.Equal(value, sync.Custom[key]);
        Assert.Equal(Math.Max(score, best), sync.Custom[p.Player.ToShiftedAttrKey(152, 1045)]);
        Assert.Equal(2u, sync.Custom[p.Player.ToShiftedAttrKey(7, 20206)]);
        Assert.Equal(5, sync.CustomStr.Count);
        foreach (var slot in new uint[] { 1, 601, 602, 603, 604 })
            Assert.Equal("null", sync.CustomStr[p.Player.ToShiftedAttrKey(62, slot)]);
        Assert.DoesNotContain(p.Player.ToShiftedAttrKey(OfflineState.ServerGroup, 325), sync.CustomStr.Keys);
        Assert.Empty(sync.Items);
    }
}
