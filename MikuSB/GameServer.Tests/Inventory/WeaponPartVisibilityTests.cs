using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database.Inventory;
using MikuSB.Database.Player;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Lineup;
using MikuSB.GameServer.Game.Weapon;
using MikuSB.GameServer.Tests.Activity;
using MikuSB.Proto;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace MikuSB.GameServer.Tests.Inventory;

[Collection("Offline progress")]
public sealed class WeaponPartVisibilityTests(OfflineProgressData fixture)
{
    private const ItemTypeEnum Part = ItemTypeEnum.TYPE_WEAPON_PART;
    private static ulong Id(uint number, uint level = 1) => GameResourceTemplateId.FromGdpl(6, 2, number, level);
    private static WeaponPartsExcel Row(uint number, uint level = 1, int? close = null) =>
        new() { Genre = 6, Detail = 2, Particular = number, Level = level, Close = close };

    [Theory]
    [InlineData("1", true)]
    [InlineData("\"1\"", true)]
    [InlineData("0", false)]
    [InlineData("null", false)]
    [InlineData("\"\"", false)]
    public void Reads_the_client_close_column(string value, bool disabled)
    {
        var row = JsonConvert.DeserializeObject<WeaponPartsExcel>(
            "{\"Genre\":6,\"Detail\":2,\"Particular\":1,\"Level\":1,\"Close\":" + value + "}")!;
        var catalog = new WeaponPartCatalog();
        catalog.Rebuild([row], []);
        Assert.Equal(disabled, catalog.IsDisabled(Id(1)));
        Assert.Equal(!disabled, catalog.CanGrant(Id(1)));
        Assert.False(catalog.CanGrant(Id(999)));
        Assert.False(catalog.IsDisabled(Id(999)));
    }

    [Fact]
    public void Closed_weapon_awards_and_shared_level_keys_are_resolved_after_both_tables_load()
    {
        var catalog = new WeaponPartCatalog();
        var weapon = new WeaponExcel { CloseRaw = 1, WeaponPartsAwardRaw = new JArray(6, 2, 3, 1) };
        catalog.Rebuild([Row(1, close: 1), Row(1, 2), Row(3)], [weapon]);
        Assert.False(catalog.CanGrant(Id(3)));
        Assert.True(catalog.IsDisabled(Id(3)));
        Assert.True(catalog.IsDisabledAttribute(23));
        Assert.False(catalog.IsDisabledAttribute(21));
        Assert.True(catalog.CanGrant(Id(1, 2)));
        weapon.CloseRaw = 0;
        catalog.Rebuild([Row(3)], [weapon]);
        Assert.True(catalog.CanGrant(Id(3)));
        Assert.False(catalog.IsDisabledAttribute(23));
    }

    [Fact]
    public async Task Equipment_grants_ignore_closed_weapons_and_support_cards_before_allocating_an_id()
    {
        var manager = fixture.NewPlayer().InventoryManager;
        var cursor = manager.InventoryData.NextUniqueUid;
        var weapon = new WeaponExcel { Genre=2, Detail=62000, Particular=1, Level=1, CloseRaw=1 };
        var card = new SupportCardExcel { Genre=3, Detail=62000, Particular=1, Level=1, CloseRaw="1" };
        GameData.WeaponData.Add(62000, weapon);
        GameData.SupportCardData.Add(card);
        try
        {
            Assert.Null(await manager.AddWeaponItem(ItemTypeEnum.TYPE_WEAPON, 62000, 1, sendPacket:false));
            Assert.Null(await manager.AddSupportCardItem(62000, 1, sendPacket:false));
            Assert.Equal(cursor, manager.InventoryData.NextUniqueUid);
            Assert.Empty(manager.InventoryData.Weapons);
            Assert.Empty(manager.InventoryData.SupportCards);
        }
        finally
        {
            GameData.WeaponData.Remove(62000);
            GameData.SupportCardData.Remove(card);
        }
    }

