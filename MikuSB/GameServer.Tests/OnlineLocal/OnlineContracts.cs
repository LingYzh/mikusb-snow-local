using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database;
using MikuSB.Database.Character;
using MikuSB.Database.Lineup;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Lineup;
using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.GameServer.Server.CallGS.Handlers.OnlineLocal;
using MikuSB.GameServer.Tests.Activity;
using MikuSB.Proto;
using MikuSB.Util;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace MikuSB.GameServer.Tests.OnlineLocal;

[Collection("Offline progress")]
public sealed partial class OnlineContracts : IDisposable
{
    private static readonly Dictionary<string, OnlineAction> Handlers = typeof(OnlineAction).Assembly.GetTypes()
        .Where(t => !t.IsAbstract && typeof(OnlineAction).IsAssignableFrom(t))
        .SelectMany(t => t.GetCustomAttributes<CallGSApiAttribute>().Select(a =>
            (a.Api, Handler: (OnlineAction)Activator.CreateInstance(t)!)))
        .ToDictionary(pair => pair.Api, pair => pair.Handler);
    private readonly string original = ConfigManager.Config.Path.ResourcePath;
    private readonly List<ulong> supplied = [];
    private readonly List<ulong> boxes = [];
    private readonly OfflineProgressData fixture;
    private readonly PlayerInstance player;
    private NtfSyncPlayer? sync;

    public OnlineContracts(OfflineProgressData data)
    {
        _ = OfflineActivityQuests.HasReward(12001);
        ConfigManager.Config.Path.ResourcePath = ResourceRoot();
        fixture = data;
        player = data.NewPlayer();
        player.LineupManager = new LineupManager(player);
        player.LineupManager.LineupData.LineupInfo[1] = new LineupDataInfo { Index = 1, Member1 = 1, Member2 = 2 };
        for (uint i = 1; i <= 2; i++)
            player.CharacterManager.CharacterData.Characters.Add(new CharacterInfo
            {
                Guid = i, TemplateId = GameResourceTemplateId.FromGdpl(1, 10 - i, i, 1)
            });
        OnlineLogin.Initialize(player);
    }

    private static string ResourceRoot([CallerFilePath] string source = "")
    {
        for (var parent = Directory.GetParent(source); parent != null; parent = parent.Parent)
        {
            var path = Path.Combine(parent.FullName, "Server", "Resources");
            if (File.Exists(Path.Combine(path, "online", "online.json"))) return path;
        }
        throw new DirectoryNotFoundException("Local Server/Resources required for online contract tests.");
    }

    private void AddTemplate(uint g, uint d, uint part, uint l)
    {
        var id = GameResourceTemplateId.FromGdpl(g, d, part, l);
        var row = LocalTables.Rows(g == 5 ? "item/templates/suplies" : "item/templates/others")
            .First(r => r.Number("Genre") == g && r.Number("Detail") == d && r.Number("Particular") == part &&
                r.Number("Level") == l);
        if (g == 5 && GameData.SuppliesData.TryAdd(id,
                Newtonsoft.Json.JsonConvert.DeserializeObject<SuppliesExcel>(row.ToJsonString())!)) supplied.Add(id);
        if (g == 4 && GameData.OtherItemData.TryAdd(id,
                Newtonsoft.Json.JsonConvert.DeserializeObject<OtherItemExcel>(row.ToJsonString())!)) boxes.Add(id);
    }

    public void Dispose()
    {
        ConfigManager.Config.Path.ResourcePath = original;
        foreach (var key in supplied) GameData.SuppliesData.Remove(key);
        foreach (var key in boxes) GameData.OtherItemData.Remove(key);
    }

    private uint Get(uint gid, uint sid) => player.Data.Attrs.FirstOrDefault(x => x.Gid == gid && x.Sid == sid)?.Val ?? 0;
    private void Set(uint gid, uint sid, uint value) => RewardGrant.GetOrCreateAttr(player, gid, sid).Val = value;
    private async Task<JsonNode> Send(string api, object? args = null)
    {
        if (api.StartsWith("OnlineTraining_", StringComparison.Ordinal) && DatabaseHelper.sqlSugarScope == null)
        {
            JsonNode receipt = null!;
            await WithPersonalStorage(async _ => receipt = await Send(api, args));
            return receipt;
        }
        var handler = Handlers[api];
        var (response, extra) = await handler.Execute(player, api, JsonSerializer.SerializeToNode(args));
        Assert.Null(response.Parent);
        sync = extra;
        return response;
    }

