using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Server.CallGS.Handlers.Shop;
using MikuSB.Proto;
using Newtonsoft.Json;
using Xunit;

namespace MikuSB.GameServer.Tests.OnlineLocal;

public sealed partial class OnlineContracts
{
    private async Task WithDlcCatalog(Func<Task> scenario)
    {
        var registered = GameData.ShopGoodsData.Keys.ToHashSet();
        var pages = GameData.ShopTabData.Keys.ToHashSet();
        var shelves = GameData.ShopGoodsByShop.Keys.ToHashSet();
        var profiles = GameData.ProfileData.Keys.ToHashSet();
        try
        {
            foreach (var row in LocalTables.Rows("dlc/dlc_goods").Where(g => g.Number("ShopId") is >= 303 and <= 306))
            {
                var item = LocalTables.Numbers(row["GDPLN"]);
                if (item[0] is 4 or 5) AddTemplate(item[0], item[1], item[2], item[3]);
                else
                {
                    var profile = LocalTables.Rows("item/templates/profile").Single(r =>
                        r.Number("Genre") == item[0] && r.Number("Detail") == item[1] &&
                        r.Number("Particular") == item[2] && r.Number("Level") == item[3]);
                    var template = JsonConvert.DeserializeObject<ProfileExcel>(profile.ToJsonString())!;
                    GameData.ProfileData.TryAdd(template.GetId(), template);
                }
            }

            OnlineShop.Register();
            OnlineShop.Register();
            await scenario();
        }
        finally
        {
            foreach (var id in GameData.ShopGoodsData.Keys.Except(registered).ToArray()) GameData.ShopGoodsData.Remove(id);
            foreach (var id in GameData.ShopTabData.Keys.Except(pages).ToArray()) GameData.ShopTabData.Remove(id);
            foreach (var id in GameData.ShopGoodsByShop.Keys.Except(shelves).ToArray()) GameData.ShopGoodsByShop.Remove(id);
            foreach (var shelf in GameData.ShopGoodsByShop.Values)
                shelf.RemoveAll(r => OnlineShop.IsOnlineShop(r.ShopId) && !registered.Contains(r.GoodsId));
            foreach (var id in GameData.ProfileData.Keys.Except(profiles).ToArray()) GameData.ProfileData.Remove(id);
        }
    }

    [Fact]
    public Task DlcCatalogHonorsActualGoodsDatesChipOwnershipAndPersistentLimits() =>
        WithDlcCatalog(async () =>
        {
            Assert.All(Enumerable.Range(301, 6), id => Assert.True(GameData.ShopTabData.ContainsKey((uint)id)));
            Assert.Equal(3, GameData.ShopGoodsByShop[303].Count);
            Assert.Equal(18, GameData.ShopGoodsByShop[304].Count);
            Assert.Equal(9, GameData.ShopGoodsByShop[305].Count);
            Assert.Equal(5, GameData.ShopGoodsByShop[306].Count);
            Assert.Equal(new uint[] { 11, 1, 73, 1, 1 }, GameData.ShopGoodsData[30109].Gdpln);
            Assert.Equal(new uint[] { 5, 29, 20, 1, 30 }, GameData.ShopGoodsData[30111].Gdpln);
            Assert.True(OnlineShop.IsOpen(303));
            Assert.True(OnlineShop.IsOpen(304));
            Assert.False(OnlineShop.IsOpen(301));
            Assert.False(OnlineShop.IsOpen(302));
            Assert.False(OnlineShop.IsOpen(305));
            Assert.False(OnlineShop.IsOpen(306));
            Assert.True(OnlineShop.IsOpen(50));
            foreach (var tab in LocalTables.Rows("dlc/dlc_shop").Where(t => OnlineShop.IsOnlineShop(t.Number("ShopId"))))
            {
                var id = tab.Number("ShopId");
                var start = OfflineActivityState.Timestamp(tab["StartTime"]!.GetValue<string>());
                var end = OfflineActivityState.Timestamp(tab["EndTime"]!.GetValue<string>());
                Assert.False(OnlineShop.IsOpen(id, start - 1));
                Assert.True(OnlineShop.IsOpen(id, start));
                Assert.True(OnlineShop.IsOpen(id, end - 1));
                Assert.False(OnlineShop.IsOpen(id, end));
            }
            var standard = JsonConvert.DeserializeObject<ShopGoodsExcel>("""{"ShopId":50,"GoodsId":5001}""")!;
            Assert.True(OnlineShop.CanBuy(player, standard, 101));
            Assert.False(OnlineShop.IsOnlineShop(50));

            var catalogue = new NtfSyncPlayer();
            Assert.Equal(18, ShopService.BuildGoodsList(player, 304, catalogue)["goodsList"]!.AsArray().Count);
            Assert.Empty(ShopService.BuildGoodsList(player, 305, catalogue)["goodsList"]!.AsArray());
            Assert.Empty(ShopService.BuildGoodsList(player, 306, catalogue)["goodsList"]!.AsArray());
            async Task<bool> Buy(uint goods, uint count = 1)
            {
                var purchase = new NtfSyncPlayer();
                var (reward, error) = await ShopService.BuyAsync(player, purchase, GameData.ShopGoodsData[goods], count);
                Assert.Equal(error == null, reward != null);
                if (error != null)
                {
                    Assert.Empty(purchase.Items);
                    Assert.Empty(purchase.Custom);
                }
                return reward != null;
            }

            Set(1, 125, 1999);
            Assert.False(await Buy(30401));
            Assert.Equal(1999u, Get(1, 125));
            Assert.Equal(0u, Get(7, 21125));
            Set(1, 125, 5000);
            Assert.False(await Buy(30301, 0));
            Assert.False(await Buy(30301, 100));
            Assert.False(await Buy(30401, 2));
            Assert.True(await Buy(30401));
            Assert.Equal(3000u, Get(1, 125));
            Assert.Equal(5u, OnlineItems.ChipLevel(new OnlineState(player, null), 101));
            Assert.Equal(1u, ShopService.GetBought(player, 30401));
            Assert.Equal(4000u, Get(7, 21125));
            OnlineLogin.Initialize(player);
            ShopService.RestockShop(player, 304, new NtfSyncPlayer());
            Assert.Equal(1u, ShopService.GetBought(player, 30401));
            Assert.False(await Buy(30401));
            await Supply(4, 1, 42, 2, 1);
            Assert.Equal(0u, ShopService.GetBought(player, 30402));
            Assert.False(await Buy(30402));
            Assert.Equal(3000u, Get(1, 125));
            Assert.True(await Buy(30301));
            Assert.Equal(4320u, Get(7, 21126));
            Assert.Equal(1u, ShopService.GetBought(player, 30301));
            Set(1, 119, 300);
            Set(1, 121, 300);
            Assert.False(await Buy(30201));
            Assert.False(await Buy(30110));
            Assert.Equal(300u, Get(1, 119));
            Assert.Equal(300u, Get(1, 121));
        });

