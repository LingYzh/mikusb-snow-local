using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.House;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.House;
using MikuSB.Proto;
using Xunit;

namespace MikuSB.GameServer.Tests.Activity;

[Collection("Offline progress")]
public sealed class OfflineHouseTests(OfflineProgressData data)
{
    private readonly PlayerInstance player = data.NewPlayer();
    private readonly NtfSyncPlayer sync = new();
    private readonly uint today = OfflineActivityState.SignDayNow();
    private uint Value(uint sid, uint gid = 101) =>
        player.Data.Attrs.SingleOrDefault(a => a.Gid == gid && a.Sid == sid)?.Val ?? 0;
    private void Set(uint sid, uint value, uint gid = 101) =>
        RewardGrant.GetOrCreateAttr(player, gid, sid).Val = value;
    private JsonObject Room(string request) =>
        JsonNode.Parse(HouseBedroom.Process(player, JsonNode.Parse(request)!.AsObject(), sync))!.AsObject();
    private async Task<JsonObject> Gift(string request) =>
        JsonNode.Parse(await GiveGiftToArea.Process(player, JsonNode.Parse(request)!.AsObject(), sync))!.AsObject();

    [Theory]
    [InlineData(false, 500u, 153391689u)]
    [InlineData(true, 1u, 0u)]
    public void House_mode_is_chosen_once_and_earned_items_survive_relogin(bool progressive, uint favor, uint furniture)
    {
        var initial = new PlayerInstance(PlayerInstance.CreateNewData(123, progressive));
        initial.BuildPlayerAttr();
        initial.BuildPlayerAttr(true);
        uint Read(uint sid) => initial.Data.Attrs.FirstOrDefault(a => a.Gid == 101 && a.Sid == sid)?.Val ?? 0;
        Assert.Equal(favor, Read(50));
        Assert.Equal(furniture, Read(60));
        if (progressive)
        {
            RewardGrant.GetOrCreateAttr(initial, 101, 50).Val = 2;
            RewardGrant.GetOrCreateAttr(initial, 101, 60).Val = 8;
        }
        var reconnect = new PlayerInstance(initial.Data);
        reconnect.BuildPlayerAttr();
        reconnect.BuildPlayerAttr(true);
        Assert.Equal(progressive ? 2u : favor, Read(50));
        Assert.Equal(progressive ? 8u : furniture, Read(60));
        Assert.Equal(initial.Data.Attrs.Count, initial.Data.Attrs.DistinctBy(a => (a.Gid, a.Sid)).Count());
    }

    [Fact]
    public void Occupancy_milestones_measure_distinct_residents_and_keep_the_highest_total()
    {
        const string first = """{"FuncName":"GirlRegister","GirlId":1,"FloorId":2}""";
        Set(50, 10u | 123u << 11);
        Set(100, 10);
        Set(150, 10);
        Room(first);
        Room(first);
        Room("""{"FuncName":"GirlRoomChange","GirlId":1,"RoomId":3}""");
        Assert.Equal(2u, Value(1401, 7));
        Assert.Equal(2u, Value(1414, 7));
        Room("""{"FuncName":"GirlRegister","GirlId":2,"FloorId":2}""");
        Room("""{"FuncName":"GirlRegister","GirlId":3,"FloorId":2}""");
        Assert.Equal(6u, Value(1401, 7));
        Assert.Equal(6u, Value(1414, 7));
        Room("""{"FuncName":"GirlLeaveRoom","GirlId":1,"BedroomId":3}""");
        Assert.Equal(100u, Value(51));
        Assert.Equal(6u, Value(1401, 7));
    }

    [Fact]
    public async Task Valid_gifts_advance_separate_levels_and_unlock_claims_exactly_once()
    {
        var house = new OfflineHouse(player, sync);
        Assert.Empty(await house.ClaimStory(1, 1));
        Assert.Empty(await house.ClaimLevel(2));
        Room("""{"FuncName":"GirlRegister","GirlId":1,"FloorId":2}""");
        await RewardGrant.GrantManyAsync(player, sync, [[8, 1, 1, 3, 1], [8, 1, 2, 3, 1]]);
        var reply = await Gift("""{"FuncName":"GiveGiftToArea","AreaId":1,"tbGDPLN":[8,1,1,3,1]}""");
        Assert.Equal(9000u, reply["AddFavor"]!.GetValue<uint>());
        Assert.Equal(1u, reply["PreLevel"]!.GetValue<uint>());
        Assert.Equal(10u, reply["NewLevel"]!.GetValue<uint>());
        Assert.Equal(10u, Value(50));
        Assert.Equal(2u, Value(1404, 7));
        Assert.Equal(1u | (900u << 11), Value(3100));
        await Gift("""{"FuncName":"GiveGiftToArea","AreaId":1,"tbGDPLN":[8,1,2,3,1]}""");
        Assert.Equal(4u, Value(3100));
        Assert.Equal(8u, Value(1415, 7));
        Assert.Equal(5u | (6u << 20), Value(3111));
        house = new OfflineHouse(player, sync);
        Assert.Empty(await house.ClaimStory(1, 0));
        Assert.Empty(await house.ClaimStory(2, 1));
        Assert.Empty(await house.ClaimLevel(30));
        Assert.Single(await house.ClaimStory(1, 1));
        Assert.Single(await house.ClaimLevel(2));
        var reloaded = new OfflineHouse(player, new());
        Assert.Empty(await reloaded.ClaimStory(1, 1));
        Assert.Empty(await reloaded.ClaimLevel(2));
        Assert.Equal(80u, Value(5, 1));
        Assert.Equal(2u, Value(52));
        Assert.Equal(4u, Value(3102));
    }