    private async Task Rejected(string api, object? args = null)
    {
        var response = await Send(api, args);
        Assert.NotNull(response["sErr"]);
        Assert.Null(sync);
    }

    [Fact]
    public async Task ActionsRegisterAndRejectBadInputsWithoutThrowing()
    {
        foreach (var (api, action) in Handlers)
        {
            var route = action.GetType().GetCustomAttributes<CallGSApiAttribute>().Single(a => a.Api == api);
            Assert.Equal(route.Settlement, CallGSRouter.FindSettlement(api) != null);
            await Send(api);
            await Send(api, -1);
            await Send(api, new { nId = uint.MaxValue, nID = -1, nTeamID = -1,
                nOnlineId = 0, nSeed = "x", tbIdList = new[] { -1, 0 } });
        }
        Assert.Equal(4, Handlers.Keys.Count(k => CallGSRouter.FindSettlement(k) != null));
        Assert.Equal("", Handlers["WorldBossLogic_CheckReward"].ResponseApi("WorldBossLogic_CheckReward"));
        Assert.Equal("", Handlers["PartyLogic_SetFirstSign"].ResponseApi("PartyLogic_SetFirstSign"));
        Assert.Equal("", Handlers["Online_ClientLog"].ResponseApi("Online_ClientLog"));
        Assert.True(OnlineActivity.Counts(player).Client > 0);
        Assert.True(OnlineActivity.Counts(player).Spectate > 0);
    }

    [Fact]
    public async Task WorldBossRequiresConfirmedRunAndCreditsOwnProgressOnly()
    {
        AddTemplate(5, 29, 18, 1);
        Assert.Equal(1, (await Send("WorldBossLogic_CheckOpen"))["nOpen"]!.GetValue<int>());
        Assert.Equal(2u, Get(179, 1));
        Assert.Equal(3u, Get(179, 2));
        var enter = new { nID = 1, nActID = 2, nLevelID = 2511, nTeamID = 1 };
        await Rejected("WorldBossLogic_EnterLevel", enter with { nLevelID = 2501 });
        var seed = (await Send("WorldBossLogic_EnterLevel", enter)).Number("nSeed");
        Assert.NotEqual(0u, seed);
        var result = new { enter.nID, enter.nActID, enter.nLevelID, enter.nTeamID, nSeed = seed, nDamageNum = 32_500_000 };
        var save = new { enter.nID, enter.nActID, enter.nLevelID, nSeed = seed, bRecord = true };
        await Rejected("WorldBossLogic_Record", save);
        await Rejected("WorldBossLogic_LevelSettlement", result with { nSeed = 0 });
        await Rejected("WorldBossLogic_LevelSettlement", result with { nDamageNum = 500_000_001 });
        await Send("WorldBossLogic_LevelSettlement", result);
        Assert.Equal(3u, Get(179, 2));
        Assert.Equal(0u, Get(179, 1011));
        await Rejected("WorldBossLogic_LevelSettlement", result);
        OnlineLogin.Initialize(player);
        Assert.True((await Send("WorldBossLogic_Record", save))["bRecord"]!.GetValue<bool>());
        Assert.Equal(2u, Get(179, 2));
        Assert.Equal(32_500_000u, Get(179, 1012));
        Assert.Equal(901u, Get(179, 1013));
        Assert.Equal(802u, Get(179, 1014));
        Assert.Equal(32u, OnlineLogin.WorldDamage(player, "WorldBoss_Global_2511"));
        Assert.Equal(0u, OnlineLogin.WorldDamage(player, "WorldBoss_Global_2501"));
        Assert.Null(OnlineLogin.WorldDamage(player, "WorldBoss_Global_2"));
        await Rejected("WorldBossLogic_Record", save);
        await Send("WorldBossLogic_UpdateProgressTask", new { nID = 1 });
        Assert.Equal(60_000_000u, Get(7, 21015));
        Assert.Equal(2u, Get(7, 21018));
        Assert.Equal(0u, Get(7, 21005));
        Assert.Equal(0u, Get(7, 21012));
        var claim = new { tbTaskID = new[] { 21015, 21015, 21018, 21017, 21005, 12001 } };
        Assert.Equal(2, (await Send("WorldBossLogic_GetReward", claim))["tbAward"]!.AsArray().Count);
        Assert.Equal(40u, player.InventoryManager.InventoryData.Items.Values.Single().ItemCount);
        Assert.Empty((await Send("WorldBossLogic_GetReward", claim))["tbAward"]!.AsArray());
        await Send("WorldBossLogic_CheckReward", new { tbID = new[] { 1002 } });
        Assert.Equal(0u, Get(181, 1002));
    }

