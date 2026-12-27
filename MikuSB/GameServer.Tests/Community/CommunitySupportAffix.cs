using System.Text.Json;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database;
using MikuSB.Database.Inventory;
using MikuSB.Database.Player;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Game.Support;
using MikuSB.GameServer.Server.CallGS.Handlers.SupporterCard;
using Newtonsoft.Json.Linq;
using Xunit;

namespace MikuSB.GameServer.Tests.Community;

public sealed partial class CommunityTests
{
    private sealed class RebuildData : IDisposable
    {
        internal const int Pool = 63101;
        internal readonly SupportCardExcel Template = new()
        {
            Genre = 3, Detail = 1, Particular = Pool, Level = 1, Color = 5, LevelLimitId = 1009,
            AffixPool = [Pool, Pool, Pool],
            AffixCostRaw = JArray.Parse("[5,5,1,1,1]"),
            InitialAffixCostRaw = JArray.Parse("[[5,5,1,1,2],[5,5,1,2,1]]"),
            FixedAffixCostRaw = JArray.Parse("[5,5,1,2,1]")
        };
        private readonly SupportFixedExcel? old = GameData.SupportFixedData.GetValueOrDefault(1);

        internal RebuildData()
        {
            Template.Loaded();
            new SupportAffixPoolExcel
            {
                Id = Pool, Weight1 = 1, AffixGroup1 = [Pool, Pool + 1, Pool + 2], Weight2 = 1, AffixGroup2 = [Pool + 3]
            }.Loaded();
            for (var i = Pool; i < Pool + 4; i++)
            {
                var definition = new SupportAffixExcel { Id = i };
                definition.ExtraData["Attack"] = JObject.Parse("""{"1":5000,"2":5000}""");
                definition.Loaded();
            }
            new SupportFixedExcel { Id = 1, Item = [5, 5, 1, 2, 1], Num = 12 }.Loaded();
        }

        internal GameSupportCardInfo Add(InventoryData bag)
        {
            bag.Items[101] = new BaseGameItemInfo
            {
                UniqueId = 101, TemplateId = GameResourceTemplateId.FromGdpl(5, 5, 1, 1),
                ItemType = ItemTypeEnum.TYPE_SUPPLIES, ItemCount = 4
            };
            bag.Items[102] = new BaseGameItemInfo
            {
                UniqueId = 102, TemplateId = GameResourceTemplateId.FromGdpl(5, 5, 1, 2),
                ItemType = ItemTypeEnum.TYPE_SUPPLIES, ItemCount = 5
            };
            return bag.SupportCards[100] = new GameSupportCardInfo
            {
                UniqueId = 100, ItemCount = 1, TemplateId = Template.TemplateId, ItemType = ItemTypeEnum.TYPE_SUPPORT,
                Level = 16, Flag = ItemFlagEnum.FLAG_LOCK, Affixs = [Pool, 1, Pool + 1, 1, 88, 1]
            };
        }

        public void Dispose()
        {
            GameData.SupportCardData.Remove(Template);
            GameData.SupportAffixPoolData.Remove(Pool);
            for (var i = Pool; i < Pool + 4; i++) GameData.SupportAffixData.Remove(i);
            if (old == null) GameData.SupportFixedData.Remove(1);
            else GameData.SupportFixedData[1] = old;
        }
    }