    [Fact]
    public void Restored_warmth_uses_earned_points_once_and_excludes_the_lobby_unlock_marker()
    {
        Set(50, 10);
        Set(100, 2u | (23u << 11));
        Set(150, 500);
        player.BuildPlayerAttr();
        Assert.Equal(10u, Value(50));
        var house = new OfflineHouse(player, sync);
        house.RestoreWarmth();
        Assert.Equal(2u | (2u << 11), Value(3100));
        Assert.Equal(3000u, Value(3101));
        Assert.Equal(5u, Value(3111));
        var reconnected = new OfflineHouse(player, new());
        reconnected.RestoreWarmth();
        Assert.False(reconnected.Changed);
    }

    [Fact]
    public async Task Level_thirty_uses_the_next_reward_word_without_overwriting_lower_tiers()
    {
        Set(3100, 30);
        Set(3102, 1u << 29);
        var house = new OfflineHouse(player, sync);
        Assert.Single(await house.ClaimLevel(30));
        Assert.Empty(await house.ClaimLevel(30));
        Assert.Equal(1u << 29, Value(3102));
        Assert.Equal(1u, Value(3103));
        Assert.Equal(50u, Value(5, 1));
    }

    [Fact]
    public void Old_registrations_keep_one_bed_and_prefer_a_reciprocal_assignment()
    {
        Set(51, 100);
        Set(2551, 1);
        Set(2552, 1);
        Set(101, 4);
        Set(2553, 2);
        Set(2554, 2);
        var house = new OfflineHouse(player, sync);
        house.RepairRooms();
        Assert.Equal(1u, house.Room(1));
        Assert.Equal(4u, house.Room(2));
        Assert.Equal(0u, Value(2552));
        Assert.Equal(0u, Value(2553));
        Assert.Equal(1u, sync.Custom[player.ToPackedAttrKey(101, 51)]);
        Assert.Equal(0u, sync.Custom[player.ToShiftedAttrKey(101, 2553)]);
        var again = new OfflineHouse(player, null);
        again.RepairRooms();
        Assert.False(again.Changed);
    }

    [Fact]
    public void Registration_is_idempotent_and_leaving_does_not_clear_another_room()
    {
        const string register = """{"FuncName":"GirlRegister","GirlId":1,"FloorId":3}""";
        Assert.Equal("GirlRegisterSuccess", Room(register)["FuncName"]!.GetValue<string>());
        Room(register);
        Assert.Equal(9u, Value(51));
        Assert.Equal(1u, Value(2559));
        Assert.Equal(0u, Value(2560));
        Assert.Equal(1u, Value(2601));
        var house = new OfflineHouse(player, sync);
        Assert.False(house.Register(1, 1));
        Assert.False(house.Register(2, 5));
        Assert.False(house.Register(51, 2));
        Assert.False(house.Move(2, 25));
        Assert.True(house.Register(2, 3));
        Assert.True(house.Swap(9, 10));
        Assert.Equal(10u, house.Room(1));
        Assert.Equal(9u, house.Room(2));
        Assert.False(house.Leave(1, 9));
        var reply = Room("""{"FuncName":"GirlRoomChange","GirlId":1,"RoomId":100}""");
        Assert.Equal(10u, reply["OldRoomId"]!.GetValue<uint>());
        Assert.Equal(100u, reply["NewRoomId"]!.GetValue<uint>());
        Assert.Equal(0u, Value(2560));
        Assert.Equal(2u, Value(2559));
        Assert.Equal(0u, Value(2650));
        Assert.Equal(2u, Value(2601));
        Assert.Equal(0u, Value(53));
        Assert.False(Room("""{"FuncName":"DoDailyTalk","GirlId":1}""")["bSuccess"]!.GetValue<bool>());
        Assert.Equal(0u, Value(12002, 7));
        Assert.True(new OfflineHouse(player, sync).Register(3, 3));
        Assert.Equal(3u, Value(2560));
    }

