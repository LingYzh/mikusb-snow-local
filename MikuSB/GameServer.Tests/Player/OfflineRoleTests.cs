using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database;
using MikuSB.Database.Player;
using MikuSB.Database.Character;
using MikuSB.Database.Inventory;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.GameServer.Server.CallGS.Handlers.Girl;
using MikuSB.GameServer.Server.CallGS.Handlers.Misc;
using MikuSB.GameServer.Tests.Activity;
using MikuSB.Proto;
using SqlSugar;
using Xunit;

namespace MikuSB.GameServer.Tests.Player;

[Collection("Offline progress")]
public sealed class OfflineRoleTests(OfflineProgressData fixture)
{
    private readonly PlayerInstance player = fixture.NewPlayer();

    [Fact]
    public async Task Currency_only_dlc_templates_use_the_exact_account_for_grants_and_costs()
    {
        var sync = new NtfSyncPlayer();
        uint Balance(uint id) => RewardGrant.GetOrCreateAttr(player, 1, 2 * id + 1).Val;
        RewardGrant.GetOrCreateAttr(player, 1, 3).Val = 100;
        await RewardGrant.GrantAsync(player, sync, [4, 1, 6, 2, 7]);
        await RewardGrant.GrantAsync(player, sync, [4, 1, 6, 3, 4]);
        Assert.Equal(7u, Balance(10));
        Assert.Equal(4u, Balance(11));
        Assert.True(RewardGrant.TryConsume(player, sync, [4, 1, 6, 3, 3]));
        Assert.False(RewardGrant.TryConsume(player, sync, [4, 1, 6, 3, 3]));
        Assert.Equal(1u, Balance(11));
        Assert.Equal(7u, Balance(10));
        await RewardGrant.GrantAsync(player, sync, [4, 1, 60000, 2, 10]);
        Assert.False(RewardGrant.TryConsume(player, sync, [4, 1, 60000, 2, 10]));
        Assert.Equal(0u, Balance(20) + Balance(21));
        Assert.Equal(100u, Balance(1));
        Assert.Empty(sync.Items);
    }

    private GameSkinInfo Skin(uint id, uint particular, uint level)
    {
        var skin = new GameSkinInfo
        {
            UniqueId = id, ItemType = ItemTypeEnum.TYPE_CARD_SKIN, ItemCount = 1,
            TemplateId = GameResourceTemplateId.FromGdpl((uint)ItemTypeEnum.TYPE_CARD_SKIN, 3, particular, level)
        };
        player.InventoryManager.InventoryData.Skins.Add(id, skin);
        return skin;
    }