    [Fact]
    public async Task Pending_affixes_require_an_explicit_choice_and_only_ordinary_resets_increment_the_counter()
    {
        using var data = new RebuildData();
        var bag = owner.InventoryManager.InventoryData;
        var card = data.Add(bag);
        const uint fixedId = RebuildData.Pool + 2;
        var fixedReset = new SupporterCard_FixedResetInitialAffix();
        foreach (var invalid in new[] { "{", "{}", """{"Id":100,"Index":1,"FixedId":0}""",
            """{"Id":100,"Index":1,"FixedId":63102}""", """{"Id":100,"Index":1,"FixedId":63104}""",
            """{"Id":100,"Index":1,"FixedId":99999}""", """{"Id":100,"Index":1,"FixedId":-1}""" })
            await fixedReset.Handle(owner.Connection!, invalid, 0);
        Assert.Equal(5u, bag.Items[102].ItemCount);
        Assert.False(SupportAffixStateService.HasAffix(card, 5));
        var request = JsonSerializer.Serialize(new { Id = 100, Index = 1, FixedId = fixedId });
        await fixedReset.Handle(owner.Connection!, request, 0);
        await fixedReset.Handle(owner.Connection!, request, 0);
        Assert.Equal(4u, bag.Items[102].ItemCount);
        Assert.Empty(owner.Data.Attrs);
        Assert.Equal(fixedId, SupportAffixStateService.GetAffix(card, 5).AffixId);
        Assert.Null(SupporterCardAffixShared.Reset(owner, 100, 2));
        var select = new SupporterCard_SelectInitialAffix();
        foreach (var invalid in new[] { "{", """{"Id":100,"Index":1}""", """{"Id":100,"Index":1,"SelectNew":0}""",
            """{"Id":100,"Index":2,"SelectNew":true}""", """{"Id":100,"Index":1,"SelectNew":false,"SelectNew":true}""" })
            await select.Handle(owner.Connection!, invalid, 0);
        Assert.Equal(fixedId, SupportAffixStateService.GetAffix(card, 5).AffixId);
        await select.Handle(owner.Connection!, """{"Id":100,"Index":1,"SelectNew":false}""", 0);
        Assert.Equal((uint)RebuildData.Pool, SupportAffixStateService.GetAffix(card, 1).AffixId);
        Assert.False(SupportAffixStateService.HasAffix(card, 5));
        Assert.Equal(0u, card.AffixId);
        await new SupporterCard_ResetInitialAffix().Handle(owner.Connection!, """{"Id":100,"Index":2,"FixedId":0}""", 0);
        Assert.Equal((2u, 3u), (bag.Items[101].ItemCount, bag.Items[102].ItemCount));
        var provisional = SupportAffixStateService.GetAffix(card, 5);
        Assert.NotEqual(0u, provisional.AffixId);
        Assert.Equal(1u, RewardGrant.GetOrCreateAttr(owner, 150, 1).Val);
        var back = Reload(owner);
        await select.Handle(back.Connection!, """{"Id":100,"Index":2,"SelectNew":true}""", 0);
        var restored = Reload(back).InventoryManager.InventoryData.SupportCards[100];
        Assert.Equal(provisional, SupportAffixStateService.GetAffix(restored, 2));
        Assert.False(SupportAffixStateService.HasAffix(restored, 5));
        Assert.Equal(ItemFlagEnum.FLAG_LOCK, restored.Flag);
    }

    [Fact]
    public async Task Max_affix_is_level_gated_and_a_missing_choice_or_failed_database_write_preserves_the_preview()
    {
        using var data = new RebuildData();
        var bag = owner.InventoryManager.InventoryData;
        var card = data.Add(bag);
        var reset = new SupporterCard_ResetAffix();
        const string req = """{"Id":100}""";
        card.Level = 15;
        await reset.Handle(owner.Connection!, req, 0);
        card.Level = 16;
        card.Expiration = uint.MaxValue;
        await reset.Handle(owner.Connection!, req, 0);
        card.Expiration = 0;
        Assert.Equal(4u, bag.Items[101].ItemCount);
        await reset.Handle(owner.Connection!, req, 0);
        await reset.Handle(owner.Connection!, req, 0);
        Assert.Equal(3u, bag.Items[101].ItemCount);
        var candidate = SupportAffixStateService.GetAffix(card, 4);
        Assert.NotEqual(0u, candidate.AffixId);
        var select = new SupporterCard_SelectAffix();
        await select.Handle(owner.Connection!, req, 0);
        Assert.Equal(candidate, SupportAffixStateService.GetAffix(card, 4));
        await select.Handle(owner.Connection!, """{"Id":100,"SelectNew":false}""", 0);
        Assert.Equal(88u, SupportAffixStateService.GetAffix(card, 3).AffixId);
        Assert.False(SupportAffixStateService.HasAffix(card, 4));
        await reset.Handle(owner.Connection!, req, 0);
        candidate = SupportAffixStateService.GetAffix(card, 4);
        db.Deleteable<InventoryData>().Where(row => row.Uid == owner.Uid).ExecuteCommand();
        await select.Handle(owner.Connection!, """{"Id":100,"SelectNew":true}""", 0);
        Assert.Equal(candidate, SupportAffixStateService.GetAffix(card, 4));
        Assert.Equal(88u, SupportAffixStateService.GetAffix(card, 3).AffixId);
    }