    [Fact]
    public void Full_floor_does_not_occupy_the_next_floor_or_the_special_room_100()
    {
        var house = new OfflineHouse(player, sync);
        for (uint girl = 1; girl <= 9; girl++)
            Assert.True(house.Register(girl, 2));
        Assert.Equal(100u, house.Room(9));
        Assert.Equal(0u, Value(2559));
        Assert.True(house.Leave(4, 4));
        Assert.True(house.Register(9, 2));
        Assert.Equal(4u, house.Room(9));
        Assert.Equal(9u, Value(2554));
    }

    [Fact]
    public void Talk_is_consumed_once_and_unlocks_the_next_story_after_rollover()
    {
        const string talk = """{"FuncName":"DoDailyTalk","GirlId":1}""";
        Set(55, 1);
        Set(50, 1u | (900u << 11));
        Set(3111, 5);
        Room("""{"FuncName":"GirlRegister","GirlId":1,"FloorId":2}""");
        Assert.Equal(15u, Value(53));
        new OfflineHouse(player, null).RefreshEvent(today);
        Assert.Equal(15u, Value(53));
        var result = Room(talk);
        Assert.Equal(105u, result["AddFavor"]!.GetValue<uint>());
        Assert.Equal(1u, result["PreLevel"]!.GetValue<uint>());
        Assert.Equal(2u, result["NewLevel"]!.GetValue<uint>());
        Assert.Equal(2u | (5u << 11), Value(50));
        Assert.Equal(5000u, Value(3101));
        Assert.Equal("DoDailyTalk", result["FuncName"]!.GetValue<string>());
        Assert.Equal(15u, result["EventId"]!.GetValue<uint>());
        Assert.Equal(1u | (1u << 30), Value(55));
        Assert.Equal(0u, Value(53));
        Assert.Equal(2u, Value(12002, 7));
        Assert.Equal(2u, Value(111, 2));
        Assert.Equal(2u, Value(1509, 7));
        Assert.False(Room(talk)["bSuccess"]!.GetValue<bool>());
        Assert.Equal(2u, Value(1509, 7));
        Assert.Equal(2u | (5u << 11), Value(50));
        Set(20120, (today - 1) * 2 + 1, 10009);
        Set(96, today - 1, 10009);
        player.SessionDay = today - 1;
        var reset = OfflineActivityState.RefreshSessionDay(player, today);
        Assert.NotNull(reset);
        Assert.Equal(16u, reset.Custom[player.ToShiftedAttrKey(101, 53)]);
        Assert.Equal(0u, Value(111, 2));
        Assert.Null(OfflineActivityState.RefreshSessionDay(player, today));
        Assert.Equal(16u, Room(talk)["EventId"]!.GetValue<uint>());
        Assert.Equal(4u, Value(71));
        Assert.Equal(4u, Value(1509, 7));
    }

    [Fact]
    public void Furniture_prerequisite_is_checked_before_offering_a_story()
    {
        var house = new OfflineHouse(player, sync);
        Assert.True(house.Register(3, 4));
        house.RefreshEvent(today);
        Assert.Equal(0u, Value(2601));
        Set(60, 1u << 3);
        new OfflineHouse(player, sync).RefreshEvent(today);
        Assert.Equal(3u, Value(2601));
        Assert.Equal(20u, Value(153));
    }

    [Fact]
    public async Task Shop_charges_one_quoted_currency_and_rejects_unavailable_or_duplicate_purchases()
    {
        const string request = """{"FuncName":"ExchangeGift","Index":1}""";
        Set(27, 199, 1);
        Set(3, 800, 1);
        Assert.False((await Gift(request))["bSuccess"]!.GetValue<bool>());
        Assert.Empty(player.InventoryManager.InventoryData.Items);
        Assert.Equal(199u, Value(27, 1));
        Set(27, 500, 1);
        foreach (var invalid in new[] {
            """{"FuncName":"ExchangeGift","Index":1,"UseGold":true}""",
            """{"FuncName":"ExchangeGift","Index":3}""",
            """{"FuncName":"ExchangeGift","Index":9999,"GiftId":101}""" })
            Assert.False((await Gift(invalid))["bSuccess"]!.GetValue<bool>());
        var result = await Gift(request);
        Assert.Equal("ExchangeGiftRsp", result["FuncName"]!.GetValue<string>());
        Assert.Equal("[[8,1,1,3,1]]", result["Award"]!.ToJsonString());
        Assert.False((await Gift(request))["bSuccess"]!.GetValue<bool>());
        Assert.Equal(300u, Value(27, 1));
        Assert.Equal(800u, Value(3, 1));
        Assert.Single(player.InventoryManager.InventoryData.Items);
    }