    [Fact]
    public void Random_outfits_validate_the_whole_list_and_restore_the_first_outfit()
    {
        var first = Skin(101, 7, 1);
        var other = Skin(102, 7, 2);
        Skin(103, 1, 1);
        var card = new CharacterInfo { Guid = 80, TemplateId = GameResourceTemplateId.FromGdpl(1, 3, 7, 1), SkinId = 101 };
        player.CharacterManager.CharacterData.Characters.Add(card);
        var handler = new GirlSkin_Change();
        JsonNode Change(int[] ids, int[] skins) => handler.Apply(player, "GirlSkin_RandomChange",
            JsonSerializer.SerializeToNode(new { tbCardId = ids, tbId = skins })).Payload;

        Assert.NotNull(Change([80, 80], [102, 101])["sErr"]);
        Assert.NotNull(Change([80, 81], [102, 103])["sErr"]);
        Assert.NotNull(Change([80], [103])["sErr"]);
        Assert.Equal(101u, card.SkinId);
        var previous = DatabaseHelper.sqlSugarScope;
        using var db = new SqlSugarScope(new ConnectionConfig
        {
            ConnectionString = "Data Source=:memory:;Pooling=False;",
            DbType = DbType.Sqlite,
            IsAutoCloseConnection = false,
            ConfigureExternalServices = new ConfigureExternalServices { SerializeService = new CustomSerializeService() }
        });
        db.CodeFirst.InitTables<PlayerGameData, InventoryData, CharacterData>();
        db.Insertable(player.Data).ExecuteCommand();
        db.Insertable(player.InventoryManager.InventoryData).ExecuteCommand();
        DatabaseHelper.sqlSugarScope = db;
        try
        {
            // Missing final row must undo both earlier writes and all in-memory changes.
            Assert.NotNull(Change([80], [102])["sErr"]);
            Assert.Equal(101u, card.SkinId);
            Assert.False(other.Flag.HasFlag(ItemFlagEnum.FLAG_USE));
            Assert.DoesNotContain(db.Queryable<PlayerGameData>().Single().StrAttrs, a => a.Gid == 58 && a.Sid == 2);
            Assert.False(db.Queryable<InventoryData>().Single().Skins[102].Flag.HasFlag(ItemFlagEnum.FLAG_USE));

            db.Insertable(player.CharacterManager.CharacterData).ExecuteCommand();
            Assert.Null(Change([80], [102])["sErr"]);
            Assert.Null(Change([80], [102])["sErr"]);
            Assert.True(other.Flag.HasFlag(ItemFlagEnum.FLAG_USE));
            Assert.False(first.Flag.HasFlag(ItemFlagEnum.FLAG_USE));
            Assert.Equal(102u, db.Queryable<CharacterData>().Single().Characters.Single().SkinId);
            var reset = handler.Apply(player, "GirlSkin_ResetRandomChange", null);
            Assert.Null(reset.Payload["sErr"]);
            Assert.Equal(101u, card.SkinId);
            Assert.True(first.Flag.HasFlag(ItemFlagEnum.FLAG_USE));
            Assert.False(other.Flag.HasFlag(ItemFlagEnum.FLAG_USE));
            other.Expiration = 1;
            Assert.NotNull(Change([80], [102])["sErr"]);
            Assert.Equal(101u, card.SkinId);
            Assert.Equal(101u, db.Queryable<CharacterData>().Single().Characters.Single().SkinId);
        }
        finally { DatabaseHelper.sqlSugarScope = previous; }
    }

    [Fact]
    public void Showcase_lists_replace_old_entries_without_clearing_the_other_page()
    {
        Skin(51, 1, 1);
        Skin(52, 1, 2);
        var list = new RandomShowGirlLists();
        uint Value(uint group, uint sid) => player.Data.Attrs.Single(a => a.Gid == group && a.Sid == sid).Val;
        JsonNode Set(string body) => list.Apply(player, "RandomShowGirl_Set", JsonNode.Parse(body)).Payload;
        Assert.Null(Set("""{"tbItemId":[51,52],"tbForm":[0,1]}""")["sErr"]);
        Assert.NotNull(Set("""{"tbItemId":[51],"tbForm":[-1]}""")["sErr"]);
        Assert.NotNull(Set("""{"tbItemId":[999],"tbForm":[0]}""")["sErr"]);
        Assert.Equal(52u, Value(139,1));
        Assert.Equal(1u, Value(188,1));
        Assert.Null(list.Apply(player, "RandomShowGirl_SetGirlSkinInLevel", JsonNode.Parse("[52]")).Payload["sErr"]);
        Assert.Null(Set("""{"tbItemId":[52],"tbForm":[1]}""")["sErr"]);
        Assert.Equal(0u, Value(139,1));
        Assert.Equal(0u, Value(188,1));
        Assert.Equal(52u, Value(139,600));
        Assert.Null(Set("""{"tbItemId":{},"tbForm":{}}""")["sErr"]);
        Assert.Equal(0u, Value(139,0));
        Assert.Equal(52u, Value(139,600));
    }

