using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.Inventory;
using MikuSB.GameServer.Server.CallGS.Handlers.Shop;
using MikuSB.Proto;
using Newtonsoft.Json;
using Xunit;

namespace MikuSB.GameServer.Tests.Activity;

[Collection("Offline progress")]
public sealed class OfflineShopTests(OfflineProgressData data)
{
    private readonly PlayerInstance player = data.NewPlayer();
    private static readonly ShopGoodsExcel Supply = Goods("""
        {"ShopId":12,"GoodsId":1198,"GDPLN":[5,26,1,4,1],"Price1":[3,20000],"LimitNum":2}
        """);
    private static readonly ShopGoodsExcel Photo = Goods("""
        {"ShopId":50,"GoodsId":5022,"GDPLN":[22,1,99,24,1],"Price1":[5,28,1,1,5],"LimitNum":1}
        """);
    private static ShopGoodsExcel Goods(string json) => JsonConvert.DeserializeObject<ShopGoodsExcel>(json)!;
    private uint Value(uint gid, uint sid) =>
        player.Data.Attrs.SingleOrDefault(a => a.Gid == gid && a.Sid == sid)?.Val ?? 0;

    [Fact]
    public async Task Only_a_paid_purchase_advances_spending_tasks_and_limit_counters()
    {
        var silver = RewardGrant.GetOrCreateAttr(player, 1, 7);
        silver.Val = 39999;
        var sync = new NtfSyncPlayer();
        Assert.Null((await ShopService.BuyAsync(player, sync, Supply, 2)).Reward);
        Assert.Equal(39999u, silver.Val);
        Assert.Equal(0u, Value(7, 12009));
        Assert.Equal(0u, Value(27, 1198));
        Assert.Empty(sync.Items);
        Assert.Empty(sync.Custom);
        silver.Val = 60000;
        Assert.NotNull((await ShopService.BuyAsync(player, sync, Supply, 2)).Reward);
        Assert.Equal(20000u, silver.Val);
        Assert.Equal(2u, Value(7, 12009));
        Assert.Equal(20000u, Value(7, 12005));
        Assert.Equal(2u, Value(27, 1198));
        Assert.Equal(2u, Assert.Single(player.InventoryManager.InventoryData.Items.Values).ItemCount);
        Assert.Equal("tip.Mall_Limit_Buy", (await ShopService.BuyAsync(player, new(), Supply, 1)).Error);
        Assert.Equal(20000u, silver.Val);
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(4294967295u)]
    [InlineData(214749u)]
    public async Task Out_of_range_or_overflowing_orders_are_rejected_before_mutation(uint count)
    {
        var goods = Goods("""{"GoodsId":44,"GDPLN":[5,26,1,4,1],"Price1":[3,20000]}""");
        RewardGrant.GetOrCreateAttr(player, 1, 7).Val = uint.MaxValue;
        Assert.Null((await ShopService.BuyAsync(player, new(), goods, count)).Reward);
        Assert.Equal(uint.MaxValue, Value(1, 7));
        Assert.Empty(player.InventoryManager.InventoryData.Items);
    }

    [Fact]
    public async Task Missing_templates_are_rejected_before_a_direct_purchase_can_debit_the_wallet()
    {
        var goods = Goods("""{"GoodsId":46,"GDPLN":[5,99,99,99,1],"Price1":[3,100]}""");
        goods.AfterAllDone();
        Assert.False(goods.Deliverable);
        RewardGrant.GetOrCreateAttr(player, 1, 7).Val = 100;
        var sync = new NtfSyncPlayer();
        Assert.Null((await ShopService.BuyAsync(player, sync, goods, 1)).Reward);
        Assert.Equal(100u, Value(1, 7));
        Assert.Equal(0u, Value(27, 46));
        Assert.Empty(sync.Items);
        Assert.Empty(sync.Custom);
    }

    [Fact]
    public async Task Photo_purchases_use_materials_and_never_charge_for_an_already_owned_item()
    {
        var bag = player.InventoryManager.InventoryData.Items;
        Assert.Null((await ShopService.BuyAsync(player, new(), Photo, 1)).Reward);
        await RewardGrant.GrantAsync(player, new(), [5, 28, 1, 1, 10]);
        var price = Assert.Single(bag.Values);
        var sync = new NtfSyncPlayer();
        var result = await ShopService.BuyAsync(player, sync, Photo, 1);
        Assert.Null(result.Error);
        var template = GameResourceTemplateId.FromGdpl(Photo.Gdpln);
        Assert.Single(bag.Values, entry => entry.TemplateId == template);
        Assert.Contains(sync.Items, entry => entry.Template == template && entry.Count == 1);
        Assert.Equal(5u, price.ItemCount);
        var alternate = Goods("""{"GoodsId":5023,"GDPLN":[22,1,99,24,1],"Price1":[5,28,1,1,5]}""");
        Assert.Null((await ShopService.BuyAsync(player, new(), alternate, 1)).Reward);
        Assert.Equal(5u, price.ItemCount);
        Assert.Equal(0u, Value(27, 5023));
    }

