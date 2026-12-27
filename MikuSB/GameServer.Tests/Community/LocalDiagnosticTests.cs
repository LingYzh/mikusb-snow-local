using System.Text.Json.Nodes;
using MikuSB.Database;
using MikuSB.Enums.Player;
using MikuSB.GameServer.Command;
using MikuSB.GameServer.Command.Commands;
using MikuSB.GameServer.Game.Diagnostics;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS.Handlers.Community;
using MikuSB.GameServer.Server.CallGS.Handlers.Misc;
using MikuSB.Util;
using Xunit;

namespace MikuSB.GameServer.Tests.Community;

public sealed partial class CommunityTests
{
    [Fact]
    public void Offline_questionnaire_uses_the_game_day_and_rejects_cross_day_choices()
    {
        var before = new DateTimeOffset(2026, 12, 26, 3, 59, 59, TimeSpan.FromHours(8));
        var after = before.AddSeconds(1);
        var old = OfflineFeedback.Options(owner, "survey", before).First();
        var fresh = OfflineFeedback.Options(owner, "survey", after).First();
        Assert.NotEqual(old.Key, fresh.Key);
        Assert.Contains("重新选择", OfflineFeedback.Apply(owner, "survey", old.Id, old.Key, after));
        Assert.DoesNotContain(owner.Data.Attrs, a => a.Gid == 57);
        Assert.DoesNotContain(owner.Data.StrAttrs, a => a.Gid == 10020 && a.Sid == OfflineFeedback.Slot);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("{\"Day\":20,\"Last\":5,\"Seen\":[],\"Totals\":[]}")]
    public void Unreadable_local_answers_are_not_overwritten(string input)
    {
        owner.SetStrAttr(10020, OfflineFeedback.Slot, input);
        var now = DateTimeOffset.UtcNow;
        Assert.Empty(OfflineFeedback.Options(owner,"survey",now));
        Assert.Empty(OfflineFeedback.Options(owner,"inbox",now));
        Assert.Contains("保留", OfflineFeedback.Apply(owner,"survey",2,"invalid",now));
        Assert.Equal(input, owner.Data.StrAttrs.Single(a => a.Gid == 10020 && a.Sid == OfflineFeedback.Slot).Val);
    }

    private static JsonObject ParseDiagnostic(string input) => JsonNode.Parse(input)!.AsObject();