    [Fact]
    public async Task New_grants_and_existing_login_reconnect_and_refresh_keep_saved_parts_intact()
    {
        var player = fixture.NewPlayer();
        player.LineupManager = new LineupManager(player);
        var manager = player.InventoryManager;
        var bag = manager.InventoryData;
        var catalog = GameData.WeaponParts;
        try
        {
            catalog.Rebuild([Row(1, close: 1), Row(2), Row(3)],
                [new WeaponExcel { CloseRaw = 1, WeaponPartsAwardRaw = new JArray(6, 2, 3, 1) }]);
            var next = bag.NextUniqueUid;
            foreach (var id in new uint[] { 1, 3, 999 })
                Assert.Null(await manager.AddWeaponPartItem(Part, 2, id, 1, false));
            Assert.Equal(next, bag.NextUniqueUid);
            var valid = await manager.AddWeaponPartItem(Part, 2, 2, 1, false);
            Assert.NotNull(valid);
            Assert.Null(await manager.AddWeaponPartItem(Part, 2, 2, 1, false));
            Assert.False(WeaponPartUnlockService.RecordOwned(player, Id(1), null));
            Assert.True(WeaponPartUnlockService.RecordOwned(player, Id(2), null));
            player.Data.Attrs.Add(new PlayerAttr { Gid = 112, Sid = 21, Val = 33 });
            player.Data.Attrs.Add(new PlayerAttr { Gid = 111, Sid = 21, Val = 1 });
            // Old saves can have the disabled part in a slot. An unrelated item must survive.
            bag.Items[41] = new BaseGameItemInfo { UniqueId = 41, ItemType = Part, ItemCount = 1, TemplateId = Id(1) };
            bag.Items[42] = new BaseGameItemInfo { UniqueId = 42, ItemType = Part, ItemCount = 1, TemplateId = Id(3) };
            bag.Items[43] = new BaseGameItemInfo { UniqueId = 43, ItemCount = 12, TemplateId = GameResourceTemplateId.FromGdpl(5, 2, 1, 1) };
            var gun = new GameWeaponInfo { UniqueId = 44, ItemCount = 1, TemplateId = GameResourceTemplateId.FromGdpl(2, 1, 1, 1) };
            gun.PartSlots[1] = 41;
            gun.PartSlots[2] = valid.UniqueId;
            bag.Weapons[44] = gun;
            var before = JsonConvert.SerializeObject(bag);
            foreach (var includeCards in new[] { true, false })
            {
                var snapshot = player.ToPlayerProto(includeCards);
                Check(snapshot.Items);
                Assert.False(snapshot.Attrs.ContainsKey(player.ToPackedAttrKey(112, 21)));
                Assert.False(snapshot.Attrs.ContainsKey(player.ToShiftedAttrKey(112, 21)));
                Assert.Equal(33u, snapshot.Attrs[player.ToShiftedAttrKey(112, 22)]);
                Assert.Equal(1u, snapshot.Attrs[player.ToShiftedAttrKey(111, 21)]);
            }
            var refresh = new NtfSyncPlayer();
            bag.AddVisibleItems(refresh.Items);
            Check(refresh.Items);
            Assert.Equal(before, JsonConvert.SerializeObject(bag));
            Assert.Contains(player.Data.Attrs, a => a.Gid == 112 && a.Sid == 21 && a.Val == 33);
            Assert.False(InventoryFlags.Update(player, refresh, 41, ItemFlagEnum.FLAG_READED, false));

            void Check(IList<Item> items)
            {
                Assert.DoesNotContain(items, item => item.Id is 41 or 42);
                Assert.Contains(items, item => item.Id == valid.UniqueId);
                Assert.Contains(items, item => item.Id == 43 && item.Count == 12);
                var weapon = Assert.Single(items, item => item.Id == 44);
                Assert.False(weapon.Slots.ContainsKey(1));
                Assert.Equal((ulong)valid.UniqueId, weapon.Slots[2]);
            }
        }
        finally
        {
            catalog.Rebuild(GameData.WeaponPartsData.Values, GameData.WeaponData.Values);
        }
    }
}