    [Fact]
    public void Neural_nodes_use_branch_order_requirements_and_refund_only_bound_credit()
    {
        var card = new CharacterInfo { Level = 19, Spines = [0, 0, 0, 0x2000] };
        var memory = new SpineStrData { Tbn = [1, 0], Tbr = [7] };
        var operation = new SpineProgression(card, new SpineExcel { Id = 20, Node1Req = 9971 }, memory);
        var items = player.InventoryManager.InventoryData.Items;
        var supply = new BaseGameItemInfo { UniqueId = 12, ItemType = ItemTypeEnum.TYPE_SUPPLIES,
            TemplateId = GameResourceTemplateId.FromGdpl(5, 9, 1, 2), ItemCount = 6 };
        items.Add(12, supply);
        var sync = new NtfSyncPlayer();
        Assert.NotNull(operation.Unlock(player, sync, 4, [2]));
        Assert.NotNull(operation.Unlock(player, sync, 4, [1,2]));
        Assert.Equal(6u, supply.ItemCount);
        Assert.Equal(1, memory.Tbn[0]);
        card.Level = 20;
        supply.Expiration = 1;
        Assert.NotNull(operation.Unlock(player, sync, 4, [1,2]));
        supply.Expiration = 0;
        Assert.Null(operation.Unlock(player, sync, 4, [1,2]));
        Assert.Equal(4, memory.Ns);
        Assert.Equal(0x2003u, card.Spines[3]);
        Assert.Empty(items);
        Assert.NotNull(operation.Unlock(player, sync, 2, [1]));
        Assert.True(operation.TryReset(out var returned));
        Assert.Equal(new uint[] { 5,9,2,2,7 }, Assert.Single(returned));
        Assert.Equal(7, memory.Tbn[0]);
        Assert.Equal(7, Assert.Single(memory.Tbr));
        Assert.Equal(0x2000u, card.Spines[3]);
        Assert.False(operation.TryReset(out _));
        Assert.Null(operation.Unlock(player, sync, 1, [1,2]));
        Assert.Equal(0, memory.Tbn[0]);
        Assert.Empty(items);
    }

    [Fact]
    public void Hidden_birthdays_are_only_visible_to_the_owner_and_trials_do_not_inflate_collections()
    {
        player.CharacterManager.CharacterData.Characters.AddRange([new(), new() { Expiration = 1 }]);
        Skin(51, 1, 1);
        Skin(52, 1, 2).Expiration = 1;
        RewardGrant.GetOrCreateAttr(player, BirthdayPolicy.StorageGroupId, BirthdayPolicy.StorageSid).Val = 229;
        RewardGrant.GetOrCreateAttr(player, BirthdayPolicy.StorageGroupId, ProfileAttributes.BirthdayVisibilitySid).Val = 2;
        var own = ProfileAttributes.Build(player);
        var other = ProfileAttributes.Build(player, true);
        Assert.Equal(1u, own[0]);
        Assert.Equal(1u, own[18]);
        Assert.Equal(new uint[] {2,29,2}, own[21..24]);
        Assert.Equal(new uint[] {0,0,2}, other[21..24]);
    }

    [Fact]
    public void The_charge_display_switch_never_grants_a_payment_receipt()
    {
        var flag = RewardGrant.GetOrCreateAttr(player, 0, 19);
        flag.Val = 0x23456789;
        var handler = new ChargeDisplay();
        Assert.Null(handler.Apply(player, "PlayerCharge_Switch", JsonNode.Parse("1")).Payload["sErr"]);
        Assert.Equal(0xa3456789u, flag.Val);
        Assert.NotNull(handler.Apply(player, "PlayerCharge_Switch", JsonNode.Parse("2")).Payload["sErr"]);
        Assert.NotNull(handler.Apply(player, "PlayerCharge_GetAward", new JsonObject()).Payload["sErr"]);
        Assert.Equal(0xa3456789u, flag.Val);
        Assert.Null(handler.Apply(player, "PlayerCharge_Switch", JsonNode.Parse("0")).Payload["sErr"]);
        Assert.Equal(0x23456789u, flag.Val);
        Assert.Empty(player.InventoryManager.InventoryData.Items);
    }

