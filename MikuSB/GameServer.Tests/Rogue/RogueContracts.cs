using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Game.Rogue;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.GameServer.Tests.Activity;
using MikuSB.Proto;
using MikuSB.Util;
using Xunit;

namespace MikuSB.GameServer.Tests.Rogue;

[Collection("Offline progress")]
public sealed partial class RogueContracts : IDisposable
{
    private static readonly Dictionary<string, OfflineActionHandler> Routes =
        typeof(CallGSRouter).Assembly.GetTypes().Where(t => t.Namespace?.Split('.').Last() is "BagRogue" or "Rogue3D" or "RogueLogic")
            .SelectMany(type => type.GetCustomAttributes<CallGSApiAttribute>().Select(attr => (attr, type)))
            .ToDictionary(pair => pair.attr.Api, pair => (OfflineActionHandler)Activator.CreateInstance(pair.type)!);
    private PlayerInstance player;
    private readonly string original = ConfigManager.Config.Path.ResourcePath;
    private readonly List<ulong> loaded = [];
    private NtfSyncPlayer sync = new();

    private static string ResourcePath([CallerFilePath] string file = "")
    {
        for (var dir = new FileInfo(file).Directory; dir != null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "Server", "Resources");
            if (File.Exists(Path.Combine(path, "dlc", "rogue3d", "server_01_difficult.json"))) return path;
        }
        throw new DirectoryNotFoundException("Expected the local Server/Resources tree for Rogue contract tests.");
    }

    public RogueContracts(OfflineProgressData fixture)
    {
        player = fixture.NewPlayer();
        // Freeze shared quest indexes against the standard test fixture before reading DLC tables.
        _ = OfflineActivityQuests.IsFinished(player, 101);
        ConfigManager.Config.Path.ResourcePath = ResourcePath();
        foreach (var (part, level, cash) in new (uint, uint, uint)[] { (6, 1, 9), (19, 1, 25), (23, 9, 50), (25, 1, 41), (25, 2, 42) })
        {
            var id = GameResourceTemplateId.FromGdpl(4, 1, part, level);
            if (GameData.OtherItemData.ContainsKey(id)) continue;
            new OtherItemExcel { Genre = 4, Detail = 1, Particular = part, Level = level, LuaType = "cashbox",
                UseModeRaw = 1, Param1Raw = cash, Param2Raw = 1 }.Loaded();
            loaded.Add(id);
        }
    }

    public void Dispose()
    {
        ConfigManager.Config.Path.ResourcePath = original;
        foreach (var id in loaded) GameData.OtherItemData.Remove(id);
    }

    private uint Get(uint group, uint sid) => player.Data.Attrs.FirstOrDefault(a => a.Gid == group && a.Sid == sid)?.Val ?? 0;
    private void Set(uint group, uint sid, uint n) => RewardGrant.GetOrCreateAttr(player, group, sid).Val = n;
    private JsonNode Read(uint group, uint sid) => JsonNode.Parse(player.Data.StrAttrs.Single(a => a.Gid == group && a.Sid == sid).Val)!;
    private async Task<JsonNode> Call(string api, string json = "{}", bool reject = false)
    {
        var (response, delta) = await Routes[api].Execute(player, api, JsonNode.Parse(json));
        sync = delta ?? new NtfSyncPlayer();
        Assert.True(reject == (response is JsonObject o && o["sErr"] != null), $"{api}: {response}");
        return response;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Checkpoint_keeps_seed_and_consumes_once(bool season)
    {
        var enter = season ? "Rogue3D_EnterSeasonLevel" : "Rogue3D_EnterLevel";
        var upload = season ? "Rogue3D_SaveSeasonFightData" : "Rogue3D_SaveFightData";
        var settle = season ? "Rogue3D_SeasonLevelSettlement" : "Rogue3D_LevelSettlement";
        var room = season ? "Rogue3D_SeasonRoomSettlement" : "Rogue3D_RoomSettlement";
        uint off = season ? 1000u : 0u, str = season ? 2u : 1u;
        int difficulty = season ? 100 : 1, map = season ? 811 : 100, finish = season ? 14 : 6;
        await Call("Rogue3D_CheckOpenAct");
        await Call("Rogue3D_SelectMode", season ? """{"nModeID":1}""" : """{"nModeID":2}""");
        if (!season) await Call("Rogue3D_SelectDiff", """{"nDiffId":1}""");
        await Call(season ? "Rogue3D_SelectSeasonTalent" : "Rogue3D_SelectTalent", """{"nTalentId":101}""");
        var seed = (await Call(enter, $$"""{"nDiffId":{{difficulty}},"tbTeam":[[0,1,103002]]}""")).U("nSeed");
        Assert.True(seed > 0);
        Assert.Equal(103002u, Read(56, str + 3).At(0).At(2).Num());
        await Call(room, """{"nNodeId":2,"tbKill":{},"tbMonster":[]}""");
        await Call(room, """{"nNodeId":2}""");
        Assert.Equal(2u, Get(124, off + 10));
        var checkpoint = $$"""{"a":3,"b":0,"c":101,"d":{{map}},"q":3,"r":2,"st":2,"cache":[[17,0]]}""";
        await Call(upload, "{\"tbData\":" + checkpoint + ",\"chaosWave\":5}");
        Assert.Equal(checkpoint, sync.CustomStr[player.ToShiftedAttrKey(56, str)]);
        await Call(upload, """{"tbData":{"b":42,"q":4}}""", true);
        Assert.Equal(checkpoint, Read(56, str).ToJsonString());
        var battle = new JsonObject { ["nSeed"] = seed, ["nDiffId"] = difficulty, ["tbLog"] = new JsonObject() };
        await Call(settle, battle.ToJsonString());
        Assert.Equal(seed, (await Call(enter, $$"""{"nDiffId":{{difficulty}}}""")).U("nSeed"));
        battle["tbFightData"] = new JsonObject { ["g"] = true, ["q"] = finish, ["d"] = map };
        battle["nSeed"] = seed + 1;
        await Call(settle, battle.ToJsonString(), true);
        battle["nSeed"] = seed;
        var result = await Call(settle, battle.ToJsonString());
        Assert.NotEmpty(result["tbLevelAward"].List());
        Assert.Equal(0u, Get(124, off + 8));
        Assert.Equal(1u, Get(124, off + 4));
        Assert.Equal("{}", Read(56, str).ToJsonString());
        var cash = Get(1, 51);
        Assert.True(cash > 0);
        Assert.Equal(result.ToJsonString(), (await Call(settle, battle.ToJsonString())).ToJsonString());
        Assert.Equal(cash, Get(1, 51));
        Assert.Equal(1u, Get(124, off + 4));
    }

    [Theory]
    [InlineData("Rogue3D_EnterLevel","Rogue3D_SaveFightData","Rogue3D_LevelReset",1)]
    [InlineData("Rogue3D_EnterSeasonLevel","Rogue3D_SaveSeasonFightData","Rogue3D_SeasonLevelReset",100)]
    public async Task Reset_stops_before_unfinished_room(string enter, string save, string reset, int diff)
    {
        var req = $$"""{"nDiffId":{{diff}}}""";
        await Call(enter, req);
        await Call(save, """{"tbData":{"q":3,"r":1}}""");
        var result = await Call(reset, req);
        Assert.NotEmpty(result["tbLevelAward"].List());
        if (diff == 1) Assert.Equal(7u, Get(124, 2));
        await Call(reset, req, true);
    }

    [Fact]
    public async Task Score_uses_table_kills_boss_fraction_and_reward_bits()
    {
        var seed = (await Call("Rogue3DScoreModel_EnterScoreLevel", """{"nBattleId":1,"nID":8476}""")).U("nSeed");
        var input = $$"""{"nSeed":{{seed}},"nBattleId":1,"nID":8476,"tbMonsterList":[[43,600]],"tbLastBoss":[45,5000]}""";
        var result = await Call("Rogue3DScoreModel_ScoreLevelSettlement", input);
        Assert.Equal(10975u, result.U("nNewScore"));
        Assert.Equal(10975u, Get(124, 2401));
        var ids = """{"nLevelId":1,"tbIdList":[1,1]}""";
        var award = await Call("Rogue3DScoreModel_LevelScoreAward", ids);
        Assert.Single(award["tbAwardList"].List());
        Assert.Empty((await Call("Rogue3DScoreModel_LevelScoreAward", ids))["tbAwardList"].List());
        Assert.Equal(10000u, Get(1, 7));
    }

    [Fact]
    public async Task Tech_plan_and_claim_ledgers()
    {
        Set(1, 51, 80);
        await Call("Rogue3D_UpgradeTech", """{"nTechId":101}""");
        Assert.Equal(0u, Get(1, 51));
        await Call("Rogue3D_UpgradeTech", """{"nTechId":101}""", true);
        await Call("Rogue3D_RestrictTech", """{"nTechId":101,"nRestrict":1}""");
        Assert.Equal(1u, Get(124, 501));
        Set(1, 101, 60);
        await Call("Rogue3DScoreModel_BuyBuff", """{"nBuffId":2}""");
        await Call("Rogue3DScoreModel_BuyBuff", """{"nBuffId":2}""", true);
        Assert.Equal(30u, Get(1, 101));
        await Call("Rogue3DScoreModel_SaveBuffPlan", """{"nIndex":6,"tbPlayerBuff":["1-1-1-1",1,"","",""],"tbCommonBuff":[2]}""");
        Assert.Equal(2u, Read(56, 12)["tbCommonBuff"].At(0).Num());
        Set(124, 3, 2);
        var level = """{"tbIdList":[2,2,3]}""";
        Assert.Single((await Call("Rogue3D_GetLevelAward", level))["tbAwardList"].List());
        Assert.Empty((await Call("Rogue3D_GetLevelAward", level))["tbAwardList"].List());
        Assert.Equal(6000u, Get(1, 7));
        Set(124, 3001, 10);
        Assert.NotEmpty((await Call("Rogue3D_MonsterRikiAward", "[1,1]"))["tbAwardList"].List());
        Assert.Empty((await Call("Rogue3D_MonsterRikiAward", "[1]"))["tbAwardList"].List());
    }

    [Fact]
    public async Task Buff_battle_parts_equipment_and_merge()
    {
        await Call("Rogue3D_CheckOpenAct");
        var seed = (await Call("Rogue3DScoreModel_EnterBuffLevel", """{"nBattleId":1,"nID":8473}""")).U("nSeed");
        var input = $$"""{"nSeed":{{seed}},"nBattleId":1,"nID":8473,"nWaves":2,"tbSelectBuff":[5],"tbSaveBuff":[5]}""";
        var result = await Call("Rogue3DScoreModel_BuffLevelSettlement", input);
        Assert.NotEmpty(result["tbUavPart"].List());
        Assert.True((Get(124, 2441) & 32) != 0);
        var count = Get(124, 3104);
        await Call("Rogue3DScoreModel_BuffLevelSettlement", input);
        Assert.Equal(count, Get(124, 3104));
        await Call("Rogue3DUav_ChangeCore", """{"nCoreId":2}""");
        for (uint i = 0; i < 4; i++) Set(124, 3105 + i, 7 | (55u << 6));
        await Call("Rogue3DUav_Equip", """{"nIdx":0,"nSlotIdx":1}""");
        await Call("Rogue3DUav_Merge", "[0,1,2,3]", true);
        await Call("Rogue3DUav_Equip", """{"nIdx":0,"nSlotIdx":0}""");
        await Call("Rogue3DUav_Merge", "[0,0,1,2]", true);
        await Call("Rogue3DUav_Merge", "[0,1,2,3]");
        Assert.NotEqual(0u, Get(124, 3105));
        Assert.Equal(0u, Get(124, 3106));
    }
}
