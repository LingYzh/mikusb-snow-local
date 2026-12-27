using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.Shop;
using MikuSB.Proto;
using MikuSB.Util;
using Newtonsoft.Json;
using Xunit;

namespace MikuSB.GameServer.Tests.Activity;

[Collection("Offline progress")]
public sealed class ShopDeliveryTests(OfflineProgressData data)
{
    private readonly MikuSB.GameServer.Game.Player.PlayerInstance player = data.NewPlayer();

    private static void Box(uint detail, uint level, uint index, params uint[][] items)
    {
        JsonConvert.DeserializeObject<OtherItemExcel>($$"""
            {"Genre":4,"Detail":{{detail}},"Particular":1,"Level":{{level}},"LuaType":"itembox","UseMode":1,"Param1":{{index}}}
            """)!.Loaded();
        foreach (var row in items) new ItemBoxExcel { Index = index, ObtainType = "Fix", GDPLN = row }.Loaded();
    }

    [Fact]
    public async Task Auto_box_rejects_insufficient_stack_room_without_partial_delivery()
    {
        var original = GameData.ItemBoxes[4];
        try
        {
            GameData.ItemBoxes[4] = [];
            foreach (var (detail, level) in new (uint, uint)[] { (9, 3), (1, 4), (2, 4), (9, 2), (5, 1) })
                new SuppliesExcel { Genre = 5, Detail = detail, Particular = 1, Level = level }.Loaded();
            Box(5, 3, 4, [5, 9, 1, 3, 1], [5, 1, 1, 4, 10], [5, 2, 1, 4, 10],
                [5, 9, 1, 2, 40], [4, 3, 1, 1, 95000], [5, 5, 1, 1, 30]);
            await RewardGrant.GrantAsync(player, new(), [5, 9, 1, 2, 99960]);
            var sync = new NtfSyncPlayer();
            Assert.False(await ShopDelivery.GrantAsync(player, sync, [[4, 5, 1, 3, 1]]));
            Assert.Equal(99960u, Assert.Single(player.InventoryManager.InventoryData.Items.Values).ItemCount);
            Assert.Empty(sync.Items);
            Assert.Empty(sync.Custom);
            Assert.Empty(player.Data.Attrs);
        }
        finally { GameData.ItemBoxes[4] = original; }
    }

    [Fact]
    public async Task Shopping_cart_aggregates_capacity_and_grants_all_valid_rows()
    {
        Box(60002, 1, 60002, [5, 26, 1, 4, 20]);
        await RewardGrant.GrantAsync(player, new(), [5, 26, 1, 4, 99960]);
        var sync = new NtfSyncPlayer();
        Assert.False(await ShopDelivery.GrantAsync(player, sync,
            [[4, 60002, 1, 1, 1], [5, 26, 1, 4, 20]]));
        Assert.Equal(99960u, Assert.Single(player.InventoryManager.InventoryData.Items.Values).ItemCount);
        Assert.Empty(sync.Items);
        Assert.True(await ShopDelivery.GrantAsync(player, sync,
            [[4, 60002, 1, 1, 1], [5, 26, 1, 4, 19]]));
        Assert.Equal(99999u, Assert.Single(player.InventoryManager.InventoryData.Items.Values).ItemCount);
    }