    [Fact]
    public void Feedback_distinguishes_channels_and_profile_reasons_without_storing_people_or_text()
    {
        var peer = NewPlayer();
        var other = NewPlayer();
        JsonObject Note(int id) => ParseDiagnostic($$"""{"nPid":{{id}},"nReason":3,"sName":"Private","sSign":"private-text"}""");
        Assert.False(LocalFeedback.ProfileReport(owner, Note(owner.Uid), 99));
        Assert.False(LocalFeedback.ProfileReport(owner, Note(int.MaxValue), 99));
        Assert.True(LocalFeedback.ProfileReport(owner, Note(peer.Uid), 100));
        Assert.False(LocalFeedback.ProfileReport(owner, Note(peer.Uid), 159));
        Assert.True(LocalFeedback.ProfileReport(owner, Note(other.Uid), 159));
        Assert.True(LocalFeedback.ProfileReport(owner, Note(peer.Uid), 160));
        var chat = ParseDiagnostic($$"""{"Pid":{{peer.Uid}},"Type":2,"Reason":4,"Content":"chat-text"}""");
        var handler = new CommunityActions();
        Assert.Null(handler.Apply(owner, "Chat_Report", chat).Payload["sErr"]);
        Assert.NotNull(handler.Apply(owner, "Chat_Report", chat).Payload["sErr"]);
        DatabaseHelper.SaveDatabaseType(owner.Data);
        var fresh = Reload(owner);
        var stored = OfflineState.Read<CommunityActions.LocalCounts>(fresh, CommunityActions.Slot);
        Assert.Equal(3u, stored.ProfileReasons[2]);
        Assert.Equal(1u, stored.ReportReasons[3]);
        Assert.Equal(1u, stored.ChatChannels[1]);
        var raw = fresh.Data.StrAttrs.Single(x => x.Gid == OfflineState.ServerGroup && x.Sid == CommunityActions.Slot).Val;
        Assert.DoesNotContain(peer.Uid.ToString(), raw);
        Assert.DoesNotContain("private", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("chat-text", raw);
        Assert.DoesNotContain("private", LocalFeedback.Summary(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Changing_language_retains_valid_settings_and_a_delayed_notification_cannot_undo_a_reset()
    {
        var oldRoot = ConfigManager.Config.Path.ResourcePath;
        try
        {
            ConfigManager.Config.Path.ResourcePath = folder.FullName;
            Directory.CreateDirectory(Path.Combine(folder.FullName, "setting"));
            File.WriteAllText(Path.Combine(folder.FullName, "setting/card_switch_voices.json"),
                """[{"CardName":8,"Domestic":[1,2],"Oversea":[2,1,3,4]}]""");
            bool Change(string input) => LocalFeedback.ChangeLanguage(owner, ParseDiagnostic(input));
            Assert.True(Change("""{"nType":4,"sLan":"zh_CN"}"""));
            Assert.True(Change("""{"nType":3,"sLan":"Japanese"}"""));
            Assert.False(Change("""{"nType":3,"sLan":"zh_CN"}"""));
            Assert.False(Change("""{"nType":5,"sLan":"English(US)","sEx":9}"""));
            Assert.False(Change("""{"nType":4,"sLan":"private text"}"""));
            Assert.True(Change("""{"nType":5,"sLan":"Japanese","sEx":8}"""));
            Assert.Equal(2u, owner.Data.Attrs.Single(a => a.Gid == 136 && a.Sid == 8).Val);
            RewardGrant.GetOrCreateAttr(owner, 136, 8).Val = 0;
            Assert.True(Change("""{"nType":5,"sLan":"Chinese","sEx":8}"""));
            Assert.Equal(0u, owner.Data.Attrs.Single(a => a.Gid == 136 && a.Sid == 8).Val);
            DatabaseHelper.SaveDatabaseType(owner.Data);
            var next = Reload(owner);
            LocalFeedback.Restore(next);
            var prefs = OfflineState.Read<LocalFeedback.Preferences>(next, 404);
            Assert.Equal("Japanese", prefs.Voice);
            Assert.Equal("zh_CN", prefs.Text);
            Assert.Contains("Japanese", LocalFeedback.Summary());
            Assert.DoesNotContain("private text", LocalFeedback.Summary());
        }
        finally { ConfigManager.Config.Path.ResourcePath = oldRoot; }
    }

    [Fact]
    public void Questionnaire_receipt_is_local_once_per_mutex_no_grants_and_no_external_status()
    {
        var oldRoot = ConfigManager.Config.Path.ResourcePath;
        try
        {
            ConfigManager.Config.Path.ResourcePath = folder.FullName;
            Directory.CreateDirectory(Path.Combine(folder.FullName, "questionnaire"));
            File.WriteAllText(Path.Combine(folder.FullName, "questionnaire/questionnaire.json"),
                """[{"QuestID":1,"MutexID":10},{"QuestID":2,"MutexID":10},{"QuestID":3,"MutexID":11}]""");
            bool Notify(uint id) => LocalFeedback.NoticeQuestionnaire(owner,
                ParseDiagnostic($$"""{"nId":{{id}},"nTime":1800999999,"other":"private test"}"""));
            Assert.False(Notify(900));
            Assert.True(Notify(1));
            Assert.False(Notify(1));
            Assert.False(Notify(2));
            Assert.True(Notify(3));
            Assert.DoesNotContain(owner.Data.Attrs, a => a.Gid == 57);
            Assert.Empty(owner.InventoryManager.InventoryData.Items);
            Assert.Empty(owner.Data.StrAttrs);
            Assert.Empty(new LocalDiagnostics().ResponseApi("Questionnaire_Finish"));
        }
        finally { ConfigManager.Config.Path.ResourcePath = oldRoot; }
    }

    private sealed class SummarySink(int id) : ICommandSender
    {
        public string Result { get; private set; } = "";
        public int GetSender() => id;
        public ValueTask SendMsg(string msg)
        {
            Result = msg;
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task Local_debug_summary_rechecks_the_manifest_without_toggling_flags_or_running_from_chat()
    {
        var oldRoot = ConfigManager.Config.Path.ResourcePath;
        try
        {
            ConfigManager.Config.Path.ResourcePath = folder.FullName;
            void Write(string name, string json) => File.WriteAllText(Path.Combine(folder.FullName, name), json);
            Write("checks.json", """
                [{"file":"checks.txt"},{"file":"required.txt"},{"file":"shop/test_goods.txt"},
                 {"file":"shop/test_shop_tab.txt"},{"file":"../outside.txt"},{"file":"required.txt"}]
                """);
            Write("required.json", "{}");
            var enabled = ConfigManager.Config.ServerOption.EnableDebug;
            var console = new SummarySink((int)ServerEnum.Console);
            async Task<string> Report(SummarySink output)
            {
                await new CommandDebug().ToggleDebug(new CommandArg("stats", output));
                return output.Result;
            }
            Assert.Contains("1/2", await Report(console));
            Assert.Contains("1 个无效条目", console.Result);
            Assert.Contains("required.json", console.Result);
            Assert.DoesNotContain("outside", console.Result);
            Write("required.json", "[]");
            Assert.Contains("2/2", await Report(console));
            Assert.Contains("2 份可选", console.Result);
            Assert.DoesNotContain("required.json", console.Result);
            Write("required.json", "[{");
            Assert.Contains("1/2", await Report(console));
            Assert.DoesNotContain("required.json", await Report(new SummarySink(owner.Uid)));
            Write("checks.json", "[{");
            Assert.Contains("无法读取", await Report(console));
            Assert.Equal(enabled, ConfigManager.Config.ServerOption.EnableDebug);
        }
        finally { ConfigManager.Config.Path.ResourcePath = oldRoot; }
    }
}
