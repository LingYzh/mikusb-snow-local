using MikuSB.Data;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.Shop;
using MikuSB.Proto;
using MikuSB.Util;
using Xunit;

namespace MikuSB.GameServer.Tests.Activity;

[Collection("Offline progress")]
public sealed class HistoricalShopTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("MikuSB-history-shop-");
    private readonly string original = ConfigManager.Config.Path.ResourcePath;
    private readonly PlayerInstance player;

    public HistoricalShopTests(OfflineProgressData data)
    {
        player = data.NewPlayer();
        var folder = directory.CreateSubdirectory("dlc").FullName;
        File.WriteAllText(Path.Combine(folder, "dlc_activities.json"), """
            [{"ID":2,"ShopID":[103]},{"ID":35,"ShopID":[145]},{"ID":36,"ShopID":[147,145]}]
            """);
        File.WriteAllText(Path.Combine(folder, "dlc_shop.json"), """
            [{"ShopId":103,"Version":3},{"ShopId":145,"Version":1}]
            """);
        File.WriteAllText(Path.Combine(folder, "dlc_goods.json"), """
            [{"ShopId":103,"GoodsId":10301,"Class":"ordinary","Price1":[4,1,6,2,3],"GDPLN":[5,26,1,4,1]},
             {"ShopId":145,"GoodsId":14501,"Class":"ordinary","Price1":[16,5],"GDPLN":[5,26,1,4,1],"LimitNum":1,"NextID":14502},
             {"ShopId":145,"GoodsId":14502,"Class":"ordinary","Price1":[16,5],"GDPLN":[5,26,1,4,2]}]
            """);
        File.Copy(Path.Combine(original, "cash", "cash.json"), Path.Combine(directory.CreateSubdirectory("cash").FullName, "cash.json"));
        ConfigManager.Config.Path.ResourcePath = directory.FullName;
    }

    private void Select(uint period) => RewardGrant.GetOrCreateAttr(player, 15, 1).Val = period;

    [Fact]
    public void Selecting_a_period_does_not_register_or_unlock_other_shops()
    {
        Select(35);
        var goods = OfflineDlcShops.Find(14501)!;
        Assert.False(GameData.ShopGoodsData.ContainsKey(goods.GoodsId));
        Assert.False(OfflineDlcShops.Active(player, 2, 103));
        Assert.False(OfflineDlcShops.Active(player, 35, 103));
        Assert.False(OfflineDlcShops.CanBuy(player, 36, goods, 1));
        Assert.False(OfflineDlcShops.CanBuy(player, 35, goods, 100));
        Assert.True(OfflineDlcShops.CanBuy(player, 35, goods, 1));
    }

    [Fact]
    public async Task The_reprise_and_manual_refresh_keep_the_same_purchase_and_next_item()
    {
        Select(35);
        var first = Assert.Single(OfflineDlcShops.Shelf(player, 145));
        Assert.Equal(14501u, first.GoodsId);
        Assert.False(OfflineDlcShops.CanBuy(player, 35, OfflineDlcShops.Find(14502)!, 1));
        RewardGrant.GetOrCreateAttr(player, 1, 33).Val = 15;
        Assert.NotNull((await ShopService.BuyAsync(player, new(), first, 1)).Reward);
        Select(36);
        var sync = new NtfSyncPlayer();
        ShopService.RestockShop(player, 145, sync);
        ShopService.BuildGoodsList(player, 145, sync, refresh: true);
        Assert.Equal(1u, ShopService.GetBought(player, first.GoodsId));
        Assert.False(OfflineDlcShops.CanBuy(player, 36, first, 1));
        Assert.Equal(14502u, Assert.Single(OfflineDlcShops.Shelf(player, 145)).GoodsId);
    }

    [Fact]
    public async Task A_cash_GDPL_debits_the_mapped_balance_only_after_a_grant()
    {
        Select(2);
        var goods = Assert.Single(OfflineDlcShops.Shelf(player, 103));
        Assert.Equal(3u, OfflineDlcShops.Version(103));
        Assert.Equal(new uint[] { 10, 3 }, goods.Price1);
        var cash = RewardGrant.GetOrCreateAttr(player, 1, 21);
        cash.Val = 5;
        Assert.Null((await ShopService.BuyAsync(player, new(), goods, 2)).Reward);
        Assert.Equal(5u, cash.Val);
        Assert.NotNull((await ShopService.BuyAsync(player, new(), goods, 1)).Reward);
        Assert.Equal(2u, cash.Val);
    }

    public void Dispose()
    {
        ConfigManager.Config.Path.ResourcePath = original;
        directory.Delete(recursive: true);
    }
}
