using Google.Protobuf;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database;
using MikuSB.Database.Inventory;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server.Packet.Recv.Mail;
using MikuSB.Proto;
using Xunit;

namespace MikuSB.GameServer.Tests.Community;

public sealed partial class CommunityTests
{
    private const ulong Mid = 4_294_967_355;
    private static SimpleItem Supply(uint n) => new() { G = 5, D = 5, P = 1, L = 1, Count = n };
    private static SimpleItem Silver(uint n) => new() { G = 4, D = 3, P = 1, L = 1, Count = n };

    private Mail Letter(ulong id, params SimpleItem[] attachments) => new()
    {
        Mid = id, Pid = (ulong)owner.Uid, Time = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 10,
        Expiration = uint.MaxValue, Title = "Local delivery", Message = "Test", Sender = "Test sender",
        Attachments = { attachments }
    };

    [Fact]
    public async Task Mail_summary_read_collect_and_delete_use_the_owned_64_bit_id_across_save_reloads()
    {
        var mail = Letter(Mid, Supply(3), Silver(123));
        Assert.True(LocalMailbox.Deliver(owner, mail));
        Assert.False(LocalMailbox.Deliver(owner, mail));
        // Mutating a caller's original object cannot change a stored attachment.
        mail.Attachments[0].Count = 500;
        var peer = NewPlayer();
        Assert.False(LocalMailbox.Deliver(peer, mail));
        Assert.Equal(0ul, await Number(new HandlerReqReadMail(), peer, Mid));
        Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), peer, Mid));
        Assert.Equal(0ul, await Number(new HandlerReqDelMail(), peer, Mid));
        var snapshot = new Proto.Player();
        CommunityLogin.Fill(owner, snapshot);
        Assert.Equal(Mid, snapshot.LastPersonMid);
        Assert.Equal(MailStat.New, snapshot.MailBox[Mid].Stat);
        Assert.Equal(0ul, await Number(new HandlerReqDelMail(), owner, Mid));
        Assert.Equal(Mid, await Number(new HandlerReqReadMail(), owner, Mid));
        var back = Reload(owner);
        Assert.Equal(MailStat.Readed, Assert.Single(LocalMailbox.Visible(back)).Stat);
        Assert.Equal(Mid, await Number(new HandlerReqReadMail(), back, Mid));
        Assert.Equal(0ul, await Number(new HandlerReqDelMail(), back, Mid));
        Assert.Equal(Mid, await Number(new HandlerReqMailAttachment(), back, Mid));
        back = Reload(back);
        Assert.Equal(3u, Assert.Single(back.InventoryManager.InventoryData.Items.Values).ItemCount);
        Assert.Equal(123u, back.Data.Attrs.Single(a => a.Gid == 1 && a.Sid == 7).Val);
        Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), back, Mid));
        Assert.Equal(Mid, await Number(new HandlerReqReadMail(), back, Mid));
        Assert.Equal(MailStat.Geted, Assert.Single(LocalMailbox.Visible(back)).Stat);
        Assert.Equal(Mid, await Number(new HandlerReqDelMail(), back, Mid));
        back = Reload(back);
        Assert.Empty(LocalMailbox.Visible(back));
        Assert.False(LocalMailbox.Deliver(back, mail));
        Assert.Equal(0ul, await Number(new HandlerReqDelMail(), back, Mid));
        Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), back, Mid));
        Assert.Equal(3u, Assert.Single(back.InventoryManager.InventoryData.Items.Values).ItemCount);
    }

    [Fact]
    public async Task Fixed_auto_boxes_use_the_resource_multiplier_and_unresolved_boxes_stay_unclaimed()
    {
        var box = new SimpleItem { G = 4, D = 4, P = 1, L = 1, Count = 3 };
        Assert.True(LocalMailbox.Deliver(owner, Letter(Mid, box)));
        var (letter, sync) = await LocalMailbox.Change(owner, Mid, MailChange.Collect);
        Assert.NotNull(letter);
        Assert.NotNull(sync);
        var claimed = Assert.Single(sync.Items);
        Assert.Equal(GameResourceTemplateId.FromGdpl(4, 2, 1, 6), claimed.Template);
        Assert.Equal(3u, claimed.Count);
        var unknown = GameResourceTemplateId.FromGdpl(4, 4, 63000, 1);
        new OtherItemExcel
        {
            Genre = 4, Detail = 4, Particular = 63000, Level = 1, LuaType = "itembox", UseModeRaw = 1, Param1Raw = 63000
        }.Loaded();
        try
        {
            box.P = 63000;
            Assert.True(LocalMailbox.Deliver(owner, Letter(Mid + 1, Silver(5), box)));
            Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), owner, Mid + 1));
            Assert.Equal(MailStat.New, LocalMailbox.Visible(owner).Single(m => m.Mid == Mid + 1).Stat);
            Assert.DoesNotContain(owner.Data.Attrs, a => a.Gid == 1 && a.Sid == 7);
        }
        finally { GameData.OtherItemData.Remove(unknown); }
    }

    [Fact]
    public async Task Weighted_mail_rolls_each_group_once_and_keeps_the_same_result_after_a_failed_commit()
    {
        var key = GameResourceTemplateId.FromGdpl(4, 4, 63001, 1);
        new OtherItemExcel
        {
            Genre = 4, Detail = 4, Particular = 63001, Level = 1, LuaType = "itembox", UseModeRaw = 1, Param1Raw = 3
        }.Loaded();
        try
        {
            var mail = Letter(Mid, new SimpleItem { G = 4, D = 4, P = 63001, L = 1, Count = 100 });
            Assert.True(LocalMailbox.Deliver(owner, mail));
            db.Deleteable<InventoryData>().Where(b => b.Uid == owner.Uid).ExecuteCommand();
            uint Cash(PlayerInstance player, uint sid) =>
                player.Data.Attrs.Single(a => a.Gid == 1 && a.Sid == sid).Val;
            (uint Gold, uint Silver) first = default;
            Assert.Null(await MailAward.Grant(owner, mail, () => first = (Cash(owner, 5), Cash(owner, 7)), 402));
            Assert.Equal(100u, first.Gold + first.Silver);
            Assert.Empty(owner.InventoryManager.InventoryData.Items);
            Assert.DoesNotContain(owner.Data.Attrs, a => a.Gid == 1 && a.Sid is 5 or 7);
            var back = Reload(owner);
            var (letter, sync) = await LocalMailbox.Change(back, Mid, MailChange.Collect);
            Assert.Equal(MailStat.Geted, letter?.Stat);
            Assert.Equal(200u, Assert.Single(sync!.Items).Count);
            Assert.Equal(first, (Cash(back, 5), Cash(back, 7)));
            Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), Reload(back), Mid));
        }
        finally { GameData.OtherItemData.Remove(key); }
    }

    [Fact]
    public async Task Prob_box_empty_draw_is_a_receipt_while_unsupported_choices_remain_claimable()
    {
        const uint index = 63002;
        var key = GameResourceTemplateId.FromGdpl(4, 4, index, 1);
        new OtherItemExcel
        {
            Genre = 4, Detail = 4, Particular = index, Level = 1, LuaType = "itembox", UseModeRaw = 1, Param1Raw = index
        }.Loaded();
        new ItemBoxExcel { Index = index, ObtainType = "Prob", Weight = 1, GDPLN = [4, 3, 1, 1, 1] }.Loaded();
        try
        {
            var box = new SimpleItem { G = 4, D = 4, P = index, L = 1, Count = 1 };
            var mail = Letter(Mid, box);
            mail.Time = 1_700_000_000;
            Assert.True(LocalMailbox.Deliver(owner, mail));
            var (letter, sync) = await LocalMailbox.Change(owner, Mid, MailChange.Collect);
            Assert.Equal(MailStat.Geted, letter?.Stat);
            Assert.NotNull(sync);
            Assert.Empty(sync.Items);
            Assert.DoesNotContain(owner.Data.Attrs, a => a.Gid == 1 && a.Sid == 7);
            Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), Reload(owner), Mid));

            new ItemBoxExcel { Index = index, ObtainType = "Prob", Weight = 1, GDPLN = [17, 50, 1, 5, 1] }.Loaded();
            Assert.True(LocalMailbox.Deliver(owner, Letter(Mid + 1, Silver(5), box)));
            Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), owner, Mid + 1));
            Assert.Equal(MailStat.New, LocalMailbox.Visible(owner).Single(m => m.Mid == Mid + 1).Stat);
            Assert.DoesNotContain(owner.Data.Attrs, a => a.Gid == 1 && a.Sid == 7);
            box.Count = uint.MaxValue;
            Assert.True(LocalMailbox.Deliver(owner, Letter(Mid + 2, box)));
            Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), owner, Mid + 2));
        }
        finally
        {
            GameData.OtherItemData.Remove(key);
            GameData.ItemBoxes.Remove(index);
        }
    }

    [Fact]
    public async Task One_click_collection_accepts_an_unread_mail_once_and_supplies_real_sync()
    {
        Assert.True(LocalMailbox.Deliver(owner, Letter(Mid, Supply(4), Supply(2), Silver(123))));
        var attempts = await Task.WhenAll(Enumerable.Range(0, 6)
            .Select(_ => Task.Run(() => LocalMailbox.Change(owner, Mid, MailChange.Collect))));
        var only = Assert.Single(attempts, change => change.Letter != null);
        Assert.NotNull(only.Sync);
        Assert.Equal(6u, only.Sync.Items[^1].Count);
        Assert.Equal(123u, only.Sync.Custom[owner.ToShiftedAttrKey(1, 7)]);
        var back = Reload(owner);
        Assert.Equal(6u, Assert.Single(back.InventoryManager.InventoryData.Items.Values).ItemCount);
        Assert.Equal(MailStat.Geted, Assert.Single(LocalMailbox.Visible(back)).Stat);
    }

    [Fact]
    public async Task No_attachment_expired_future_and_forged_messages_never_pay()
    {
        var mail = Letter(Mid);
        Assert.True(LocalMailbox.Deliver(owner, mail));
        Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), owner, Mid));
        Assert.Equal(Mid, await Number(new HandlerReqReadMail(), owner, Mid));
        Assert.Equal(Mid, await Number(new HandlerReqDelMail(), owner, Mid));
        var expired = Letter(70, Supply(2));
        expired.Expiration = expired.Time + 1;
        Assert.True(LocalMailbox.Deliver(owner, expired));
        var future = Letter(71, Supply(3));
        future.Time += 1000;
        Assert.True(LocalMailbox.Deliver(owner, future));
        Assert.Empty(LocalMailbox.Visible(owner));
        Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), owner, 70));
        Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), owner, 71));
        Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), owner, 72));
        Assert.False(LocalMailbox.Deliver(owner, Letter(0, Supply(2))));
        Assert.False(LocalMailbox.Deliver(owner, Letter(73, Supply(0))));
        var bad = Letter(74, Supply(2));
        bad.Stat = MailStat.Geted;
        Assert.False(LocalMailbox.Deliver(owner, bad));
        Assert.Empty(owner.InventoryManager.InventoryData.Items);
    }

    [Fact]
    public async Task Invalid_or_overfull_reward_rolls_back_currency_and_stack_without_marking_claimed()
    {
        var invalid = new SimpleItem { G = 5, D = 65000, P = 1, L = 1, Count = 1 };
        var inventory = owner.InventoryManager.InventoryData;
        var firstUid = inventory.NextUniqueUid;
        Assert.True(LocalMailbox.Deliver(owner, Letter(Mid, Silver(123), Supply(3), invalid)));
        Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), owner, Mid));
        Assert.Empty(inventory.Items);
        Assert.Equal(firstUid, inventory.NextUniqueUid);
        Assert.DoesNotContain(owner.Data.Attrs, a => a.Gid == 1 && a.Sid == 7);
        Assert.Equal(MailStat.New, Assert.Single(LocalMailbox.Visible(owner)).Stat);
        Assert.True(LocalMailbox.Deliver(owner, Letter(Mid + 1, Supply(99998))));
        Assert.Equal(Mid + 1, await Number(new HandlerReqMailAttachment(), owner, Mid + 1));
        Assert.True(LocalMailbox.Deliver(owner, Letter(Mid + 2, Supply(2))));
        Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), owner, Mid + 2));
        Assert.Equal(99998u, Assert.Single(inventory.Items.Values).ItemCount);
        Assert.Equal(99998u, Assert.Single(Reload(owner).InventoryManager.InventoryData.Items.Values).ItemCount);
    }

    [Fact]
    public async Task Database_failure_rolls_back_claim_in_memory_and_on_disk_then_allows_retry()
    {
        Assert.True(LocalMailbox.Deliver(owner, Letter(Mid, Silver(120), Supply(2))));
        db.Deleteable<InventoryData>().Where(b => b.Uid == owner.Uid).ExecuteCommand();
        Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), owner, Mid));
        Assert.Equal(MailStat.New, Assert.Single(LocalMailbox.Visible(owner)).Stat);
        Assert.Empty(owner.InventoryManager.InventoryData.Items);
        Assert.DoesNotContain(owner.Data.Attrs, a => a.Gid == 1 && a.Sid == 7);
        var back = Reload(owner);
        Assert.Equal(MailStat.New, Assert.Single(LocalMailbox.Visible(back)).Stat);
        Assert.DoesNotContain(back.Data.Attrs, a => a.Gid == 1 && a.Sid == 7);
        Assert.Equal(Mid, await Number(new HandlerReqMailAttachment(), back, Mid));
        Assert.Equal(120u, back.Data.Attrs.Single(a => a.Gid == 1 && a.Sid == 7).Val);
    }

    [Fact]
    public async Task Souvenir_requires_a_real_owned_matching_template_and_private_records_do_not_leak()
    {
        var template = GameResourceTemplateId.FromGdpl(4, 99, 63300, 1);
        var cfg = new OtherItemExcel
        {
            Genre = 4, Detail = 99, Particular = 63300, Level = 1, LuaType = "riki_souvenir_box", Param1Raw = 13007
        };
        cfg.Loaded();
        try
        {
            var attachment = new SimpleItem { G = 4, D = 99, P = 63300, L = 1, Count = 1 };
            Assert.True(LocalMailbox.Deliver(owner, Letter(Mid, attachment)));
            Assert.True(LocalMailbox.HasSouvenir(owner, 13007));
            Assert.False(LocalMailbox.HasSouvenir(owner, 13008));
            Assert.False(LocalMailbox.HasSouvenir(NewPlayer(), 13007));
            var snapshot = owner.ToPlayerProto();
            Assert.DoesNotContain(snapshot.StrAttrs.Keys, key => key >> 16 == OfflineState.ServerGroup);
            Assert.Equal(MailStat.New, snapshot.MailBox[Mid].Stat);
            Assert.Equal(Mid, await Number(new HandlerReqMailAttachment(), owner, Mid));
            Assert.Equal(Mid, await Number(new HandlerReqDelMail(), owner, Mid));
            Assert.False(LocalMailbox.HasSouvenir(owner, 13007));
        }
        finally { GameData.OtherItemData.Remove(template); }
    }
}