    [Fact]
    public async Task WorldBossManualExitDiscardTimeoutAndDailyReset()
    {
        var enter = new { nID = 1, nActID = 2, nLevelID = 2511, nTeamID = 1 };
        async Task<uint> Begin() => (await Send("WorldBossLogic_EnterLevel", enter)).Number("nSeed");
        var seed = await Begin();
        var result = new { enter.nID, enter.nActID, enter.nLevelID, enter.nTeamID, nSeed = seed, nDamageNum = 1500 };
        await Send("WorldBossLogic_LevelFail", new { enter.nID, enter.nActID, enter.nLevelID, enter.nTeamID,
            nSeed = seed, nManualExit = 1, nDamageNum = 1500 });
        await Rejected("WorldBossLogic_LevelSettlement", result);
        for (var i = 0; i < 4; i++)
        {
            seed = await Begin();
            await Send("WorldBossLogic_LevelFail", result with { nSeed = seed });
            await Send("WorldBossLogic_Record", new { enter.nID, enter.nActID, enter.nLevelID, nSeed = seed, bRecord = i != 0 });
            Assert.Equal(3u - (uint)i, Get(179, 2));
        }
        await Rejected("WorldBossLogic_EnterLevel", enter);
        var today = OfflineActivityState.SignDayNow();
        OnlineLogin.RefreshDay(player, new NtfSyncPlayer(), today);
        Assert.Equal(0u, Get(179, 2));
        OnlineLogin.RefreshDay(player, new NtfSyncPlayer(), today + 1);
        Assert.Equal(3u, Get(179, 2));
        Assert.Equal(6u, Get(7, 21020));
    }

    [Fact]
    public async Task BossDamageCapsPreviousBestAndSinglePayout()
    {
        var open = await Send("OnlineBoss_CheckOpenAct");
        Assert.True(open["bOpen"]!.GetValue<bool>());
        Assert.Equal(10u, open.Number("nId"));
        Assert.Equal(5, open["tbLevel"]!.AsArray().Count);
        var request = new { nID = 2020, nTeamID = 1 };
        await Rejected("OnlineBoss_EnterLevel", request with { nID = 2021 });
        await Rejected("OnlineBoss_EnterLevel", request with { nID = 2030 });
        async Task<uint> Begin() => (await Send("OnlineBoss_EnterLevel", request)).Number("nSeed");
        var seed = await Begin();
        var result = new { nID = 2020, nSeed = seed, bSuccess = true, nAllDamage = 101000 };
        await Send("OnlineBoss_LevelFail", new { nID = 2020 });
        await Rejected("OnlineBoss_LevelSettlement", result);
        result = result with { nSeed = await Begin() };
        await Rejected("OnlineBoss_LevelSettlement", result with { nAllDamage = -1 });
        var receipt = await Send("OnlineBoss_LevelSettlement", result);
        Assert.True(JsonNode.DeepEquals(receipt, await Send("OnlineBoss_LevelSettlement", result)));
        Assert.Null(sync);
        await Rejected("OnlineBoss_LevelSettlement", result with { nAllDamage = 101001 });
        Assert.Equal(76_650u, Get(119, 2020));
        Assert.Equal(1u, Get(22, 2020));
        await Send("OnlineBoss_LevelSettlement", result with { nSeed = await Begin(), bSuccess = false, nAllDamage = 1 });
        Assert.Equal(76_650u, Get(119, 2020));
        Assert.Equal(1u, Get(22, 2020));
        var claim = new { tbIdList = new[] { 1, 2, 1 } };
        Assert.Equal(2, (await Send("OnlineBoss_DamageAward", claim))["tbAwardList"]!.AsArray().Count);
        Assert.Equal(2u, Get(120, 2));
        Assert.Equal(30u, Get(1, 5));
        Assert.Equal(3000u, Get(1, 7));
        Assert.Empty((await Send("OnlineBoss_DamageAward", claim))["tbAwardList"]!.AsArray());
    }