    [Fact]
    public void Stale_offer_id_is_reconciled_to_the_displayed_gift_template()
    {
        var offer = GameData.GiftExchangeByIndex[1];
        Assert.Equal(101u, offer.GiftId);
        Assert.Same(offer, GameData.GiftExchangeData[101]);
        Assert.False(GameData.GiftExchangeData.ContainsKey(999));
    }

    [Fact]
    public async Task Gold_sale_uses_UTC8_and_the_discount_expires_at_the_end_boundary()
    {
        var offer = GameData.GiftExchangeByIndex[2];
        var end = new DateTimeOffset(2026, 4, 27, 4, 0, 0, TimeSpan.FromHours(8));
        Set(5, 1280, 1);
        var house = new OfflineHouse(player, sync);
        Assert.Empty(await house.Exchange(offer, true, end));
        Assert.NotEmpty(await house.Exchange(offer, true, end.AddSeconds(-1)));
        Assert.Equal(0u, Value(5, 1));
        Assert.Single(player.InventoryManager.InventoryData.Items);
    }

    [Fact]
    public async Task Npc_offer_uses_the_legacy_counter_and_cannot_charge_a_full_stack()
    {
        const string request = """{"FuncName":"ExchangeGift","Index":1001}""";
        Set(27, 1000, 1);
        Assert.True((await Gift(request))["bSuccess"]!.GetValue<bool>());
        var stack = player.InventoryManager.InventoryData.Items.Values.Single();
        stack.ItemCount = 99999;
        Assert.False((await Gift(request))["bSuccess"]!.GetValue<bool>());
        Assert.Equal(1u, Value(136));
        stack.ItemCount = 1;
        Assert.True((await Gift(request))["bSuccess"]!.GetValue<bool>());
        Assert.False((await Gift(request))["bSuccess"]!.GetValue<bool>());
        Assert.Equal(2u, Value(136));
        Assert.Equal(2u, stack.ItemCount);
        Assert.Equal(600u, Value(27, 1));
    }

    [Fact]
    public async Task Gift_batch_validates_every_entry_before_consuming_and_sets_only_the_right_bits()
    {
        Set(60, 1u << 27);
        Set(27, 200, 1);
        await Gift("""{"FuncName":"ExchangeGift","Index":1}""");
        Assert.True(new OfflineHouse(player, sync).Register(1, 2));
        const string first = "[8,1,1,3,1]";
        const string second = "[8,1,2,3,1]";
        const string both = """{"FuncName":"GiveGiftToArea","AreaId":1,"tbGDPLN":[[8,1,1,3,1],[8,1,2,3,1]]}""";
        foreach (var payload in new[] { $"[{first},{second}]", $"[{first},{first}]", $"[{first},false]",
                     "[8,1,1,3,2]", "[8,1,1,3]", "[8,257,1,3,1]", "[8,1,1,3,-1]" })
        {
            var rejected = await Gift($$"""{"FuncName":"GiveGiftToArea","AreaId":1,"tbGDPLN":{{payload}}}""");
            Assert.False(rejected["bSuccess"]!.GetValue<bool>());
            Assert.Null(rejected["AreaId"]);
            Assert.Single(player.InventoryManager.InventoryData.Items);
            Assert.Equal(1u << 27, Value(60));
            Assert.Equal(0u, Value(206, 7));
        }
        await RewardGrant.GrantAsync(player, sync, [8, 1, 2, 3, 1]);
        var reply = await Gift(both);
        Assert.Equal("[101,102]", reply["AddFurList"]!.ToJsonString());
        Assert.Equal("GiveGiftToAreaSuccess", reply["FuncName"]!.GetValue<string>());
        Assert.Equal((1u << 27) | (1u << 3) | (1u << 6), Value(60));
        Assert.Empty(player.InventoryManager.InventoryData.Items);
        Assert.Equal(2u, Value(206, 7));
        Assert.False((await Gift(both))["bSuccess"]!.GetValue<bool>());
        Set(27, 200, 1);
        Assert.False((await Gift("""{"FuncName":"ExchangeGift","Index":1}"""))["bSuccess"]!.GetValue<bool>());
        Assert.Equal(200u, Value(27, 1));
    }

    [Fact]
    public async Task Single_gift_cannot_target_a_different_area()
    {
        await RewardGrant.GrantAsync(player, sync, [8, 70, 11, 3, 1]);
        Assert.False((await Gift("""{"FuncName":"GiveGiftToArea","AreaId":80,"tbGDPLN":[8,70,11,3,1]}"""))["bSuccess"]!.GetValue<bool>());
        Assert.True((await Gift("""{"FuncName":"GiveGiftToArea","AreaId":70,"tbGDPLN":[8,70,11,3,1]}"""))["bSuccess"]!.GetValue<bool>());
        Assert.Equal(8u, Value(16102));
        Assert.Empty(player.InventoryManager.InventoryData.Items);
    }
}
