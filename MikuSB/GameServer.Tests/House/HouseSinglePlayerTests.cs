using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.House;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.House;
using MikuSB.GameServer.Tests.Activity;
using MikuSB.Proto;
using MikuSB.Util;
using Xunit;

namespace MikuSB.GameServer.Tests.House;

[Collection("Offline progress")]
public sealed class HouseSinglePlayerTests : IDisposable
{
    private readonly PlayerInstance player;
    private readonly NtfSyncPlayer sync = new();
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("MikuSB-solo-house-");
    private readonly string previous = ConfigManager.Config.Path.ResourcePath;

    public HouseSinglePlayerTests(OfflineProgressData data)
    {
        player = data.NewPlayer();
        _ = OfflineActivityQuests.QuestType(5001);
        ConfigManager.Config.Path.ResourcePath = folder.FullName;
        Table("house/talk_options", """
            [{"NpcId":1,"OptionCondition3":"HasSwimwear","OptionCondition8":["HasAreaSuit",[90,91]]},
             {"NpcId":2,"OptionCondition3":["HasAreaSuit",[90]]}]
            """);
        Table("house/npc_suit", """
            [{"NpcId":0,"SuitId":1,"AutoGet":1},{"NpcId":0,"SuitId":3,"NeedItem":[16,3,1,1]},
             {"NpcId":0,"SuitId":60},{"NpcId":1,"SuitId":2,"AutoGet":1}]
            """);
    }

    public void Dispose()
    {
        ConfigManager.Config.Path.ResourcePath = previous;
        folder.Delete(true);
    }

    private void Table(string name, string json)
    {
        var path = Path.Combine(folder.FullName, name + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, json);
    }

    private uint Read(uint sid) => HouseAttr.Read(player, sid);
    private static JsonObject Obj(string body) => JsonNode.Parse(body)!.AsObject();

    [Fact]
    public void Area_and_beach_outfits_have_separate_storage_and_use_actual_switch_options()
    {
        var house = new OfflineHouse(player, sync);
        Assert.True(house.SetDecorAttribute(1, 7, 2, false));
        Assert.True(house.SetDecorAttribute(1, 8, 80, false));
        Assert.False(house.SetDecorAttribute(2, 8, 80, false));
        Assert.False(house.SetDecorAttribute(1, 8, 90, false));
        Assert.True(house.SetAreaSuit(1, 90, 90, out var slot));
        Assert.Equal(24u, slot);
        Assert.True(house.SetAreaSuit(1, 91, 1, out slot));
        Assert.Equal(25u, slot);
        Assert.False(house.SetAreaSuit(1, 80, 80, out _));
        Assert.False(house.SetAreaSuit(1, 92, 92, out _));
        Assert.False(house.SetAreaSuit(1, 90, 91, out _));
        Assert.Equal(2u, Read(57));
        Assert.Equal(80u, Read(58));
        Assert.Equal((90u << 16) | 90, Read(74));
        Assert.Equal((1u << 16) | 91, Read(75));
        Assert.True(new OfflineHouse(player, new()).SetAreaSuit(1, 90, 1, out slot));
        Assert.Equal(24u, slot);
        Assert.Equal((1u << 16) | 90, Read(74));
        Assert.Equal((1u << 16) | 91, Read(75));
    }