    [Fact]
    public async Task TrainingUsesRealDropOnceAndSupportsReconnect()
    {
        var request = new { nOnlineId = 95, nID = 9502, nTeamID = 1 };
        await Rejected("OnlineTraining_EnterLevel", request with { nOnlineId = 108 });
        await Rejected("OnlineTraining_EnterLevel", request with { nID = 9200, nOnlineId = 108 });
        async Task<uint> Begin() => (await Send("OnlineTraining_EnterLevel", request)).Number("nSeed");
        var result = new { nID = 9502, nSeed = await Begin() };
        await Send("OnlineTraining_LevelFail", new { nID = 9502 });
        await Rejected("OnlineTraining_LevelSettlement", result);
        result = result with { nSeed = await Begin() };
        OnlineLogin.Initialize(player);
        var awards = await Send("OnlineTraining_LevelSettlement", result);
        Assert.Equal(2, awards[0]!.AsArray().Count);
        Assert.Equal(20u, Get(1, 5));
        Assert.Equal(2000u, Get(1, 7));
        Assert.True(JsonNode.DeepEquals(awards, await Send("OnlineTraining_LevelSettlement", result)));
        Assert.Null(sync);
        Assert.Equal(1u, Get(24, 9502));
        Assert.Empty((await Send("OnlineTraining_LevelSettlement", result with { nSeed = await Begin() }))[0]!.AsArray());
        await Rejected("OnlineTraining_LevelSettlement", result);
        Assert.Equal(2u, Get(24, 9502));
        Assert.Equal(20u, Get(1, 5));
    }

    [Fact]
    public async Task LegacyResultsArePreservedAndFullBagCannotConsumeTheClaim()
    {
        Set(179, 1011, 1);
        Set(179, 1012, 290_000_000);
        Set(179, 1013, 901);
        var enter = new { nID = 1, nActID = 2, nLevelID = 2511, nTeamID = 1 };
        var seed = (await Send("WorldBossLogic_EnterLevel", enter)).Number("nSeed");
        var result = new { enter.nID, enter.nActID, enter.nLevelID, enter.nTeamID, nSeed = seed,
            nDamageNum = 32_500_000 };
        await Send("WorldBossLogic_LevelSettlement", result);
        await Send("WorldBossLogic_Record", new { enter.nID, enter.nActID, enter.nLevelID, nSeed = seed, bRecord = true });
        Assert.Equal(290_000_000u, Get(179, 1012));
        Assert.Equal(32_500_000u, Get(179, 1022));
        Assert.Equal(32u, OnlineLogin.WorldDamage(player, "WorldBoss_Global_2511"));
        Assert.Equal(2u, Get(7, 21018));
        await Supply(5, 29, 18, 1, 99_999);
        var claims = new { tbTaskID = new[] { 21015, 21018 } };
        Assert.Empty((await Send("WorldBossLogic_GetReward", claims))["tbAward"]!.AsArray());
        Assert.Null(sync);
        Assert.Equal(2u, Get(7, 21018));
        var owned = player.InventoryManager.InventoryData.Items.Values.Single();
        Assert.True(RewardGrant.TryConsumeItem(player, new NtfSyncPlayer(), owned, 25));
        Assert.Single((await Send("WorldBossLogic_GetReward", claims))["tbAward"]!.AsArray());
        Assert.Equal(99_994u, owned.ItemCount);
        Assert.Equal(2u, Get(7, 21018));
        Assert.True(RewardGrant.TryConsumeItem(player, new NtfSyncPlayer(), owned, 20));
        Assert.Single((await Send("WorldBossLogic_GetReward", claims))["tbAward"]!.AsArray());
        Assert.Equal(3u, Get(7, 21018));
    }
}
