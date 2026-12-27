using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database;
using MikuSB.Database.Inventory;
using MikuSB.Database.Player;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Game.Weapon;
using MikuSB.GameServer.Server.CallGS.Handlers.SupporterCard;
using MikuSB.GameServer.Tests.Activity;
using SqlSugar;
using Xunit;

namespace MikuSB.GameServer.Tests.Inventory;

[Collection("Offline progress")]
public sealed class EquipmentUpgradeTests : IDisposable
{
    private const int TestId = 63017;
    private readonly PlayerInstance player;
    private readonly WeaponExcel weapon = new()
    {
        Genre = 2, Detail = 1, Particular = TestId, Level = 1, BreakLimitID = TestId, I18n = "test.63017"
    };
    private readonly SupportCardExcel support = new()
    {
        Genre = 3, Detail = 1, Particular = TestId, Level = 1, RecycleID = TestId, ProvideExp = 8, ConsumeGold = 5
    };
    private readonly UpgradeExpExcel? oldFirst = GameData.UpgradeExpData.GetValueOrDefault(1);
    private readonly UpgradeExpExcel? oldSecond = GameData.UpgradeExpData.GetValueOrDefault(2);
    private InventoryData Bag => player.InventoryManager.InventoryData;
    private uint Silver
    {
        get => RewardGrant.GetOrCreateAttr(player, 1, 7).Val;
        set => RewardGrant.GetOrCreateAttr(player, 1, 7).Val = value;
    }

    public EquipmentUpgradeTests(OfflineProgressData fixture)
    {
        player = fixture.NewPlayer();
        weapon.Loaded();
        support.Loaded();
        new RecycleExcel { ID = TestId, RecycleRatio = 1 }.Loaded();
        new BreakLevelLimitExcel { ID = TestId, Break0 = 2 }.Loaded();
        new UpgradeExpExcel { Lv = 1, WeaponNeedExpRaw = 70, SusNeedExpRaw = 70 }.Loaded();
        new UpgradeExpExcel { Lv = 2, WeaponNeedExpRaw = 90, SusNeedExpRaw = 90 }.Loaded();
    }

    private BaseGameItemInfo Materials(uint detail)
    {
        var key = GameResourceTemplateId.FromGdpl(5, detail, TestId, 1);
        GameData.SuppliesData.Add(key, new SuppliesExcel
        {
            Genre = 5, Detail = detail, Particular = TestId, Level = 1, ProvideExpRaw = 40, ConsumeGoldRaw = 7
        });
        return Bag.Items[101] = new BaseGameItemInfo
        {
            UniqueId = 101, TemplateId = key, ItemType = ItemTypeEnum.TYPE_SUPPLIES, ItemCount = 2
        };
    }

    [Fact]
    public async Task Weapon_preview_rejects_overdraw_and_underfunding_before_committing_level_or_materials()
    {
        var target = Bag.Weapons[100] = new GameWeaponInfo
        {
            UniqueId = 100, ItemCount = 1, ItemType = ItemTypeEnum.TYPE_WEAPON,
            TemplateId = GameResourceTemplateId.FromGdpl(2, 1, TestId, 1), Level = 1
        };
        var materials = Materials(2);
        var costs = JsonNode.Parse("[[101,1],[101,1]]");
        Silver = 13;
        Assert.NotNull(WeaponUpgradePlan.Start(player, 100)!.Upgrade(JsonNode.Parse("[[101,1],[101,2]]")));
        var poor = WeaponUpgradePlan.Start(player, 100)!;
        Assert.Null(poor.Upgrade(costs));
        Assert.Null(await poor.Commit());
        Assert.Equal((1u, 0u, 2u, 13u), (target.Level, target.Exp, materials.ItemCount, Silver));

        Silver = 14;
        var ready = WeaponUpgradePlan.Start(player, 100)!;
        Assert.Null(ready.Upgrade(costs));
        Assert.NotNull(await ready.Commit());
        Assert.Equal((2u, 0u, 0u), (target.Level, target.Exp, Silver));
        Assert.False(Bag.Items.ContainsKey(101));
        Assert.NotNull(WeaponUpgradePlan.Start(player, 100)!.Upgrade(costs));
    }

