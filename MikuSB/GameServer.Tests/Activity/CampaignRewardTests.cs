using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.Chapter;
using MikuSB.GameServer.Server.CallGS.Handlers.Daily;
using MikuSB.GameServer.Server.CallGS.Handlers.Girl;
using MikuSB.Proto;
using Xunit;

namespace MikuSB.GameServer.Tests.Activity;

[Collection("Offline progress")]
public sealed class CampaignRewardTests(OfflineProgressData data)
{
    private readonly PlayerInstance player = data.NewPlayer();

    private uint Value(uint gid, uint sid) => player.Data.Attrs.SingleOrDefault(a => a.Gid == gid && a.Sid == sid)?.Val ?? 0;

    private async Task Battle(string kind, uint level, uint stars, bool win = true)
    {
        var seed = StageAttempt.Begin(player, kind + "_EnterLevel", level);
        Assert.NotEqual(0u, seed);
        var request = new JsonObject { ["nID"] = level, ["nSeed"] = seed, ["nStar"] = stars, ["bWin"] = win };
        await StageAttempt.Settle(player, kind + "_LevelSettlement", request);
        await StageAttempt.Settle(player, kind + "_LevelSettlement", request);
    }

    [Fact]
    public async Task Stars_accumulate_conditions_and_claim_masks_survive_single_and_bulk_collection()
    {
        var req = JsonNode.Parse("""{"nChapterID":1,"bMain":true,"nDifficult":1,"nIndex":-1}""")!.AsObject();
        Task<JsonArray> Claim() => Chapter_GetStarAward.Claim(player, req, new());
        await Battle("Chapter", 10101, 7, win: false);
        Assert.Empty(await Claim());
        await Battle("Chapter", 10101, 249);
        Assert.Equal(1u, Value(21, 10101));
        req["nIndex"] = 2;
        Assert.Empty(await Claim());
        req["nIndex"] = 1;
        Assert.Single(await Claim());
        Assert.Equal(2u, Value(20, 257));
        Assert.Equal(10u, Value(1, 5));
        Assert.Empty(await Claim());
        await Battle("Chapter", 10101, 6);
        await Battle("Chapter", 10102, 7);
        Assert.Equal(7u, Value(21, 10101));
        Assert.Equal(7u, Value(21, 10102));
        req["nIndex"] = -1;
        req["nDifficult"] = 2u;
        Assert.Empty(await Claim());
        req["nDifficult"] = 1u;
        req["bMain"] = false;
        Assert.Empty(await Claim());
        req["bMain"] = true;
        Assert.Equal(2, (await Claim()).Count);
        Assert.Equal(14u, Value(20, 257));
        Assert.Equal(60u, Value(1, 5));
        Assert.Empty(await Claim());
    }

    [Fact]
    public async Task Pro_level_honors_card_ownership_and_preserves_nerve_nodes_and_siblings()
    {
        var req = JsonNode.Parse("""{"nID":22,"nProLevel":2}""")!.AsObject();
        async Task<NtfSetStrAttr?> Claim() => (await GirlCard_ReceiveProLevelAward.Claim(player, req, new())).Update;
        Assert.Null(await Claim());
        player.CharacterManager.CharacterData.Characters.Add(new()
        {
            Guid = 22, TemplateId = GameResourceTemplateId.FromGdpl(1, 1, 1, 1), ProLevel = 2, Expiration = 123
        });
        var card = player.CharacterManager.CharacterData.Characters.Single();
        Assert.Null(await Claim());
        card.Expiration = 0;
        player.SetStrAttr(30, 1, """{"1":{"ns":5,"tbn":[2,3],"tbr":[]},"2":{"ns":2,"tbr":[1]}}""");
        Assert.NotNull(await Claim());
        Assert.Null(await Claim());
        req["nProLevel"] = 3u;
        Assert.Null(await Claim());
        req.Remove("nProLevel");
        Assert.NotNull(await Claim());
        Assert.Equal(30u, Value(1, 5));
        card.ProLevel = 3;
        var result = JsonNode.Parse((await Claim())!.Val)!;
        Assert.Equal("[1,1,1]", result["1"]!["tbr"]!.ToJsonString());
        Assert.Equal(5, result["1"]!["ns"]!.GetValue<int>());
        Assert.Equal("[2,3]", result["1"]!["tbn"]!.ToJsonString());
        Assert.Equal("[1]", result["2"]!["tbr"]!.ToJsonString());
        Assert.Null(await Claim());
        Assert.Equal(60u, Value(1, 5));
    }

    [Fact]
    public async Task Logistics_counts_only_successes_keeps_overflow_and_rejects_wrong_pools()
    {
        var req = JsonNode.Parse("""{"Type":6,"Suit":14}""")!.AsObject();
        Task<JsonObject?> Apply(bool claim) => DailyLogistics.Apply(player, req, claim, new());
        await Battle("Daily", 256, 0, win: false);
        Assert.Equal(0u, Value(102, 6));
        await Battle("Daily", 256, 0);
        Assert.Equal(13u << 16 | 20u, Value(102, 6));
        Assert.NotNull(await Apply(false));
        Assert.Equal(14u << 16 | 20u, Value(102, 6));
        Assert.Null(await Apply(true));
        await StageSettlement.GrantMoppingUpAsync(player, new JsonObject { ["nLevelID"] = 256u }, 5);
        await Battle("Daily", 257, 0);
        Assert.Equal(28u << 16 | 20u, Value(102, 7));
        req["Suit"] = 28u;
        Assert.Null(await Apply(false));
        req["Suit"] = 13u;
        Assert.Null(await Apply(true));
        req["Suit"] = 14u;
        req["bDlc"] = true;
        Assert.Null(await Apply(true));
        req["bDlc"] = false;
        var sync = new NtfSyncPlayer();
        var result = await DailyLogistics.Apply(player, req, true, sync);
        Assert.Equal("[[3,1,14,1,1]]", result!["tbItem"]!.ToJsonString());
        Assert.Single(sync.Items);
        Assert.Equal(14u << 16 | 20u, Value(102, 6));
        Assert.Null(await Apply(true));
        Assert.Single(player.InventoryManager.InventoryData.SupportCards);
    }
}