    [Fact]
    public Task TwoEarnedPassesFundSevenShopChipsAndFourteenNonCombatClaims() =>
        WithDlcCatalog(async () =>
        {
            AddTemplate(4, 1, 40, 1);
            var tiers = Enumerable.Range(1, 15).ToArray();
            for (uint id = 1; id <= 2; id++)
            {
                Set(184, 11 + 2 * (id - 1), 15_000);
                await Awards("OnlineAssaultOpsBattlePass_LevelAward", new { nId = id, tbIdList = tiers }, 15);
            }
            Assert.Equal(14_000u, Get(1, 125));
            Assert.Equal(0u, Get(7, 21129));
            uint[] sku = [30401, 30407, 30408, 30409, 30410, 30411, 30412];
            for (var i = 0; i < sku.Length; i++)
            {
                var purchase = new NtfSyncPlayer();
                var (reward, error) = await ShopService.BuyAsync(player, purchase, GameData.ShopGoodsData[sku[i]], 1);
                Assert.Null(error);
                Assert.NotNull(reward);
                Assert.Equal(1u, ShopService.GetBought(player, sku[i]));
                Assert.Equal(14_000u - 2000u * ((uint)i + 1), Get(1, 125));
                uint chip = i == 0 ? 101u : (uint)i + 103;
                var request = new { nOnlineId = 106, nFormationId = 1, nPos = i + 4, nChipId = chip };
                Assert.Equal(chip, (await Send("OnlineAssaultOps_Equip", request)).Number("nChipId"));
                Assert.Equal(((uint)i + 1) * 2, Get(7, 21120));
            }
            Assert.Equal(200u, Get(1, 5));
            Assert.Equal(20_000u, Get(7, 21129));
            Assert.Equal(14u, Get(7, 21113));
            var tasks = new { nOnlineId = 106, tbIdList = Enumerable.Range(21101, 35).ToArray() };
            await Awards("OnlineAssaultOps_QuestAward", tasks, 14);
            Assert.Equal(395u, Get(1, 5));
            OnlineLogin.Initialize(player);
            await Awards("OnlineAssaultOps_QuestAward", tasks, 0);
            Assert.Equal(395u, Get(1, 5));
            Assert.Equal(0u, Get(1, 125));
            Assert.Equal(14u, Get(7, 21113));
            foreach (var id in new uint[] { 21101, 21102, 21104, 21109, 21110, 21121, 21122, 21130, 21133 })
                Assert.Equal(0u, Get(7, id));
        });
}