    [Theory]
    [InlineData("inventory_data")]
    [InlineData("Player")]
    public void Support_materials_preserve_past_levels_exp_and_exact_price_and_reject_locked_cards(string refused)
    {
        var target = Bag.SupportCards[100] = new GameSupportCardInfo
        {
            UniqueId = 100, TemplateId = support.TemplateId, ItemType = ItemTypeEnum.TYPE_SUPPORT,
            ItemCount = 1, Level = 1, Exp = 3
        };
        var donor = Bag.SupportCards[102] = new GameSupportCardInfo
        {
            UniqueId = 102, TemplateId = support.TemplateId, ItemType = ItemTypeEnum.TYPE_SUPPORT,
            ItemCount = 1, Level = 2, Exp = 10, Flag = ItemFlagEnum.FLAG_LOCK
        };
        var materials = Materials(3);
        var command = JsonNode.Parse("""{"Id":100,"tbMaterials":[{"Id":101,"Num":1},{"Id":102,"Num":1}]}""");
        var action = new SupporterCard_Upgrade();
        bool Upgrade() => action.Apply(player, "SupporterCard_Upgrade", command).Payload["sErr"] == null;
        Silver = 12;
        Assert.False(Upgrade());
        donor.Flag = 0;
        Silver = 11;
        Assert.False(Upgrade());
        Assert.Equal((1u, 3u, 2u, 11u), (target.Level, target.Exp, materials.ItemCount, Silver));
        Assert.True(Bag.SupportCards.ContainsKey(102));
        Silver = 12;
        var previous = DatabaseHelper.sqlSugarScope;
        using var db = new SqlSugarScope(new ConnectionConfig
        {
            ConnectionString = "Data Source=:memory:;Pooling=False;", DbType = DbType.Sqlite, IsAutoCloseConnection = false,
            ConfigureExternalServices = new ConfigureExternalServices { SerializeService = new CustomSerializeService() }
        });
        db.CodeFirst.InitTables<PlayerGameData, InventoryData>();
        db.Insertable(player.Data).ExecuteCommand();
        db.Insertable(Bag).ExecuteCommand();
        DatabaseHelper.sqlSugarScope = db;
        try
        {
            var attrs = player.Data.Attrs.Select(a => (a.Gid, a.Sid, a.Val)).ToArray();
            db.Ado.ExecuteCommand($"CREATE TRIGGER refuse BEFORE UPDATE ON {refused} BEGIN SELECT RAISE(IGNORE); END;");
            var failed = action.Apply(player, "SupporterCard_Upgrade", command);
            Assert.NotNull(failed.Payload["sErr"]);
            Assert.Null(failed.Sync);
            Assert.Equal((1u, 3u, 2u, 12u), (target.Level, target.Exp, materials.ItemCount, Silver));
            Assert.Same(donor, Bag.SupportCards[102]);
            Assert.Equal(1u, donor.ItemCount);
            Assert.Equal(attrs, player.Data.Attrs.Select(a => (a.Gid, a.Sid, a.Val)));
            Assert.Equal(attrs, db.Queryable<PlayerGameData>().Single().Attrs.Select(a => (a.Gid, a.Sid, a.Val)));
            var disk = db.Queryable<InventoryData>().Single();
            Assert.Equal(2u, disk.Items[101].ItemCount);
            Assert.Equal(1u, disk.SupportCards[100].Level);
            Assert.Equal(1u, disk.SupportCards[102].ItemCount);
            db.Ado.ExecuteCommand("DROP TRIGGER refuse;");
            Assert.True(Upgrade());
            Assert.Equal((2u, 61u, 1u, 0u), (target.Level, target.Exp, materials.ItemCount, Silver));
            Assert.False(Bag.SupportCards.ContainsKey(102));
            Assert.False(Upgrade());
            Assert.Equal(1u, materials.ItemCount);
            Assert.False(db.Queryable<InventoryData>().Single().SupportCards.ContainsKey(102));
        }
        finally { DatabaseHelper.sqlSugarScope = previous; }
    }

    public void Dispose()
    {
        GameData.WeaponData.Remove(weapon.GetId());
        GameData.SupportCardData.Remove(support);
        GameData.BreakLevelLimitData.Remove(TestId);
        GameData.RecycleData.Remove(TestId);
        GameData.SuppliesData.Remove(GameResourceTemplateId.FromGdpl(5, 2, TestId, 1));
        GameData.SuppliesData.Remove(GameResourceTemplateId.FromGdpl(5, 3, TestId, 1));
        if (oldFirst == null) GameData.UpgradeExpData.Remove(1);
        else oldFirst.Loaded();
        if (oldSecond == null) GameData.UpgradeExpData.Remove(2);
        else oldSecond.Loaded();
    }
}
