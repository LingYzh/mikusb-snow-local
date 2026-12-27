using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Database.Inventory;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.GameServer.Server.CallGS.Handlers.Inventory;
using MikuSB.GameServer.Tests.Activity;
using MikuSB.Proto;
using Xunit;

namespace MikuSB.GameServer.Tests.Inventory;

[Collection("Offline progress")]
public sealed class OfflineInventoryTests(OfflineProgressData fixture)
{
    private readonly PlayerInstance player = fixture.NewPlayer();
    private uint Value(uint group, uint sid) => player.Data.Attrs.FirstOrDefault(x => x.Gid == group && x.Sid == sid)?.Val ?? 0;
    private Task<(JsonNode Payload, NtfSyncPlayer? Sync)> Convert(string api, object request) =>
        new ItemConversion().Execute(player, api, JsonNode.Parse(JsonSerializer.Serialize(request)));

    [Fact]
    public async Task Conversion_uses_server_rates_and_preserves_input_when_the_destination_is_full()
    {
        var sync = new NtfSyncPlayer();
        await RewardGrant.GrantAsync(player, sync, [5,5,1,1,9]);
        var input = Assert.Single(player.InventoryManager.InventoryData.Items.Values);
        const string make = "ItemConsole_Synthesis";
        var cmd = new { gdpl = new[] { 5,5,1,2 }, nNum = 2 };
        Assert.Null((await Convert(make, cmd)).Payload["sErr"]);
        Assert.Equal(3u, input.ItemCount);
        var output = player.InventoryManager.GetNormalItemGDPL(ItemTypeEnum.TYPE_SUPPLIES, 5, 1, 2)!;
        Assert.Equal(2u, output.ItemCount);
        var take = await Convert("ItemConsole_Decomposition", cmd);
        Assert.Equal(4, take.Payload["award"]![0]![4]!.GetValue<int>());
        Assert.Equal(7u, input.ItemCount);
        Assert.Null(player.InventoryManager.GetNormalItem(output.UniqueId));

        await RewardGrant.GrantAsync(player, sync, [5,5,1,2,99999]);
        Assert.NotNull((await Convert(make, cmd)).Payload["sErr"]);
        Assert.Equal(7u, input.ItemCount);
    }

    [Fact]
    public async Task Exchange_rejects_overflow_spoofed_templates_and_insufficient_funds()
    {
        RewardGrant.GetOrCreateAttr(player, 1, 5).Val = 320;
        foreach (var row in new uint[][] { [5,21,1,4,3], [5,21,1,4,uint.MaxValue], [5,21,1,4,0], [65541,20,1,4,1], [4,3,2,1,1] })
            Assert.NotNull((await Convert("Item_Exchange", new { tbGDPLN = row })).Payload["sErr"]);
        Assert.Equal(320u, Value(1, 5));
        Assert.Empty(player.InventoryManager.InventoryData.Items);
        var receipt = await Convert("Item_Exchange", new { tbGDPLN = new[] {5,21,1,4,2} });
        Assert.Null(receipt.Payload["sErr"]);
        Assert.Equal(0u, Value(1,5));
        Assert.Equal(2u, Assert.Single(receipt.Sync!.Items).Count);
    }

    [Fact]
    public async Task Exchange_uses_next_bracket_and_resets_together_with_daily_missions()
    {
        const string api = "Cash_Exchange";
        var cmd = new { nExhcangeCash = 2, nExhcangTarget = 4, nCost = 30 };
        var now = OfflineActivityState.SignDayNow();
        OfflineDailyMissions.RefreshDay(player, null, now);
        RewardGrant.GetOrCreateAttr(player, 1, 5).Val = 100;
        var initial = player.Data.Vigor;
        Assert.Null((await Convert(api, cmd)).Payload["sErr"]);
        Assert.NotNull((await Convert(api, cmd)).Payload["sErr"]);
        Assert.Equal(70u, Value(1,5));
        Assert.Equal(initial + 60, player.Data.Vigor);
        Assert.Equal(1u, Value(70,1));
        var silver = new { nExhcangeCash = 2, nExhcangTarget = 3, nCost = 10 };
        Assert.Null((await Convert(api, silver)).Payload["sErr"]);
        Assert.Equal(4680u, Value(1,7));
        Assert.NotNull((await Convert(api, silver)).Payload["sErr"]);
        OfflineDailyMissions.RefreshDay(player, null, now+1);
        Assert.Equal(0u, Value(70,1));
        Assert.Equal(0u, Value(70,2));
        Assert.Null((await Convert(api, cmd)).Payload["sErr"]);
    }

