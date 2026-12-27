using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.Shop;
using MikuSB.Proto;
using Newtonsoft.Json;
using Xunit;

namespace MikuSB.GameServer.Tests.Activity;

[Collection("Offline progress")]
public sealed class ShopRotationTests : IDisposable
{
    private const uint Store = 600;
    private const uint Goods = 2901;
    private const uint Permanent = 2902;
    private readonly PlayerInstance player;

    public ShopRotationTests(OfflineProgressData data)
    {
        player = data.NewPlayer();
        GameData.ShopGoodsByShop.Add(Store, [
            JsonConvert.DeserializeObject<ShopGoodsExcel>("""{"GoodsId":2901,"ShopId":600,"LimitType":2,"LimitNum":1}""")!,
            JsonConvert.DeserializeObject<ShopGoodsExcel>("""{"GoodsId":2902,"ShopId":600,"LimitType":5,"LimitNum":1}""")!
        ]);
    }

    public void Dispose()
    {
        GameData.ShopGoodsByShop.Remove(Store);
        GameData.ShopTabData.Remove(Store);
    }

    private void Configure(uint rule) => GameData.ShopTabData[Store] =
        JsonConvert.DeserializeObject<ShopTabExcel>($$"""
            {"ShopId":600,"MoneyType":2,"RefreshRule":{{rule}},"RefreshFee":[50,75],"RefreshLimits":2}
            """)!;

    private uint Gold
    {
        get => RewardGrant.GetOrCreateAttr(player, 1, 5).Val;
        set => RewardGrant.GetOrCreateAttr(player, 1, 5).Val = value;
    }
    private uint Shelf(string field) =>
        JsonNode.Parse(player.Data.StrAttrs.Single(a => a.Gid == 1 && a.Sid == Store).Val)![field]!.GetValue<uint>();
    private JsonObject Open(uint day, bool refresh = false) =>
        ShopService.BuildGoodsList(player, Store, new NtfSyncPlayer(), refresh, day);

    [Fact]
    public void RefreshChargesTheDisplayedStepAndReopeningNeverConsumesQuota()
    {
        Configure(1);
        Gold = 49;
        Open(500);
        ShopService.AddBought(player, new(), Goods, 1);
        ShopService.AddBought(player, new(), Permanent, 1);
        Assert.Equal("tip.gold_not_enough", Open(500, true)["sErr"]!.ToString());
        Assert.Equal(49u, Gold);
        Assert.Equal(1u, ShopService.GetBought(player, Goods));
        Assert.Equal(0u, Shelf("rollnum"));
        Gold = 140;
        Assert.Null(Open(500, true)["sErr"]);
        Assert.Equal(90u, Gold);
        Assert.Equal(0u, ShopService.GetBought(player, Goods));
        Assert.Equal(1u, ShopService.GetBought(player, Permanent));
        Open(500);
        Assert.Equal(1u, Shelf("refreshnum"));
        Assert.Null(Open(500, true)["sErr"]);
        Assert.Equal("tip.refresh_run_out", Open(500, true)["sErr"]!.ToString());
        Assert.Equal(15u, Gold);
        Assert.Equal(2u, Shelf("refreshnum"));
        Open(501);
        Assert.Equal(0u, Shelf("refreshnum"));
        Assert.Equal(3u, Shelf("rollnum"));
        Assert.Equal(15u, Gold);
    }

    [Theory]
    [InlineData(1, 29, 30)]
    [InlineData(2, 3, 4)]   // Sunday to Monday
    [InlineData(3, 30, 31)] // Jan 31 to Feb 1
    public void OnlyTheConfiguredBoundaryResetsPurchases(uint rule, uint previous, uint next)
    {
        Configure(rule);
        Open(previous - 1);
        ShopService.AddBought(player, new(), Goods, 1);
        ShopService.AddBought(player, new(), Permanent, 1);
        if (rule != 1) Open(previous);
        Assert.Equal(1u, ShopService.GetBought(player, Goods));
        Open(next);
        Assert.Equal(0u, ShopService.GetBought(player, Goods));
        Assert.Equal(1u, ShopService.GetBought(player, Permanent));
        ShopService.AddBought(player, new(), Goods, 1);
        Open(previous);
        Open(next);
        Assert.Equal(1u, ShopService.GetBought(player, Goods));
    }
}
