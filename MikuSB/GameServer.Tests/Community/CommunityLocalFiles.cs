using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Google.Protobuf;
using MikuSB.Database;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Community;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server.Packet.Recv.LocalCommunity;
using MikuSB.GameServer.Server.Packet.Recv.Mail;
using MikuSB.Proto;
using MikuSB.Util;
using Xunit;

namespace MikuSB.GameServer.Tests.Community;

public sealed partial class CommunityTests
{
    private async Task WithCommunityFiles(Func<string, Task> action)
    {
        var old = ConfigManager.Config.Path.ResourcePath;
        var root = Directory.CreateTempSubdirectory("MikuSB-local-files-");
        try
        {
            ConfigManager.Config.Path.ResourcePath = root.FullName;
            await action(Directory.CreateDirectory(Path.Combine(root.FullName, "_Mod", "Local")).FullName);
        }
        finally
        {
            ConfigManager.Config.Path.ResourcePath = old;
            root.Delete(true);
        }
    }

    [Fact]
    public async Task Local_dictionary_is_optional_and_matches_literal_normalized_substrings_across_native_requests()
    {
        var filter = new HandlerReqWordFilter();
        await WithCommunityFiles(async root =>
        {
            File.WriteAllText(Path.Combine(root, "word-filter.txt"), "# comment\n\n  口令  \nA.b\nCAFÉ\n口令\n",
                new UTF8Encoding(true));
            Assert.True(await Bool(filter, owner, Text("comment AxB")));
            Assert.False(await Bool(filter, owner, Text("前口令后")));
            Assert.False(await Bool(filter, owner, Text("xxＡ．Ｂxx")));
            Assert.False(await Bool(filter, owner, Text("xCafe\u0301")));
            Assert.True(await Bool(filter, owner, Text(new string('雪', 50))));
            Assert.False(await Bool(filter, owner, Text(new string('雪', 51))));
            Assert.False(await Bool(filter, owner, Text("a\u200bb")));
            var sign = new HandlerReqResign();
            await Reply<SimpleString>(sign, owner, Text("原签名"));
            Assert.False(await Bool(sign, owner, Text("a.B")));
            var roster = new HandlerReqSetCustomRoster();
            Assert.False(await Bool(roster, owner, new StringArray { List = { "role:1", "口令" } }.ToByteArray()));
            Assert.Empty(CommunitySettings.Read(owner).Roster);
            Assert.Equal("原签名", Reload(owner).Data.Signature);
        });
        await WithCommunityFiles(async _ =>
        {
            Assert.True(await Bool(filter, owner, Text("a.B 口令")));
            Assert.False(await Bool(filter, owner, Text("bad|name")));
        });
        await WithCommunityFiles(async root =>
        {
            File.WriteAllBytes(Path.Combine(root, "word-filter.txt"), [0xff, 0xff, 0x80]);
            Assert.True(await Bool(filter, owner, Text("普通备注")));
        });
    }

    private static object MailRow(ulong mid, int uid, uint quantity = 2) => new
    {
        Mid = mid, Pid = uid, Time = 1_700_000_000u, Expiration = uint.MaxValue, Sender = "Local",
        Title = "Test", Message = "Test delivery", Attachments = new uint[][] { [5, 5, 1, 1, quantity], [4, 3, 1, 1, 8] }
    };

    [Fact]
    public Task Configured_delivery_respects_the_recipient_and_never_replaces_read_claimed_or_removed_letters() =>
        WithCommunityFiles(async root =>
        {
            var file = Path.Combine(root, "mail.json");
            var peer = NewPlayer();
            Assert.Equal(0, LocalMailDelivery.Import(owner));
            File.WriteAllText(file, JsonSerializer.Serialize(new[]
            {
                MailRow(Mid, owner.Uid), MailRow(Mid, owner.Uid, 999), MailRow(Mid + 1, peer.Uid)
            }));
            await CommunityLogin.Sync(owner.Connection!);
            var letter = Assert.Single(LocalMailbox.Visible(owner));
            Assert.Equal(Mid, letter.Mid);
            Assert.Equal(2u, letter.Attachments[0].Count);
            Assert.Empty(owner.InventoryManager.InventoryData.Items);
            Assert.Equal(1, LocalMailDelivery.Import(peer));
            Assert.Equal(Mid + 1, Assert.Single(LocalMailbox.Visible(peer)).Mid);
            Assert.Equal(Mid, await Number(new HandlerReqReadMail(), owner, Mid));
            var back = Reload(owner);
            File.WriteAllText(file, JsonSerializer.Serialize(new[] { MailRow(Mid, back.Uid, 998) }));
            Assert.Equal(0, LocalMailDelivery.Import(back));
            Assert.Equal(MailStat.Readed, Assert.Single(LocalMailbox.Visible(back)).Stat);
            Assert.Equal(Mid, await Number(new HandlerReqMailAttachment(), back, Mid));
            back = Reload(back);
            Assert.Equal(0, LocalMailDelivery.Import(back));
            Assert.Equal(0ul, await Number(new HandlerReqMailAttachment(), back, Mid));
            Assert.Equal(2u, Assert.Single(back.InventoryManager.InventoryData.Items.Values).ItemCount);
            Assert.Equal(8u, Assert.Single(back.Data.Attrs, a => a.Gid == 1 && a.Sid == 7).Val);
            Assert.Equal(Mid, await Number(new HandlerReqDelMail(), back, Mid));
            back = Reload(back);
            Assert.Equal(0, LocalMailDelivery.Import(back));
            Assert.Empty(LocalMailbox.Visible(back));
        });

