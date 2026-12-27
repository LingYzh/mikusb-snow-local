using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Festival;
using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.GameServer.Server.CallGS.Handlers.Chess;
using MikuSB.GameServer.Server.CallGS.Handlers.DreamCard;
using MikuSB.GameServer.Server.CallGS.Handlers.OnlineLocal;
using MikuSB.Proto;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace MikuSB.GameServer.Tests.OnlineLocal;

public sealed partial class OnlineContracts
{
    private static ProfileExcel[] LoadProfiles(params (uint Genre, uint Detail, uint Particular)[] requested)
    {
        var templates = LocalTables.Rows("item/templates/profile")
            .Where(r => r.Number("Level") == 1 &&
                requested.Contains((r.Number("Genre"), r.Number("Detail"), r.Number("Particular"))))
            .Select(r => Newtonsoft.Json.JsonConvert.DeserializeObject<ProfileExcel>(r.ToJsonString())!).ToArray();
        Assert.Equal(requested.Length, templates.Length);
        return templates.Where(row => GameData.ProfileData.TryAdd(row.GetId(), row)).ToArray();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PermanentLoginCosmeticsDoNotBlockMixedQuestXpOrPassFlags(bool unlocked)
    {
        var added = LoadProfiles((11, 1, 69), (11, 1, 14), (9, 2, 115), (13, 1, 45));
        try
        {
            const string quest = "OnlineAssaultOps_QuestAward", tier = "OnlineBattlePass_LevelAward";
            var bag = player.InventoryManager.InventoryData.Items;
            var medal = GameResourceTemplateId.FromGdpl(11, 1, 69, 1);
            var task = new { nOnlineId = 106, tbIdList = new[] { 21104, 21104 } };
            var level = new { nId = 3, tbIdList = new[] { 17, 18, 18, 19 } };
            var face = new { nId = 26, tbIdList = new[] { 20 } };
            var namecard = new { nId = 25, tbIdList = new[] { 20 } };
            if (unlocked)
            {
                // Run only the isolated profile-grant step from OnEnterGame on the test player.
                var login = typeof(PlayerInstance).GetMethod("GrantOfflineProfilesAndPresentation",
                    BindingFlags.NonPublic | BindingFlags.Instance)!;
                await (ValueTask)login.Invoke(player, null)!;
                Assert.Contains(bag.Values, i => i.TemplateId == medal && i.Expiration == 0);
            }
            else Assert.Empty(bag);
            var countBefore = bag.Count;
            Set(7, 21104, 598);
            await Awards(quest, task, 0);
            Assert.Equal(0u, Get(184, 11));
            Set(7, 21104, 600);
            if (unlocked)
            {
                var owned = bag.Values.Single(i => i.TemplateId == medal);
                owned.Expiration = uint.MaxValue;
                await Awards(quest, task, 0);
                Assert.Equal(600u, Get(7, 21104));
                Assert.Equal(0u, Get(184, 11));
                owned.Expiration = 0;
            }
            await Awards(quest, task, unlocked ? 1 : 2);
            Assert.Equal(unlocked ? 0 : 1, sync!.Items.Count);
            Assert.Equal(1500u, Get(184, 11));
            Assert.Equal(601u, Get(7, 21104));
            Assert.Single(bag.Values, i => i.TemplateId == medal);
            Set(125, 2, 19_000);
            Set(138, 62, 20_000);
            Set(138, 102, 20_000);
            await Awards(tier, level, unlocked ? 2 : 3);
            Assert.Equal(30_000u, Get(1, 7));
            Assert.Equal(7u << 17, Get(125, 10));
            await Awards("OnlineCombineBattlePass_LevelAward", face, unlocked ? 0 : 1);
            Assert.Equal(1u << 20, Get(138, 70));
            await Awards("OnlineCombineBattlePass_LevelAward", namecard, unlocked ? 0 : 1);
            Assert.Equal(1u << 20, Get(138, 110));
            OnlineLogin.Initialize(player);
            await Awards(quest, task, 0);
            await Awards(tier, level, 0);
            await Awards("OnlineCombineBattlePass_LevelAward", face, 0);
            await Awards("OnlineCombineBattlePass_LevelAward", namecard, 0);
            Assert.Null(sync);
            Assert.Equal(unlocked ? countBefore : 4, bag.Count);
            Assert.Equal(1500u, Get(184, 11));
            Assert.Equal(30_000u, Get(1, 7));
            Assert.Equal(601u, Get(7, 21104));
        }
        finally
        {
            foreach (var profile in added) GameData.ProfileData.Remove(profile.GetId());
        }
    }

    private PlayerInstance RestoreAttributes(PlayerInstance source)
    {
        var restored = fixture.NewPlayer();
        restored.Data.Attrs = source.Data.Attrs.ConvertAll(a => new MikuSB.Database.Player.PlayerAttr
            { Gid = a.Gid, Sid = a.Sid, Val = a.Val });
        restored.Data.StrAttrs = source.Data.StrAttrs.ConvertAll(a => new MikuSB.Database.Player.PlayerStrAttr
            { Gid = a.Gid, Sid = a.Sid, Val = a.Val });
        OnlineLogin.Initialize(restored);
        return restored;
    }

    [Fact]
    public async Task ClientAndSpectateLogsAreSessionOnlyAndNeverBecomeParticipation()
    {
        const string client = "Online_ClientLog", spectate = "Online_RecordPartySpectateLog";
        var attrs = JsonSerializer.Serialize(player.Data.Attrs);
        var strings = JsonSerializer.Serialize(player.Data.StrAttrs);
        Assert.Empty(Handlers[client].ResponseApi(client));
        Assert.Empty(Handlers[spectate].ResponseApi(spectate));
        await Send(client, new { ShieldEmoji = new[] { 1 } });
        Assert.Null(sync);
        await Send(spectate, new { tbLog = new object[] { 1, "106-60200-1" } });
        Assert.Null(sync);
        Assert.Equal(1, OnlineActivity.Counts(player).Client);
        Assert.Equal(1, OnlineActivity.Counts(player).Spectate);
        Assert.Equal(attrs, JsonSerializer.Serialize(player.Data.Attrs));
        Assert.Equal(strings, JsonSerializer.Serialize(player.Data.StrAttrs));
        var next = RestoreAttributes(player);
        Assert.Equal(0, OnlineActivity.Counts(next).Client);
        Assert.Equal(0, OnlineActivity.Counts(next).Spectate);
        NoCoopParticipation(next);
    }

    [Fact]
    public async Task LocalRanksReadSettledDreamScoresAndActualBoardVotes()
    {
        var peer = fixture.NewPlayer();
        var sessions = new MemorySessions(player, peer);
        RankList List(PlayerInstance owner, string name) => Assert.IsType<RankList>(sessions.Request(owner,
            CmdIds.ReqRankList, new SimpleString { Data = name }).Body);
        RankInfo Query(PlayerInstance owner, string name, string key) => Assert.IsType<RankInfo>(sessions.Request(owner,
            CmdIds.ReqRank, new StringArray { List = { name, key } }).Body);
        const string challenge = "DreamCard_Rank4_30", endless = "DreamCard_EndlessRank_104";
        var festival = new FestivalPlayer(player, new NtfSyncPlayer());
        JsonObject Begin(int id, int type, int difficulty) =>
            DreamCard_EnterLevel.Start(festival, JsonSerializer.SerializeToNode(new
                { nID = id, nType = type, nDiff = difficulty })!.AsObject())!;
        void Finish(JsonObject request, uint score)
        {
            request["nScore"] = score;
            Assert.Null(DreamCard_LevelSettlement.HandleSettlement(player, request).Response["sErr"]);
        }

        var open = Begin(30, 2, 1);
        Assert.Empty(List(player, challenge).List);
        Finish(open, 18_000);
        Finish(Begin(30, 2, 3), 77_000);
        Finish(Begin(30, 2, 3), 25_000);
        Finish(Begin(31, 2, 1), 1000);
        var own = Assert.Single(List(player, challenge).List);
        Assert.Equal(player.Uid.ToString(), own.MemberName);
        Assert.Equal(77_000u, own.Score);
        Assert.Equal(1u, Query(player, challenge, own.MemberName).Rank);
        Assert.Equal(0u, Query(player, challenge, peer.Uid.ToString()).Rank);
        Assert.Empty(List(peer, challenge).List);
        Assert.Empty(List(player, "DreamCard_Rank3_30").List);
        Assert.Empty(List(player, "DreamCard_Rank4_030").List);
        Assert.Equal(1000u, Assert.Single(List(player, "DreamCard_Rank4_31").List).Score);
        Finish(Begin(104, 3, 1), 81_000);
        Assert.Equal(81_000u, Assert.Single(List(player, endless).List).Score);
        Assert.Empty(List(player, endless + "_1").List);
        Assert.Empty(List(player, "DreamCard_EndlessRank_30").List);

        var board = new BoardActions();
        async Task<JsonNode> Play(string api, object data) =>
            (await board.Execute(player, api, JsonSerializer.SerializeToNode(data))).Payload;
        const string likes = "RichManLoveEndLike", votes = "RichmanGirlFansRank";
        await Play("RichManLoveLogic_EnterMap", new { nId = 3, nMapId = 1 });
        var ending = new { nId = 20, nMapId = 1 };
        Assert.NotNull((await Play("RichManLoveLogic_LikeEnd", ending))["sErr"]);
        Assert.Empty(List(player, likes).List);
        Assert.Null((await Play("RichManLoveLogic_SettlementUnlockEnd", ending))["sErr"]);
        Assert.Empty(List(player, likes).List);
        await Play("RichManLoveLogic_LikeEnd", ending);
        await Play("RichManLoveLogic_LikeEnd", ending);
        Assert.Equal(1u, Query(player, likes, "20").Score);
        Assert.Empty(List(peer, likes).List);
        await Supply(5, 25, 4, 1, 16);
        await Play("RichmanLogic_VoteGirl", new { nId = 2, nNum = 16 });
        Set(118, 999, 1234);
        Assert.Equal(16u, Assert.Single(List(player, votes).List).Score);
        var restored = RestoreAttributes(player);
        sessions.Active.Add(restored.Uid, restored);
        Assert.Equal(77_000u, Query(restored, challenge, restored.Uid.ToString()).Score);
        Assert.Equal(1u, Query(restored, likes, "20").Score);
        Assert.Equal(16u, Query(restored, votes, "2").Score);
    }

    [Fact]
    public async Task Activity32DeliversAllSevenCashOnlyQuestsAndBothFramesOnce()
    {
        var added = LoadProfiles((10, 1, 1), (10, 1, 2));
        try
        {
            const string claim = "OnlineActivity_QuestAward";
            var ids = Enumerable.Range(9502, 9).Select(i => (uint)i).ToArray();
            var request = new { nId = 2, tbIdList = ids.Concat(ids).ToArray() };
            var token = GameResourceTemplateId.FromGdpl(4, 1, 6, 3);
            Assert.False(GameData.OtherItemData.ContainsKey(token));
            foreach (var id in ids) Set(7, id, OnlineRewards.Quest(id).Number("CheckValue") << 1);
            Set(1, 23, uint.MaxValue - 49);
            await Awards(claim, request with { nId = 85 }, 0);
            await Awards(claim, request, 5);
            Assert.Equal(uint.MaxValue - 19, Get(1, 23));
            Assert.Equal(20u, Get(1, 5));
            Assert.Equal(5000u, Get(1, 7));
            Assert.Equal(2, player.InventoryManager.InventoryData.Items.Count);
            Assert.All(new uint[] { 1, 2 }, part => Assert.Contains(player.InventoryManager.InventoryData.Items.Values,
                item => item.TemplateId == GameResourceTemplateId.FromGdpl(10, 1, part, 1) && item.ItemCount == 1));
            Assert.All(ids, id => Assert.Equal(id is 9502 or 9507 or 9510 ? 1u : 0u, Get(7, id) & 1));
            OnlineLogin.Initialize(player);
            Set(1, 23, 30);
            await Awards(claim, request with { nId = 4 }, 18);
            Assert.Equal(200u, Get(1, 23));
            Assert.Equal(140u, Get(1, 5));
            Assert.Equal(35_000u, Get(1, 7));
            Assert.All(ids, id => Assert.Equal(1u, Get(7, id) & 1));
            await Awards(claim, request, 0);
            Assert.Null(sync);
            Assert.Equal(2, player.InventoryManager.InventoryData.Items.Count);
            Assert.Equal(0u, Get(24, 9502));
        }
        finally
        {
            foreach (var frame in added) GameData.ProfileData.Remove(frame.GetId());
        }
    }

    [Fact]
    public async Task CurrencyCapacityProtectsFirstClearQuestsAndTierReceipts()
    {
        const string begin = "OnlineTraining_EnterLevel", finish = "OnlineTraining_LevelSettlement";
        var seed = (await Send(begin, new { nOnlineId = 78, nID = 9502, nTeamID = 1 })).Number("nSeed");
        var result = new { nID = 9502, nSeed = seed };
        Set(1, 7, uint.MaxValue - 1999);
        await Rejected(finish, result);
        Assert.Equal(0u, Get(24, 9502));
        Assert.Equal(0u, Get(1, 5));
        Assert.Equal(uint.MaxValue - 1999, Get(1, 7));
        Set(1, 7, uint.MaxValue - 2000);
        var receipt = await Send(finish, result);
        Assert.Equal(2, receipt[0]!.AsArray().Count);
        Assert.Equal(1u, Get(24, 9502));
        Assert.Equal(20u, Get(1, 5));
        Assert.Equal(uint.MaxValue, Get(1, 7));
        Assert.True(JsonNode.DeepEquals(receipt, await Send(finish, result)));
        Assert.Null(sync);

        var quest = new { nId = 85, tbIdList = new[] { 14601 } };
        AddTemplate(5, 29, 15, 1);
        Set(7, 14601, 8);
        await Awards("OnlineActivity_QuestAward", quest, 0);
        Assert.Null(sync);
        Assert.Equal(8u, Get(7, 14601));
        Assert.Empty(player.InventoryManager.InventoryData.Items);
        Set(1, 7, uint.MaxValue - 5000);
        await Awards("OnlineActivity_QuestAward", quest, 3);
        Assert.Equal(50u, Get(1, 5));
        Assert.Equal(20u, player.InventoryManager.InventoryData.Items.Values.Single().ItemCount);
        Assert.Equal(uint.MaxValue, Get(1, 7));

        Set(119, 2024, 156250);
        Set(1, 7, uint.MaxValue - 5999);
        var tiers = new { tbIdList = new[] { 1, 3, 1 } };
        await Awards("OnlineBoss_DamageAward", tiers, 2);
        Assert.Equal(2u, Get(120, 2));
        Assert.Equal(uint.MaxValue - 2999, Get(1, 7));
        Assert.Equal(80u, Get(1, 5));
        OnlineLogin.Initialize(player);
        Set(1, 7, uint.MaxValue - 3000);
        await Awards("OnlineBoss_DamageAward", tiers, 2);
        Assert.Equal(10u, Get(120, 2));
        Assert.Equal(110u, Get(1, 5));
        Assert.Equal(uint.MaxValue, Get(1, 7));
        await Awards("OnlineBoss_DamageAward", tiers, 0);
    }

    [Fact]
    public async Task CombinedPassCrossesThirtyBitsAndReservesTicketBatches()
    {
        AddTemplate(4, 1, 6, 5);
        const string claim = "OnlineCombineBattlePass_LevelAward";
        var request = new { nId = 26, tbIdList = new[] { 29, 30, 31, 39, 40, 41, 30 } };
        Assert.Equal(26u, Get(138, 61));
        Set(138, 62, 28_999);
        await Awards(claim, request, 0);
        Set(138, 62, 29_999);
        await Awards(claim, request, 1);
        Assert.Equal(1u << 29, Get(138, 70));
        Assert.Equal(0u, Get(138, 71));
        Assert.Equal(15_000u, Get(1, 7));
        Set(1, 27, uint.MaxValue - 34);
        Set(138, 62, 40_000);
        await Awards(claim, request, 3);
        Assert.Equal(uint.MaxValue - 9, Get(1, 27));
        Assert.Equal(25_000u, Get(1, 7));
        Assert.Equal(1u | 2u | 1u << 10, Get(138, 71));
        Assert.Equal(0u, Get(138, 90));
        OnlineLogin.Initialize(player);
        Set(1, 27, uint.MaxValue - 10);
        await Awards(claim, request, 1);
        Assert.Equal(uint.MaxValue, Get(1, 27));
        Assert.Equal(1u | 2u | 1u << 9 | 1u << 10, Get(138, 71));
        await Awards(claim, request, 0);
        Assert.Empty(player.InventoryManager.InventoryData.Items);
    }

    [Fact]
    public async Task AllNineConfiguredPassTracksDeliverTwoHundredAwardsWithoutCrossCounting()
    {
        var added = LoadProfiles((11, 1, 14), (13, 1, 30), (13, 1, 36), (11, 1, 63), (13, 1, 45), (9, 2, 115));
        try
        {
            AddTemplate(4, 1, 6, 5);
            AddTemplate(4, 1, 40, 1);
            var stock = new Dictionary<uint, uint>
            {
                [4] = 135, [8] = 200, [14] = 200, [17] = 150, [18] = 135, [20] = 280
            };
            foreach (var particular in stock.Keys) AddTemplate(5, 29, particular, 1);
            var tiers = Enumerable.Range(1, 41).Concat([1, 2, 20, 30, 40]).ToArray();
            var tracks = new (string Api, uint Group, uint Xp, int Id, int Max)[]
            {
                ("OnlineBattlePass_LevelAward", 125, 2, 3, 20),
                ("OnlineCombineBattlePass_LevelAward", 138, 2, 9, 20),
                ("OnlineCombineBattlePass_LevelAward", 138, 22, 22, 20),
                ("OnlineCombineBattlePass_LevelAward", 138, 42, 17, 20),
                ("OnlineCombineBattlePass_LevelAward", 138, 62, 26, 40),
                ("OnlineCombineBattlePass_LevelAward", 138, 82, 21, 20),
                ("OnlineCombineBattlePass_LevelAward", 138, 102, 25, 30),
                ("OnlineAssaultOpsBattlePass_LevelAward", 184, 11, 1, 15),
                ("OnlineAssaultOpsBattlePass_LevelAward", 184, 13, 2, 15)
            };
            foreach (var (api, group, xp, id, max) in tracks)
            {
                Set(group, xp, (uint)max * 1000);
                await Awards(api, new { nId = id, tbIdList = tiers }, max);
            }
            OnlineLogin.Initialize(player);
            foreach (var (api, group, xp, id, max) in tracks)
            {
                await Awards(api, new { nId = id, tbIdList = tiers }, 0);
                Assert.Equal((uint)max * 1000, Get(group, xp));
            }
            var inventory = player.InventoryManager.InventoryData.Items.Values;
            Assert.Equal(12, inventory.Count);
            foreach (var (part, count) in stock)
                Assert.Equal(count, Assert.Single(inventory,
                    v => v.TemplateId == GameResourceTemplateId.FromGdpl(5, 29, part, 1)).ItemCount);
            Assert.Equal(200u, Get(1, 5));
            Assert.Equal(1_191_500u, Get(1, 7));
            Assert.Equal(240u, Get(1, 27));
            Assert.Equal(14_000u, Get(1, 125));
            Assert.Equal(0u, Get(7, 21125));
            Assert.Equal(0u, Get(184, 15));
        }
        finally
        {
            foreach (var template in added) GameData.ProfileData.Remove(template.GetId());
        }
    }

    [Fact]
    public async Task OldOverLimitInventoryAndNearOverflowXpStayIntactUntilClaimsFit()
    {
        await Supply(5, 29, 18, 1, 1);
        var stack = Assert.Single(player.InventoryManager.InventoryData.Items.Values);
        stack.ItemCount = 123_456;
        Set(138, 22, 3000);
        const string claim = "OnlineCombineBattlePass_LevelAward";
        var tiers = new { nId = 22, tbIdList = new[] { 1, 3 } };
        await Awards(claim, tiers, 0);
        Assert.Null(sync);
        Assert.Equal(123_456u, stack.ItemCount);
        Assert.Equal(0u, Get(138, 30));
        stack.ItemCount = 99_970;
        await Awards(claim, tiers, 1);
        Assert.Equal(99_985u, stack.ItemCount);
        Assert.Equal(2u, Get(138, 30));
        stack.ItemCount--;
        await Awards(claim, tiers, 1);
        Assert.Equal(99_999u, stack.ItemCount);
        Assert.Equal(10u, Get(138, 30));

        const string quest = "OnlineAssaultOps_QuestAward";
        Set(184, 11, uint.MaxValue - 1499);
        Set(7, 21101, 2);
        Set(7, 21102, 6);
        var request = new { nOnlineId = 106, tbIdList = new[] { 21101, 21102 } };
        await Awards(quest, request, 1);
        Assert.Equal(uint.MaxValue - 999, Get(184, 11));
        Assert.Equal(3u, Get(7, 21101));
        Assert.Equal(6u, Get(7, 21102));
        Set(184, 11, uint.MaxValue - 1000);
        await Awards(quest, request, 1);
        Assert.Equal(uint.MaxValue, Get(184, 11));
        Assert.Equal(7u, Get(7, 21102));
        await Awards(quest, request, 0);
        Assert.Equal(uint.MaxValue, Get(184, 11));
    }
}