    [Fact]
    public void Invalid_or_overdrawn_costs_and_a_failed_counter_save_cannot_consume_any_material()
    {
        using var data = new RebuildData();
        var bag = owner.InventoryManager.InventoryData;
        var card = data.Add(bag);
        var original = card.Affixs.ToArray();
        var charges = data.Template.InitialAffixCostRaw;
        foreach (var invalid in new[] { "[[5,5,1,1,3],[5,5,1,1,3]]", "[[5,5,1,1,0]]", "[[5,5,1,1,1],[5,5,1,2,6]]" })
        {
            data.Template.InitialAffixCostRaw = JArray.Parse(invalid);
            Assert.Null(SupporterCardAffixShared.Reset(owner, 100, 1));
        }
        data.Template.InitialAffixCostRaw = charges;
        bag.Items[101].Flag = ItemFlagEnum.FLAG_LOCK;
        Assert.Null(SupporterCardAffixShared.Reset(owner, 100, 1));
        bag.Items[101].Flag = ItemFlagEnum.FLAG_READED;
        db.Deleteable<PlayerGameData>().Where(r => r.Uid == owner.Uid).ExecuteCommand();
        Assert.Null(SupporterCardAffixShared.Reset(owner, 100, 1));
        Assert.Equal((4u, 5u), (bag.Items[101].ItemCount, bag.Items[102].ItemCount));
        Assert.Equal(original, card.Affixs);
        Assert.Equal(0u, card.AffixId);
        Assert.Empty(owner.Data.Attrs);
    }

    [Fact]
    public async Task Full_bag_and_failed_commit_keep_all_fixed_tokens_then_allow_an_exact_single_claim()
    {
        using var data = new RebuildData();
        var bag = owner.InventoryManager.InventoryData;
        data.Add(bag);
        var counter = RewardGrant.GetOrCreateAttr(owner, 150, 1);
        counter.Val = 25;
        var stack = bag.Items[102];
        stack.ItemCount = 99998;
        Assert.Null((await SupporterCard_ReceiveFixedItem.Claim(owner)).Sync);
        Assert.Equal((25u, 99998u), (counter.Val, stack.ItemCount));
        stack.ItemCount--;
        var (arg, sync) = await SupporterCard_ReceiveFixedItem.Claim(owner);
        Assert.NotNull(sync);
        Assert.Equal(2u, arg["tbRewards"]![4]!.GetValue<uint>());
        Assert.Equal((1u, 99999u), (counter.Val, stack.ItemCount));
        Assert.Null((await SupporterCard_ReceiveFixedItem.Claim(owner)).Sync);
        var back = Reload(owner);
        Assert.Equal(1u, RewardGrant.GetOrCreateAttr(back, 150, 1).Val);
        Assert.Equal(99999u, back.InventoryManager.InventoryData.Items[102].ItemCount);
        back.InventoryManager.InventoryData.Items.Remove(102);
        var next = back.InventoryManager.InventoryData.NextUniqueUid;
        RewardGrant.GetOrCreateAttr(back, 150, 1).Val = 12;
        db.Deleteable<PlayerGameData>().Where(r => r.Uid == owner.Uid).ExecuteCommand();
        Assert.Null((await SupporterCard_ReceiveFixedItem.Claim(back)).Sync);
        Assert.Equal(12u, RewardGrant.GetOrCreateAttr(back, 150, 1).Val);
        Assert.Equal(next, back.InventoryManager.InventoryData.NextUniqueUid);
        Assert.Single(back.InventoryManager.InventoryData.Items);
    }
}