    [Fact]
    public void Generic_changes_cannot_replace_another_slot_or_write_progress()
    {
        bool Change(string body) => Obj(HouseDecor.Process(player, Obj(body), sync))["bSuccess"]!.GetValue<bool>();
        Assert.True(Change("""{"FuncName":"SetCharacterAttr","Detail":1,"Attr":24,"Num":5898330}"""));
        Assert.True(Change("""{"FuncName":"UpdateCharacterAttr","Detail":1,"Attr":24,"Num":-5832704}"""));
        Assert.Equal(65626u, Read(74));
        Assert.False(Change("""{"FuncName":"SetCharacterAttr","Detail":1,"Attr":26,"Num":5898330}"""));
        Assert.False(Change("""{"FuncName":"SetCharacterAttr","Detail":1,"Attr":24,"Num":65536}"""));
        Assert.False(Change("""{"FuncName":"UpdateCharacterAttr","Detail":1,"Attr":24,"Num":4294967295}"""));
        Assert.False(Change("""{"FuncName":"SetCharacterAttr","Attr":7,"Num":1}"""));
        Assert.False(Change("""{"FuncName":"SetCharacterAttr","Detail":0,"Attr":7,"Num":60}"""));
        Assert.False(Change("""{"FuncName":"SetCharacterAttr","Detail":0,"Attr":7,"Num":3}"""));
        Assert.Equal(0u, Read(7));
        Assert.True(Change("""{"FuncName":"SetCharacterAttr","Detail":0,"Attr":7,"Num":1}"""));
        Assert.False(Change("""{"FuncName":"UpdateCharacterAttr","Detail":1,"Attr":0,"Num":500}"""));
        Assert.Equal(65626u, Read(74));
        Assert.True(Change("""{"FuncName":"SetCharacterAttr","Detail":1,"Attr":24,"Num":0}"""));
        Assert.Equal(0u, Read(74));
    }

    [Fact]
    public void Full_legacy_slots_and_invalid_npcs_do_not_evict_or_trigger_success_animation()
    {
        for (uint i = 74; i <= 79; i++) RewardGrant.GetOrCreateAttr(player, 101, i).Val = i | 1u << 16;
        var reply = Obj(HouseNpc.Process(player,
            Obj("""{"FuncName":"ChangeNpcSuitByAreaId","NpcId":1,"AreaId":90,"SuitId":90}"""), sync, out var changed));
        Assert.Null(changed);
        Assert.Equal("CompleteAchievementRsp", reply["FuncName"]!.GetValue<string>());
        Assert.Equal(74u | 1u << 16, Read(74));
        Assert.Empty(sync.Custom);
        foreach (var bad in new[] { """{"FuncName":"ChangeNpcSuit","SuitId":1}""",
            """{"FuncName":"ChangeGirlBeachSuitId","NpcId":999,"SuitId":80}""",
            """{"FuncName":"ChangeNpcSuitByAreaId","NpcId":2,"AreaId":65626,"SuitId":90}""" })
        {
            Assert.False(Obj(HouseNpc.Process(player, Obj(bad), sync, out changed))["bSuccess"]!.GetValue<bool>());
            Assert.Null(changed);
        }
        var ok = Obj(HouseNpc.Process(player,
            Obj("""{"FuncName":"ChangeNpcSuitByAreaId","NpcId":2,"AreaId":90,"SuitId":90}"""), sync, out changed));
        Assert.Equal("ChangeNpcSuitByAreaIdRsp", ok["FuncName"]!.GetValue<string>());
        Assert.Equal(124u, changed!.Sid);
        Assert.Equal(5898330u, changed.Val);
        Assert.Equal(changed.Val, sync.Custom[player.ToPackedAttrKey(101, 124)]);
    }