    [Fact]
    public async Task PartAcceptsItsParentInsideAnotherCartBoxButNeverAloneOrTwice()
    {
        var previous = ConfigManager.Config.Path.ResourcePath;
        var root = Directory.CreateDirectory(Path.Combine(previous, "mall-parts"));
        var folder = root.CreateSubdirectory("item/templates");
        var skin = new CardSkinExcel { Genre = 7, Detail = 21, Particular = 1, Level = 2, Icon = 910001 };
        var part = new CardSkinPartsExcel { Genre = 20, Detail = 1, Particular = 3, Level = 1, Icon = 910002 };
        File.WriteAllText(Path.Combine(folder.FullName, "card_skin.json"),
            """[{"Genre":7,"Detail":21,"Particular":1,"Level":2}]""");
        File.WriteAllText(Path.Combine(folder.FullName, "card_skin_parts.json"),
            """[{"Genre":20,"Detail":1,"Particular":3,"Level":1,"Icon":910002,"CardSkinID":[7,21,1,2]}]""");
        skin.Loaded();
        part.Loaded();
        Box(60003, 1, 60003, [7, 21, 1, 2, 1]);
        try
        {
            ConfigManager.Config.Path.ResourcePath = root.FullName;
            uint[] accessory = [20, 1, 3, 1, 1];
            Assert.False(await ShopDelivery.GrantAsync(player, new(), [accessory]));
            Assert.True(await ShopDelivery.GrantAsync(player, new(), [accessory, [4, 60003, 1, 1, 1]]));
            Assert.Single(player.InventoryManager.InventoryData.Skins);
            Assert.Single(player.InventoryManager.InventoryData.Items);
            Assert.False(await ShopDelivery.GrantAsync(player, new(), [accessory]));
        }
        finally
        {
            ConfigManager.Config.Path.ResourcePath = previous;
            GameData.CardSkinData.Remove(skin.Icon);
            GameData.CardSkinPartsData.Remove(part.Icon);
        }
    }

    [Fact]
    public async Task Daily_auto_box_and_manual_token_keep_their_existing_behavior()
    {
        var sync = new NtfSyncPlayer();
        Assert.True(await ShopDelivery.GrantAsync(player, sync, [[4, 4, 1, 1, 1], [4, 2, 2, 1, 2]]));
        var bag = player.InventoryManager.InventoryData.Items.Values;
        Assert.Contains(bag, item => item.TemplateId == GameResourceTemplateId.FromGdpl(4, 2, 1, 6) && item.ItemCount == 1);
        Assert.Contains(bag, item => item.TemplateId == GameResourceTemplateId.FromGdpl(4, 2, 2, 1) && item.ItemCount == 2);
    }

    [Fact]
    public async Task Four_expression_box_does_not_charge_or_grant_a_partial_set()
    {
        var folder = Path.Combine(OfflineActivityState.ResourceRoot, "item", "templates");
        Directory.CreateDirectory(folder);
        var rows = Enumerable.Range(2, 4).Select(i => new { Genre = 14, Detail = 1, Particular = i, Level = 1 }).ToArray();
        File.WriteAllText(Path.Combine(folder, "profile.json"), JsonConvert.SerializeObject(rows));
        foreach (var row in rows)
            new ProfileExcel
            {
                Genre = 14,
                Detail = 1,
                Particular = (uint)row.Particular,
                Level = 1,
                I18n = "shop_delivery_expression_" + row.Particular
            }.Loaded();
        Box(7, 1, 1001, [14, 1, 2, 1, 1], [14, 1, 3, 1, 1], [14, 1, 4, 1, 1], [14, 1, 5, 1, 1]);
        await RewardGrant.GrantAsync(player, new(), [14, 1, 3, 1, 1]);
        await RewardGrant.GrantAsync(player, new(), [5, 28, 1, 1, 20]);
        var goods = JsonConvert.DeserializeObject<ShopGoodsExcel>("""
            {"ShopId":53,"GoodsId":5002,"GDPLN":[4,7,1,1,1],"Price1":[5,28,1,1,20],"LimitNum":1}
            """)!;
        goods.AfterAllDone();
        var sync = new NtfSyncPlayer();
        Assert.Null((await ShopService.BuyAsync(player, sync, goods, 1)).Reward);
        Assert.Equal(2, player.InventoryManager.InventoryData.Items.Count);
        Assert.Equal(20u, player.InventoryManager.GetNormalItemByTemplateId(GameResourceTemplateId.FromGdpl(5, 28, 1, 1))!.ItemCount);
        Assert.Equal(0u, ShopService.GetBought(player, 5002));
        Assert.Empty(sync.Items);
        Assert.Empty(sync.Custom);
        var existing = player.InventoryManager.GetNormalItemByTemplateId(GameResourceTemplateId.FromGdpl(14, 1, 3, 1))!;
        player.InventoryManager.InventoryData.Items.Remove(existing.UniqueId);
        Assert.NotNull((await ShopService.BuyAsync(player, sync, goods, 1)).Reward);
        Assert.Equal(4, player.InventoryManager.InventoryData.Items.Count);
        Assert.Equal(1u, ShopService.GetBought(player, 5002));
    }
}