    [Fact]
    public async Task A_full_stack_does_not_partially_fill_or_charge_the_customer()
    {
        RewardGrant.GetOrCreateAttr(player, 1, 7).Val = 100000;
        await RewardGrant.GrantAsync(player, new(), [5, 26, 1, 4, 99998]);
        Assert.Null((await ShopService.BuyAsync(player, new(), Supply, 2)).Reward);
        Assert.Equal(99998u, Assert.Single(player.InventoryManager.InventoryData.Items.Values).ItemCount);
        Assert.Equal(100000u, Value(1, 7));
        Assert.Equal(0u, Value(7, 12009));
    }

    [Fact]
    public async Task Auto_opened_daily_box_keeps_the_vigor_item_until_explicit_use()
    {
        var sync = new NtfSyncPlayer();
        var initial = player.Data.Vigor;
        await RewardGrant.GrantAsync(player, sync, [4, 4, 1, 1, 2]);
        var potion = Assert.Single(player.InventoryManager.InventoryData.Items.Values);
        Assert.Equal(GameResourceTemplateId.FromGdpl(4, 2, 1, 6), potion.TemplateId);
        Assert.Equal(2u, potion.ItemCount);
        Assert.Equal(initial, player.Data.Vigor);
        Assert.Null(ItemBoxService.UseItems(player, sync, [potion.UniqueId], 3));
        Assert.Equal("VigorBox_Use", ItemBoxService.UseItems(player, sync, [potion.UniqueId], 1));
        Assert.Equal(initial + 30, player.Data.Vigor);
        Assert.Equal(initial + 30, sync.Core[(uint)PlayerCoreAttribute.Vigor]);
        Assert.Equal(1u, potion.ItemCount);
        Assert.Equal(0u, Value(1, 9));
    }

    [Fact]
    public async Task A_vigor_list_is_all_or_nothing_and_respects_individual_item_ids()
    {
        await RewardGrant.GrantManyAsync(player, new(), [[4, 2, 1, 6, 1], [4, 2, 1, 7, 1]]);
        var bag = player.InventoryManager.InventoryData.Items;
        var ids = bag.Keys.ToArray();
        var sync = new NtfSyncPlayer();
        Assert.Null(ItemBoxService.UseItems(player, sync, [ids[0], ids[0]], 1, true));
        Assert.Null(ItemBoxService.UseItems(player, sync, [ids[0], uint.MaxValue], 1, true));
        Assert.Equal(2, bag.Count);
        player.Data.Vigor = uint.MaxValue - 20;
        Assert.Null(ItemBoxService.UseItems(player, sync, ids, 1, true));
        Assert.Empty(sync.Items);
        player.Data.Vigor = 60;
        Assert.Equal("VigorBox_Use", ItemBoxService.UseItems(player, sync, ids, 1, true));
        Assert.Equal(150u, player.Data.Vigor);
        Assert.Equal(2, sync.Items.Count);
        Assert.All(sync.Items, item => Assert.Equal(0u, item.Count));
        Assert.Empty(bag);
    }

    [Fact]
    public async Task Auto_currency_and_manual_token_boxes_have_different_credit_times()
    {
        var sync = new NtfSyncPlayer();
        await RewardGrant.GrantAsync(player, sync, [4, 1, 8, 1, 3]);
        Assert.Equal(3u, Value(1, 31));
        Assert.Empty(player.InventoryManager.InventoryData.Items);
        await RewardGrant.GrantAsync(player, sync, [4, 2, 2, 1, 2]);
        Assert.Equal(0u, Value(1, 27));
        var token = Assert.Single(player.InventoryManager.InventoryData.Items.Values);
        Assert.Equal("TokenBox_Use", ItemBoxService.UseItems(player, sync, [token.UniqueId], 2));
        Assert.Equal(200u, Value(1, 27));
        Assert.Empty(player.InventoryManager.InventoryData.Items);
    }

    [Fact]
    public void Random_boxes_roll_each_group_independently_and_choice_boxes_enforce_the_configured_group()
    {
        var awards = ItemBoxRewards.Resolve(3, 20, random: new Random(12))!;
        Assert.Equal(3, awards.Count);
        Assert.Equal(20, awards.Where(item => item[0] == 4).Sum(item => (int)item[4]));
        Assert.Equal(40u, Assert.Single(awards, item => item[0] == 5)[4]);
        Assert.Equal(5u, Assert.Single(ItemBoxRewards.Resolve(4, 5)!)[4]);
        Assert.Null(ItemBoxRewards.Resolve(2, 2, [5, 28, 1, 1, 2], 2));
        Assert.Null(ItemBoxRewards.Resolve(2, 2, [5, 28, 1, 1, 50], 1));
        Assert.Equal(4u, Assert.Single(ItemBoxRewards.Resolve(2, 2, [5, 28, 1, 1, 2], 1)!)[4]);
        Assert.Null(ItemBoxRewards.Resolve(2, uint.MaxValue, [5, 28, 1, 1, 2], 1));
    }
}