    [Fact]
    public void Private_progress_survives_roundtrip_and_corrupt_receipts_do_not_become_empty_claims()
    {
        OfflineState.Write(player, 999, new Dictionary<string,uint> { ["reward"] = 1 });
        Assert.Equal(1u, OfflineState.Read<Dictionary<string,uint>>(player, 999)["reward"]);
        player.SetStrAttr(OfflineState.ServerGroup, 999, "{");
        Assert.Throws<JsonException>(() => OfflineState.Read<Dictionary<string,uint>>(player, 999));
        OfflineState.Clear(player, 999);
        Assert.Empty(OfflineState.Read<Dictionary<string,uint>>(player, 999));
        Assert.True(InventoryFlags.Protected(new GameSupportCardInfo { Expiration = 1 }));
        Assert.True(InventoryFlags.Protected(new GameWeaponInfo { Expiration = 1 }));
        Assert.True(InventoryExpiry.Expired(new BaseGameItemInfo { Expiration = 10 }, 10));
        Assert.False(InventoryExpiry.Expired(new BaseGameItemInfo { Expiration = 0 }, long.MaxValue));
    }

    [Fact]
    public void Timers_use_the_current_sign_day_and_fixed_zone_reference_dates()
    {
        Assert.Equal(0u, PlayTime.Current("[]", 22));
        Assert.Equal(0u, PlayTime.Current("[60,21]", 22));
        Assert.Equal(60u, PlayTime.Current("[60,22]", 22));
        Assert.Equal(86400u, PlayTime.Current("[4294967295,22]", 22));
        var (winter, second) = ZoneTime_ReqTime.Anchors(TimeZoneInfo.Utc);
        Assert.Equal(1735660800L, winter);
        Assert.Equal(1748707200L, second);
    }

    [Theory]
    [InlineData("Activity_GetRoleFestivalLevelReward", "SetRoleFestivalMessageFocusClose")]
    [InlineData("GirlSpine_UnlockNodeOneKey", "GirlSpine_ChildUnLock")]
    [InlineData("ShopLogic_ConvertGirlPieces", "Item_ConvertGirlPieces")]
    [InlineData("ShopLogic_BuyGoods", "IBLogic_ChangeLimit")]
    [InlineData("ShopLogic_BuyItem", "IBLogic_ChangeLimit")]
    [InlineData("ShopLogic_ExchangeGoods", "IBLogic_ChangeLimit")]
    [InlineData("ShopLogic_Buy", "IBLogic_ChangeLimit")]
    [InlineData("IBLogic_BuyGoods", "IBLogic_ChangeLimit")]
    [InlineData("ZoneTime_ReqTime", "ZoneTime_ChangeTime")]
    [InlineData("RandomShowGirl_Set", "")]
    [InlineData("Report_UserInform", "")]
    [InlineData("Missing", "")]
    public void Error_paths_respect_the_registered_client_callback(string api, string callback) =>
        Assert.Equal(callback, CallGSRouter.FailureCallback(api));

    [Theory]
    [InlineData(1001u, 1u, 2u)]
    [InlineData(1030u, 1u, 1u)]
    [InlineData(1031u, 2u, 2u)]
    [InlineData(2001u, 31u, 2u)]
    public void Collection_ids_follow_the_clients_one_based_thirty_entry_pages(uint id, uint sid, uint mask)
    {
        Assert.Equal((sid,mask), LocalCollection.Position(id));
        var sync = new NtfSyncPlayer();
        Assert.True(LocalCollection.Mark(player, sync, id));
        Assert.False(LocalCollection.Mark(player, sync, id));
        foreach (var page in new[] { sid, sid + 500 })
        {
            Assert.Equal(mask, sync.Custom[player.ToPackedAttrKey(103, page)]);
            Assert.Equal(mask, sync.Custom[player.ToShiftedAttrKey(103, page)]);
        }
    }
}