    [Fact]
    public void Invalid_local_wall_dimensions_never_erase_the_existing_layout()
    {
        Table("house/customize_item", """[{"FurnitureTmpId":37,"WallID":1}]""");
        Table("house/gift", """[{"FurnitureTmpId":37,"DefaultHad":1}]""");
        Table("_Mod/Local/house-walls", "[{");
        var house = new OfflineHouse(player, sync);
        var saved = (2u << 16) | 37;
        RewardGrant.GetOrCreateAttr(player, 101, 19000).Val = saved;
        Assert.False(house.SaveWall(1, JsonNode.Parse("[[37,1]]")));
        Assert.Equal(saved, Read(19000));
        Assert.False(house.Changed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Runtime_wall_dimensions_support_multicell_overlap_and_reject_partial_or_invalid_measurements(bool hasGrid)
    {
        Table("house/customize_item", """
            [{"FurnitureTmpId":37,"WallID":1,"Width":4,"Height":2},
             {"FurnitureTmpId":40,"WallID":1,"Width":5,"Height":3}]
            """);
        Table("house/gift", """[{"FurnitureTmpId":37,"DefaultHad":1},{"FurnitureTmpId":40,"DefaultHad":1}]""");
        if (hasGrid) Table("_Mod/Local/house-walls", """[{"WallID":1,"Columns":10,"Rows":5}]""");
        bool Save(string grid, string layout = "[[37,1],[40,26]]") => Obj(HouseDecor.Process(player, Obj(
            $$"""{"FuncName":"CustomWallSave","nWallId":1,"tbLayout":{{layout}},{{grid}}}"""), new()))["sErr"] == null;
        const string dimensions = "\"nColumns\":10,\"nRows\":5";
        Assert.True(Save(dimensions));
        Assert.False(Save(dimensions, "[[37,1],[40,13]]"));
        Assert.False(Save(dimensions, "[[37,8]]"));
        Assert.False(Save(dimensions, "[[40,31]]"));
        Assert.False(Save("\"nRows\":5"));
        Assert.False(Save("\"nColumns\":10"));
        foreach (var n in new[] { "null", "0", "-1", "65536", "1.5", "\"10\"", "true", "4294967295" })
            Assert.False(Save($"\"nColumns\":{n},\"nRows\":5"));
        Assert.Equal(37u | (1u << 16), Read(19000));
        Assert.Equal(40u | (26u << 16), Read(19001));
        Assert.Equal(!hasGrid, Save("\"nColumns\":11,\"nRows\":6", "[[37,1]]"));
        Assert.True(Save(dimensions, "[]"));
        Assert.Equal(0u, Read(19000));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Multicell_placement_is_atomic_with_or_without_measured_grid(bool hasGrid)
    {
        Table("house/customize_item", """
            [{"FurnitureTmpId":37,"WallID":1,"Width":4,"Height":2},
             {"FurnitureTmpId":40,"WallID":1,"Width":5,"Height":3}]
            """);
        Table("house/gift", """[{"FurnitureTmpId":37,"DefaultHad":1},{"FurnitureTmpId":40,"DefaultHad":1}]""");
        if (hasGrid) Table("_Mod/Local/house-walls", """[{"WallID":1,"Columns":10,"Rows":5}]""");
        var house = new OfflineHouse(player, sync);
        bool Save(string data) => house.SaveWall(1, JsonNode.Parse(data));
        Assert.True(Save("[[40,5],[37,1]]"));
        Assert.False(Save("[[40,3],[37,1]]"));
        Assert.False(Save("[[37,65534]]"));
        if (hasGrid)
        {
            Assert.False(Save("[[37,1],[40,13]]"));
            Assert.False(Save("[[37,8]]"));
            Assert.False(Save("[[40,31]]"));
        }
        Assert.Equal((1u << 16) | 37, Read(19000));
        Assert.Equal((5u << 16) | 40, Read(19001));
        Assert.True(Save("[[37,1],[40,26]]"));
        Assert.True(Save("{}"));
        Assert.Equal(0u, Read(19000));
        Assert.Equal(0u, Read(19001));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Throw_menu_keeps_two_selectable_girls_and_a_tutorial(bool tutorial, bool two)
    {
        var levels = """[{"LevelID":1,"GirlID":1},{"LevelID":2,"GirlID":8}]""";
        if (tutorial) levels = levels[..^1] + """,{"LevelID":101,"GirlID":8}]""";
        Table("house/Throw/ThrowNormalLevel", levels);
        Table("house/Throw/ThrowGirl", """
            [{"GirlID":1,"ChallengeLevel":{"1":42}},
             {"GirlID":8,"ChallengeLevel":{"1":10}},{"GirlID":13,"ChallengeLevel":{"1":2}}]
            """.Replace("42", two ? "1" : "0"));
        var reply = Obj(ThrowGameEnterMainUI.Menu());
        Assert.Equal(tutorial && two, reply["bSuccess"]!.GetValue<bool>());
        if (tutorial && two)
            Assert.Equal(13, Assert.Single(reply["tblockGirlList"]!.AsArray())!.GetValue<int>());
        else
            Assert.NotNull(reply["sErr"]);
    }

    [Fact]
    public void Throw_tutorial_response_uses_the_client_callback_and_only_guide_indexes()
    {
        for (uint i = 0; i <= 4; i++)
        {
            var reply = Obj(ThrowGameTutorialFinish.TutorialResponse(i));
            Assert.Equal("ThrowTutorialFinish", reply["FuncName"]!.GetValue<string>());
            Assert.Equal(i <= 3, reply["bSuccess"]!.GetValue<bool>());
            if (i <= 3) Assert.Equal(i, reply["Index"]!.GetValue<uint>());
            else Assert.NotNull(reply["sErr"]);
        }
    }
    [Fact]
    public void Delayed_reconnect_delivery_only_replays_once_and_does_not_swallow_a_later_match()
    {
        bool Settle(uint now)
        {
            var house = new OfflineHouse(player, new());
            Assert.True(house.FinishWaterGun(1, 5, 0, 1, [1, 1, 1], now));
            return house.Changed;
        }
        Assert.True(Settle(100));
        OfflineHouse.MarkWaterGunReconnect(player, 201);
        Assert.False(Settle(213));
        Assert.False(Settle(216));
        Assert.Equal(100u, Read(15012));
        Assert.True(Settle(225));
        Assert.Equal(2u, Read(15011));
        Assert.False(Settle(223));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Endless_result_screen_choice_proves_delivery_before_disconnect(int choice)
    {
        RewardGrant.GetOrCreateAttr(player, 101, 15151).Val = 1;
        RewardGrant.GetOrCreateAttr(player, 101, 15201).Val = 1;
        Assert.True(new OfflineHouse(player, new()).FinishWaterGun(2, 5, 0, 1, [1, 1, 1], 100));
        Assert.True(HouseInteractionLog.Record(player,
            Obj($$"""{"FuncName":"RouletteChooseLog","SuccessRound":1,"Choose":{{choice}}}""")));
        OfflineHouse.MarkWaterGunReconnect(player, 155);
        var fresh = new OfflineHouse(player, new());
        Assert.True(fresh.FinishWaterGun(2, 5, 0, 1, [1, 1, 1], 171));
        Assert.True(fresh.Changed);
    }

    [Fact]
    public async Task Native_card_id_and_rounds_must_match_the_player_before_roulette_settlement()
    {
        var request = Obj("""
            {"FuncName":"RouletteEnd","ModeType":1,"GirlId":5,"GirlItemId":12,
             "IsSuccess":0,"Rounds":1,"RoundsState":[1,1,1]}
            """);
        player.CharacterManager.CharacterData.Characters.Add(new()
            { Guid = 12, TemplateId = MikuSB.Data.GameResourceTemplateId.FromGdpl(1, 2, 1, 1) });
        async Task<JsonObject> Finish() => Obj(await HouseLeisure.Process(player, request, sync, 100));
        var bad = await Finish();
        Assert.NotNull(bad["sErr"]);
        Assert.Equal(2u, bad["IsSuccess"]!.GetValue<uint>());
        player.CharacterManager.CharacterData.Characters[0].TemplateId = MikuSB.Data.GameResourceTemplateId.FromGdpl(1, 5, 1, 1);
        request.Remove("RoundsState");
        Assert.NotNull((await Finish())["sErr"]);
        request["RoundsState"] = JsonNode.Parse("[1,1,1]");
        request["Rounds"] = JsonNode.Parse("-1");
        Assert.NotNull((await Finish())["sErr"]);
        Assert.Equal(0u, Read(15012));
        request["Rounds"] = JsonNode.Parse("1");
        var ok = await Finish();
        Assert.True(ok["bSuccess"]!.GetValue<bool>());
        Assert.Equal(0u, ok["IsSuccess"]!.GetValue<uint>());
        Assert.Equal(100u, Read(15012));
        Assert.Equal(1u, Read(15019));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(2, 0)]
    public async Task Plot_card_five_in_slot_five_only_completes_the_guide_on_success(int reason, uint expected)
    {
        player.CharacterManager.CharacterData.Characters.Add(new()
            { Guid = 5, TemplateId = MikuSB.Data.GameResourceTemplateId.FromGdpl(1, 5, 1, 1) });
        var request = Obj($$"""
            {"FuncName":"RouletteEnd","ModeType":1,"GirlId":5,"GirlItemId":5,
             "IsSuccess":{{reason}},"Rounds":1,"RoundsState":[1,1,1]}
            """);
        var reply = Obj(await HouseLeisure.Process(player, request, sync, 100));
        Assert.Null(reply["sErr"]);
        Assert.Equal(expected, Read(15019));
    }
}
