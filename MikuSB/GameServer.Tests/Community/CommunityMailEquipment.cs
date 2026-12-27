using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database;
using MikuSB.Database.Character;
using MikuSB.Database.Inventory;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.SupporterCard;
using MikuSB.GameServer.Server.Packet.Recv.Mail;
using MikuSB.Proto;
using Xunit;

namespace MikuSB.GameServer.Tests.Community;

public sealed partial class CommunityTests
{
    private const uint SamplePart = 63402;
    private static SimpleItem Attachment(uint genre, uint count = 1) =>
        new() { G = genre, D = 1, P = SamplePart, L = 1, Count = count };

    [Fact]
    public async Task Two_failed_mail_commits_preserve_ids_inventory_roster_and_affixes_before_a_successful_reload()
    {
        var weapon = new WeaponExcel { Genre = 2, Detail = 1, Particular = SamplePart, Level = 1, I18n = "test.mail.gear" };
        var skin = new CardSkinExcel { Genre = 7, Detail = 1, Particular = SamplePart, Level = 1, Icon = SamplePart };
        var role = new CardExcel
        {
            Genre = 1, Detail = 1, Particular = SamplePart, Level = 1, Icon = SamplePart, InitBreak = 1,
            DefaultWeaponGPDL = [2, 1, SamplePart, 1], SameConvert = [[5, 5, 1, 1, 2]]
        };
        var support = new SupportCardExcel
        {
            Genre = 3, Detail = 1, Particular = SamplePart, Level = 1, Color = 5,
            AffixPool = [(int)SamplePart, (int)SamplePart, (int)SamplePart]
        };
        var pool = new SupportAffixPoolExcel { Id = (int)SamplePart, AffixGroup1 = [63411, 63412, 63413], Weight1 = 1 };
        weapon.Loaded();
        skin.Loaded();
        role.Loaded();
        support.Loaded();
        pool.Loaded();
        try
        {
            var bag = owner.InventoryManager.InventoryData;
            var roster = owner.CharacterManager.CharacterData;
            var first = bag.NextUniqueUid;
            var guid = roster.NextCharacterGuid;
            var letter = Letter(Mid, Silver(33), Supply(2), Attachment(1), Attachment(1),
                Attachment(2, 2), Attachment(3, 2));
            Assert.True(LocalMailbox.Deliver(owner, letter));
            db.Deleteable<CharacterData>().Where(r => r.Uid == owner.Uid).ExecuteCommand();
            var attempts = new List<uint[]>();
            for (var attempt = 0; attempt < 2; attempt++)
            {
                Assert.Null(await MailAward.Grant(owner, letter, () =>
                {
                    attempts.Add(bag.SupportCards.Values.OrderBy(c => c.UniqueId).SelectMany(c => c.Affixs).ToArray());
                    Assert.Equal(4u, Assert.Single(bag.Items.Values).ItemCount);
                    Assert.Equal(3, bag.Weapons.Count);
                    Assert.Single(bag.Skins);
                    Assert.Single(roster.Characters);
                }, 402));
                Assert.Equal(first, bag.NextUniqueUid);
                Assert.Equal(guid, roster.NextCharacterGuid);
                Assert.Empty(bag.Items);
                Assert.Empty(bag.SupportCards);
                Assert.Empty(bag.Weapons);
                Assert.Empty(bag.Skins);
                Assert.Empty(roster.Characters);
                Assert.Empty(owner.Data.Attrs);
                Assert.Equal(MailStat.New, Assert.Single(LocalMailbox.Visible(owner)).Stat);
            }
            Assert.Equal(attempts[0], attempts[1]);
            Assert.Equal(4, attempts[0].Count(x => x >= 63411));
            var back = Reload(owner);
            Assert.Equal(first, back.InventoryManager.InventoryData.NextUniqueUid);
            Assert.Empty(back.InventoryManager.InventoryData.Weapons);
            Assert.Equal(MailStat.New, Assert.Single(LocalMailbox.Visible(back)).Stat);
            var (claimed, sync) = await LocalMailbox.Change(back, Mid, MailChange.Collect);
            Assert.Equal(MailStat.Geted, claimed?.Stat);
            Assert.NotNull(sync);
            Assert.Equal(9, sync.Items.Count);
            back = Reload(back);
            var saved = back.InventoryManager.InventoryData;
            Assert.Equal(first + 7, saved.NextUniqueUid);
            Assert.Equal(guid + 1, back.CharacterManager.CharacterData.NextCharacterGuid);
            Assert.Equal(attempts[0], saved.SupportCards.Values.OrderBy(c => c.UniqueId).SelectMany(c => c.Affixs).ToArray());
            Assert.All(saved.SupportCards.Values, c => Assert.NotEqual(c.Affixs[0], c.Affixs[2]));
            var character = Assert.Single(back.CharacterManager.CharacterData.Characters);
            Assert.Equal(guid, saved.Weapons[character.WeaponUniqueId].EquipAvatarId);
            Assert.Equal(character.SkinId, Assert.Single(saved.Skins.Values).UniqueId);
            Assert.Equal(4u, Assert.Single(saved.Items.Values).ItemCount);
            Assert.Equal(33u, RewardGrant.GetOrCreateAttr(back, 1, 7).Val);
            Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), back, Mid));
            Assert.Equal(first + 7, saved.NextUniqueUid);
            Assert.True(LocalMailbox.Deliver(back, Letter(Mid + 1, Attachment(1))));
            Assert.Equal(Mid + 1, await Number(new HandlerReqMailAttachment(), back, Mid + 1));
            Assert.Equal(6u, Assert.Single(saved.Items.Values).ItemCount);
            Assert.Single(back.CharacterManager.CharacterData.Characters);
        }
        finally
        {
            GameData.WeaponData.Remove(weapon.GetId());
            GameData.CardSkinData.Remove(skin.GetId());
            GameData.CardData.Remove(role.GetId());
            GameData.SupportCardData.Remove(support);
            GameData.SupportAffixPoolData.Remove(pool.Id);
        }
    }

    [Fact]
    public async Task A_collision_midway_through_multiple_weapons_never_overwrites_the_existing_stack()
    {
        var weapon = new WeaponExcel { Genre = 2, Detail = 1, Particular = SamplePart, Level = 1, I18n = "test.mail.weapon" };
        weapon.Loaded();
        try
        {
            var bag = owner.InventoryManager.InventoryData;
            var next = bag.NextUniqueUid;
            var old = bag.Items[next + 1] = new BaseGameItemInfo
            {
                UniqueId = next + 1, TemplateId = GameResourceTemplateId.FromGdpl(5, 5, 1, 1), ItemCount = 12
            };
            Assert.True(LocalMailbox.Deliver(owner, Letter(Mid, Silver(123), Attachment(2, 2))));
            Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), owner, Mid));
            Assert.Equal(next, bag.NextUniqueUid);
            Assert.Empty(bag.Weapons);
            Assert.Same(old, Assert.Single(bag.Items.Values));
            Assert.Equal(12u, old.ItemCount);
            Assert.Empty(owner.Data.Attrs);
            Assert.Equal(MailStat.New, Assert.Single(LocalMailbox.Visible(owner)).Stat);
            Assert.True(LocalMailbox.Deliver(owner, Letter(Mid + 1, Attachment(2, uint.MaxValue))));
            Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), owner, Mid + 1));
            Assert.Equal(next, bag.NextUniqueUid);
        }
        finally { GameData.WeaponData.Remove(weapon.GetId()); }
    }

    [Fact]
    public async Task Account_and_fishing_experience_rollback_on_late_failure_and_commit_once_with_level_progress()
    {
        var fisher = new OtherItemExcel
        {
            Genre = 4, Detail = 1, Particular = SamplePart, Level = 1, LuaType = "fishexp_box", UseModeRaw = 1,
            Param1Raw = 3
        };
        var xp = new OtherItemExcel
        {
            Genre = 4, Detail = 2, Particular = SamplePart, Level = 1, LuaType = "playerexp_box", UseModeRaw = 1,
            Param1Raw = 1
        };
        fisher.Loaded();
        xp.Loaded();
        try
        {
            owner.Data.Level = 1;
            owner.Data.Exp = 90;
            var experience = new SimpleItem { G = 4, D = 2, P = SamplePart, L = 1, Count = 20 };
            Assert.True(LocalMailbox.Deliver(owner, Letter(Mid, experience, Attachment(4, 3), Attachment(99))));
            Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), owner, Mid));
            Assert.Equal((1u, 90), (owner.Data.Level, owner.Data.Exp));
            Assert.Empty(owner.Data.Attrs);
            Assert.True(LocalMailbox.Deliver(owner, Letter(Mid + 1, experience, Attachment(4, 3))));
            Assert.Equal(Mid + 1, await Number(new HandlerReqMailAttachment(), owner, Mid + 1));
            var back = Reload(owner);
            Assert.Equal((2u, 10), (back.Data.Level, back.Data.Exp));
            Assert.Equal(9u, RewardGrant.GetOrCreateAttr(back, 32, 1).Val);
            Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), back, Mid + 1));
            RewardGrant.GetOrCreateAttr(back, 32, 1).Val = uint.MaxValue - 1;
            Assert.True(LocalMailbox.Deliver(back, Letter(Mid + 2, Attachment(4))));
            Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), back, Mid + 2));
            Assert.Equal(uint.MaxValue - 1, RewardGrant.GetOrCreateAttr(back, 32, 1).Val);
        }
        finally
        {
            GameData.OtherItemData.Remove(GameResourceTemplateId.FromGdpl(4, 1, SamplePart, 1));
            GameData.OtherItemData.Remove(GameResourceTemplateId.FromGdpl(4, 2, SamplePart, 1));
        }
    }

    [Fact]
    public void Legacy_support_callbacks_never_charge_a_client_chosen_cost_or_guess_the_equipment_target()
    {
        var bag = owner.InventoryManager.InventoryData;
        var target = bag.SupportCards[100] = new GameSupportCardInfo
        {
            UniqueId = 100, ItemCount = 1, Level = 3, Exp = 9, Affixs = [1, 2, 3, 4],
            ItemType = ItemTypeEnum.TYPE_SUPPORT, TemplateId = GameResourceTemplateId.FromGdpl(3, 1, 13, 1)
        };
        var mat = bag.Items[101] = new BaseGameItemInfo
        {
            UniqueId = 101, TemplateId = GameResourceTemplateId.FromGdpl(5, 5, 1, 1), ItemCount = 70
        };
        var handler = new LegacySupport();
        foreach (var (api, response, args) in new (string, string, string)[]
        {
            ("Logistics_Evolution", "Logistics_Evolution", "{}"),
            ("SupportCard_Refine", "SupportCard_Refine", "null"),
            ("SupporterCard_Break", "Logistics_Break", """{"Id":100,"tbMaterials":[[5,5,1,1,5]]}"""),
            ("SupporterSkill_Evolut", "LogiSkill_Evolut", """{"Id":100,"MatID":[[5,7,1,1,3]]}""")
        })
        {
            Assert.Equal(response, handler.ResponseApi(api));
            var (payload, sync) = handler.Apply(owner, api, JsonNode.Parse(args));
            Assert.NotNull(payload["sErr"]);
            Assert.Null(sync);
            Assert.Equal((3u, 9u, 70u), (target.Level, target.Exp, mat.ItemCount));
            Assert.Equal(new uint[] { 1, 2, 3, 4 }, target.Affixs);
        }
    }
}