    [Fact]
    public Task Configured_delivery_skips_unfinished_unknown_expired_and_unwritable_input_without_affecting_login() =>
        WithCommunityFiles(async root =>
        {
            var file = Path.Combine(root, "mail.json");
            var row = JsonSerializer.SerializeToNode(MailRow(Mid, owner.Uid))!.AsObject();
            var original = row.ToJsonString();
            foreach (var invalid in new[] { "null", "[" + original + ",", "[" + original + ",{}]",
                "[" + original.Insert(1, "\"Pid\":123,") + "]", "[" + original.Insert(1, "\"Typo\":1,") + "]" })
            {
                File.WriteAllText(file, invalid);
                Assert.Equal(0, LocalMailDelivery.Import(owner));
            }
            var rows = new JsonArray();
            foreach (var (key, value) in new (string, JsonNode?)[] {
                ("Time", uint.MaxValue), ("Expiration", 1), ("Attachments", null),
                ("Attachments", JsonNode.Parse("[[5,5,1,1,1],[99,1,1,1,1]]")),
                ("Attachments", JsonNode.Parse("[[5,5,1,1,0]]")), ("Attachments", JsonNode.Parse("[[1,2]]"))
            })
            {
                var bad = row.DeepClone();
                bad[key] = value;
                rows.Add(bad);
            }
            File.WriteAllText(file, rows.ToJsonString());
            await CommunityLogin.Sync(owner.Connection!);
            Assert.Empty(LocalMailbox.Visible(owner));
            Assert.Null(CommunityStore.GetSlot(owner, 402));
            File.WriteAllText(file, "[" + original + "]");
            db.Deleteable<PlayerGameData>().Where(p => p.Uid == owner.Uid).ExecuteCommand();
            Assert.Equal(0, LocalMailDelivery.Import(owner));
            Assert.Null(CommunityStore.GetSlot(owner, 402));
            Assert.Empty(owner.InventoryManager.InventoryData.Items);
        });

    [Fact]
    public Task Existing_mail_has_priority_and_expired_ids_remain_reserved_when_space_is_reused() =>
        WithCommunityFiles(async root =>
        {
            var file = Path.Combine(root, "mail.json");
            var expired = Letter(Mid, Supply(3));
            expired.Time = 1;
            expired.Expiration = 2;
            Assert.True(LocalMailbox.Deliver(owner, expired));
            Assert.True(LocalMailbox.Deliver(owner, Letter(Mid + 1, Supply(4))));
            var rows = Enumerable.Range(0, LocalMailbox.ConfiguredInboxLimit + 4)
                .Select(i => MailRow(Mid + (uint)i, owner.Uid)).ToArray();
            File.WriteAllText(file, JsonSerializer.Serialize(rows));
            Assert.Equal(LocalMailbox.ConfiguredInboxLimit - 1, LocalMailDelivery.Import(owner));
            Assert.Equal(0, LocalMailDelivery.Import(owner));
            var back = Reload(owner);
            var mail = LocalMailbox.Visible(back);
            Assert.Equal(LocalMailbox.ConfiguredInboxLimit, mail.Count);
            Assert.DoesNotContain(mail, m => m.Mid == Mid);
            Assert.Equal(4u, mail.Single(m => m.Mid == Mid + 1).Attachments[0].Count);
            Assert.Equal(Mid + 1, await Number(new HandlerReqMailAttachment(), back, Mid + 1));
            Assert.Equal(Mid + 1, await Number(new HandlerReqDelMail(), back, Mid + 1));
            Assert.Equal(1, LocalMailDelivery.Import(back));
            Assert.DoesNotContain(LocalMailbox.Visible(back), m => m.Mid == Mid || m.Mid == Mid + 1);
        });

    [Fact]
    public async Task Undefined_record_payloads_never_mutate_the_profile_or_become_positive_acknowledgments()
    {
        var handler = new HandlerReqRecord();
        var old = JsonSerializer.Serialize(owner.Data);
        foreach (var body in new byte[][] { [], [0x08, 1], Text("test"), Id(Mid), [0x80], new byte[65537] })
        {
            var reply = handler.Receipt(await handler.Reply(owner.Connection!, body));
            Assert.Equal(CmdIds.RspRecord, reply.CmdId);
            Assert.Equal(new byte[] { 8, 0 }, reply.Body);
        }
        Assert.Equal(old, JsonSerializer.Serialize(owner.Data));
    }
}