    [Fact]
    public void Flags_preserve_other_bits_and_emit_only_changes()
    {
        var bag = player.InventoryManager.InventoryData;
        var item = new GameWeaponInfo { UniqueId=101, Flag=ItemFlagEnum.FLAG_WEAPON_AUDIO, ItemCount=1 };
        bag.Weapons[101] = item;
        var sync = new NtfSyncPlayer();
        Assert.True(InventoryFlags.Update(player, sync, 101, ItemFlagEnum.FLAG_LOCK, true));
        Assert.True(item.IsLocked);
        Assert.True(InventoryFlags.Protected(item));
        Assert.True(InventoryFlags.Update(player, sync, 101, ItemFlagEnum.FLAG_READED, true));
        Assert.True(InventoryFlags.Update(player, sync, 101, ItemFlagEnum.FLAG_READED, true));
        Assert.False(InventoryFlags.Update(player, sync, 700, ItemFlagEnum.FLAG_LOCK, true));
        Assert.Equal(2, sync.Items.Count);
        Assert.True(InventoryFlags.Update(player, sync, 101, ItemFlagEnum.FLAG_LOCK, false));
        Assert.Equal(ItemFlagEnum.FLAG_READED | ItemFlagEnum.FLAG_WEAPON_AUDIO, item.Flag);
        Assert.False(InventoryFlags.Protected(item));
    }

    [Fact]
    public async Task Timed_stacks_do_not_pay_twice_or_consume_the_wrong_box()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1766030400);
        Assert.Equal(now.AddDays(14).ToUnixTimeSeconds(), InventoryExpiry.ExpiresAt("14", now));
        Assert.Equal(new DateTimeOffset(2025,12,18,4,0,0,TimeSpan.FromHours(8)).ToUnixTimeSeconds(),
            InventoryExpiry.ExpiresAt("2025/12/18 4:00:00", now));
        Assert.Equal(0u, InventoryExpiry.ExpiresAt("", now));
        var sync = new NtfSyncPlayer();
        await RewardGrant.GrantAsync(player, sync, [4,2,2,1,2]);
        await RewardGrant.GrantAsync(player, sync, [4,2,1,6,1]);
        var bag = player.InventoryManager.InventoryData;
        var id = player.InventoryManager.GetNormalItemByTemplateId(GameResourceTemplateId.FromGdpl(4,2,2,1))!.UniqueId;
        var other = bag.Items.Keys.Single(key => key != id);
        Assert.Null(ItemBoxService.UseItems(player, sync, [other], 1, tokenOnly:true));
        Assert.Null(ItemBoxService.UseItems(player, sync, [id,id], 1, tokenOnly:true));
        Assert.Equal(2u, bag.Items[id].ItemCount);
        bag.Items[id].Expiration = 1;
        Assert.Null(ItemBoxService.UseItems(player, sync, [id], 1, tokenOnly:true));
        var removed = new NtfSyncPlayer();
        InventoryExpiry.Recycle(player, removed, [[id,1], [other,1]], 10);
        Assert.Empty(removed.Items);
        InventoryExpiry.Recycle(player, removed, [[id,2],[id,2]], 10);
        Assert.Equal(0u, Assert.Single(removed.Items).Count);
        Assert.Equal(other, Assert.Single(bag.Items).Key);
        Assert.Equal(0u, Value(1,27));
    }

    [Fact]
    public void Private_state_roundtrips_without_permitting_arbitrary_commands_inside_settlements()
    {
        Assert.Null(CallGSRouter.FindSettlement("Item_Exchange"));
        Assert.Null(CallGSRouter.FindSettlement("Chapter_DealLevelSettlement"));
        Assert.Null(CallGSRouter.FindSettlement("unknown"));
        OfflineState.Write(player, 910, new Dictionary<string,uint> { ["score"] = 72 });
        Assert.Equal(72u, OfflineState.Read<Dictionary<string,uint>>(player, 910)["score"]);
        player.SetStrAttr(OfflineState.ServerGroup, 910, "{");
        Assert.ThrowsAny<JsonException>(() => OfflineState.Read<Dictionary<string,uint>>(player, 910));
        OfflineState.Clear(player, 910);
        Assert.Empty(OfflineState.Read<Dictionary<string,uint>>(player, 910));
    }
}
