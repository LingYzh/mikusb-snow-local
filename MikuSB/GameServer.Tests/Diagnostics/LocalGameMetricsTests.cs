using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Diagnostics;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.GameServer.Server.CallGS.Handlers.Girl;
using MikuSB.GameServer.Server.CallGS.Handlers.Misc;
using MikuSB.GameServer.Server.CallGS.Handlers.OnlineLocal;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;
using static MikuSB.GameServer.Game.Diagnostics.LocalGameMetrics;
using static MikuSB.GameServer.Game.Diagnostics.LocalGameMetrics.Counter;

namespace MikuSB.GameServer.Tests.Diagnostics;

[CollectionDefinition("Process game metrics", DisableParallelization = true)]
public class MetricsCollection;

[Collection("Process game metrics")]
public sealed class LocalGameMetricsTests
{
    private const string MediaApi = "DownloadMultMediaLog", DynamicApi = "ExtendFightDynamicLog",
        FightApi = "ExtendFightLog", CallApi = "CallmeLogic_RecordLog", SurveyApi = "SurveyLogic_WriteLog",
        ClientApi = "Online_ClientLog", SpectateApi = "Online_RecordPartySpectateLog", RoomApi = "GirlRoomLog";

    private static Dictionary<Counter, long> Snapshot() => Enum.GetValues<Counter>().ToDictionary(k => k, Count);

    private static void Check(string api, object? body, params (Counter Key, long Delta)[] changes)
    {
        var before = Snapshot();
        var json = body is string raw ? raw : JsonSerializer.Serialize(body);
        var request = ScriptRequest.ParseNode(json);
        Assert.True(TryRecord(api, request));
        foreach (var (key, delta) in changes) before[key] += delta;
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void MediaAndAccompanimentUseTypeAndFinalDurationOnly()
    {
        Check(MediaApi, new { tbLog = new { Share = new object[] { 998382, "private-channel", "private-sdk", "NULL", 7 } } },
            (Share, 1), (ShareResult, 1));
        Check(MediaApi, new { tbLog = new { Share = new object[] { 0, "NULL", "NULL", "NULL", 0 } } }, (Share, 1));
        Check(MediaApi, new { tbLog = new { MailDownload = new object[] { 998382, "private-name", 1 } } }, (DownloadStart, 1));
        Check(MediaApi, new { tbLog = new { MailDownload = new object[] { 998382, "private-name", 2 } } }, (DownloadEnd, 1));
        object Call(int type, int time) => new { tbLog = new object[] { "1-1-998382-1", type, time, 1, "private-voice", "5-1", 2 } };
        Check(CallApi, Call(1, 120), (Periodic, 1));
        Check(CallApi, Call(1, 240), (Periodic, 1));
        Check(CallApi, Call(2, 270), (Leave, 1), (ExitSeconds, 270));
        Check(CallApi, Call(3, 23), (Quit, 1), (ExitSeconds, 23));
        Check(CallApi, Call(0, 12), (OtherCall, 1));
        Check(CallApi, Call(2, -1), (Malformed, 1));
        Assert.DoesNotContain("private-", Summary());
        Assert.DoesNotContain("998382", Summary());
    }

    [Fact]
    public void DynamicSupportsEmptyAndSparseLuaSlotsWithoutCountingPartialRows()
    {
        double[] row = [0, 0.1, 0, 0, 1, 0, 2, 3, 0, 998382, 0, 90.25, 0.75, 0, 0, 0, 0, 1];
        Check(DynamicApi, new { tbLog = new[] { row, null, new double[18] } },
            (Dynamic, 1), (Characters, 2), (Active, 1), (DealtDamage, 1));
        Check(DynamicApi, new { tbLog = new Dictionary<int, double[]> { [3] = row } },
            (Dynamic, 1), (Characters, 1), (Active, 1), (DealtDamage, 1));
        Check(DynamicApi, new { tbLog = new[] { row, row[..17] } }, (Malformed, 1));
        Check(DynamicApi, new { tbLog = new[] { row, row, row, row } }, (Malformed, 1));
        Check(DynamicApi, new { tbLog = new Dictionary<int, double[]> { [4] = row } }, (Malformed, 1));
        foreach (var empty in new[] { """{"tbLog":{}}""", """{"tbLog":[]}""" })
        {
            Check(DynamicApi, empty, (DynamicEmpty, 1));
            Check(FightApi, empty, (ExtendedEmpty, 1));
        }
    }

    [Fact]
    public void FightClassifiesBaseAndActivitySpecificRecordsWithoutUsingContent()
    {
        object[] history = [5, "998382-1-1", "private-controls", "NULL", 1];
        string[] performance = ["private-device", "private-version", "private-fps", "NULL", "0-1-2", "NULL", "NULL"];
        Check(FightApi, new { tbLog = new { FightHistory = history, LevelPerformance = performance } },
            (Extended, 1), (History, 1), (Gamepad, 1), (Performance, 1), (Frames, 1));
        Check(ClientApi, new { LevelPerformance = performance }, (OnlinePerformance, 1));
        performance[2] = "";
        history[4] = 0;
        Check(FightApi, new { tbLog = new { FightHistory = history, LevelPerformance = performance } },
            (Extended, 1), (History, 1), (Performance, 1));
        Check(FightApi, new { tbLog = new { FightHistory = history, LevelPerformance = false } }, (Malformed, 1));
        foreach (var (field, count) in new Dictionary<string, int>
        {
            ["LevelFinish"] = 36, ["SimpleDefenseLevel"] = 12, ["DefenseLevel"] = 10,
            ["FarmWarLevel"] = 14, ["MonsterFight"] = 12, ["VircaptureMonster"] = 7,
            ["RogueScoreLevelEx"] = 9, ["DonoDuelRogueRoom"] = 9, ["FightRecont"] = 23
        })
        {
            Check(FightApi, new { tbLog = new Dictionary<string, int[]> { [field] = new int[count] } }, (Extended, 1), (Extra, 1));
            Check(FightApi, new { tbLog = new Dictionary<string, int[]> { [field] = new int[count - 1] } }, (Malformed, 1));
        }
        Check(FightApi, new { tbLog = new { MonsterFight = "NULL" } }, (Extended, 1), (Extra, 1));
        Assert.DoesNotContain("private-", Summary());
        Assert.DoesNotContain("998382", Summary());
    }

    [Fact]
    public void RatingButtonsAreIndistinguishableAndNeverSubmitAnswers()
    {
        Check(SurveyApi, new { logstr = "Chapter|13|1|0|1" }, (SurveyClosed, 1));
        Check(SurveyApi, new { logstr = "Gacha|13|2|{1,-1,1}|2" }, (SurveyContinued, 1));
        Check(SurveyApi, new { logstr = "RBreak|12|2|{5,4,3}|3" }, (SurveyContinued, 1));
        Check(SurveyApi, new { logstr = "Online|1|2|{4,-1,4}|3" }, (SurveyContinued, 1));
        foreach (var bad in new[] { "Online|1|2|{}|2", "Gacha|13|1|0|3", "RBreak|3|2|{9,1,2}|2", "Gacha|1|1|0|1|extra" })
            Check(SurveyApi, new { logstr = bad }, (Malformed, 1));
        Assert.DoesNotContain("Gacha", Summary());
        Assert.DoesNotContain("{", Summary());
        Assert.False(TryRecord("Questionnaire_Finish", new JsonObject()));
    }

    [Fact]
    public void ClientAndSpectateKeepOnlyEventCategories()
    {
        Check(ClientApi, new { AREnter = new object[] { "1-1-998382-1", -1, "private-vendor", "private-cpu" } },
            (ArEnter, 1), (ArError, 1));
        Check(ClientApi, new { AREnter = new object[] { "1-1-998382-1", 0, "NULL", "NULL" } }, (ArEnter, 1));
        Check(ClientApi, new { ARQuit = new object[] { "1-1-998382-1", 1, 2, "private-anim" } }, (ArQuit, 1));
        Check(ClientApi, new { GiftboxSuggest = new[] { 998382, 1, 1, 50, 0 } }, (GiftOpen, 1));
        Check(ClientApi, new { GiftboxSuggest = new[] { 998382, 2, 2, 50, 13 } }, (GiftClose, 1));
        Check(ClientApi, new { ShieldEmoji = new[] { 1 } }, (EmojiBlocked, 1));
        Check(ClientApi, new { ShieldEmoji = new[] { 2 } }, (EmojiEnabled, 1));
        Check(ClientApi, new { ChangeMainScene = new[] { 2, 3, 998382 } }, (Music, 1));
        Counter[] modes = [Race, Survival, ScoreMode, HideAndSeek, Escape, ChallengeMode, OtherSpectate];
        for (var i = 0; i < modes.Length; i++)
            Check(SpectateApi, new { tbLog = new object[] { 107, $"106-998382-{i + 1}" } }, (modes[i], 1));
        Check(SpectateApi, new { tbLog = new object[] { 1, "106-998382-1" } }, (OtherSpectate, 1));
        Check(SpectateApi, new { tbLog = new object[] { 107, "106-1" } }, (Malformed, 1));
        Check(ClientApi, new { ShieldEmoji = new[] { 1 }, Message = "private-chat" }, (Malformed, 1));
        Assert.DoesNotContain("private-", Summary());
        Assert.DoesNotContain("998382", Summary());
    }

    [Fact]
    public void RoomReportsCountCamerasTapsAndPropUsesOnlyAfterFullValidation()
    {
        const string prefix = "1-1-998382-1|2-2-998382-1||";
        Check(RoomApi, new { sLog = prefix + """{"17":{"9":3,"11":5},"22":[],"33":{}}|34-2,55-7""" },
            (Room, 1), (Cameras, 3), (Interactions, 8), (Props, 9));
        Check(RoomApi, new { sLog = prefix + """{"9":{"Story":2,"MusicQTE2":3,"private-|socket":1}}|NULL""" },
            (Room, 1), (Cameras, 1), (Interactions, 6));
        Check(RoomApi, new { sLog = prefix + "[]|NULL" }, (Room, 1));
        Check(RoomApi, new { sLog = prefix + "{}|NULL" }, (Room, 1));
        foreach (var bad in new[]
        {
            """{"17":{"9":3,"11":-1}}|34-2""", """{"17":{},"17":{}}|NULL""",
            """{"17":{"9":3}}|34-2,8-x""", """{"17":{"9":3}}|NULL|unexpected""",
            """{"\ud800":{}}|NULL""", """{"17":{"":1}}|NULL""", "[[[[]]]]|NULL", "{}|", "oops|NULL",
            new string(' ', 17000) + "{}|NULL"
        })
            Check(RoomApi, new { sLog = prefix + bad }, (Malformed, 1));
        Assert.DoesNotContain("998382", Summary());
        Assert.DoesNotContain("private-", Summary());
        Assert.InRange(Summary().Length, 80, 400);
    }

    [Fact]
    public void UnknownApisDoNothingAndMalformedKnownMessagesHaveNoOtherEffects()
    {
        var before = Snapshot();
        Assert.False(TryRecord("private-api", null));
        Assert.False(TryRecord("Launch_OnCloseLoadingLog", new JsonObject()));
        Assert.Equal(before, Snapshot());
        foreach (var api in new[] { MediaApi, DynamicApi, FightApi, CallApi, SurveyApi, ClientApi, SpectateApi, RoomApi })
        foreach (var invalid in new[] { "null", "0", "[]", "{}", """{"tbLog":true}""", """{"logstr":"\ud800","sLog":"\udfff"}""" })
            Check(api, invalid, (Malformed, 1));
    }

    [Fact]
    public void ConcurrentWritersDoNotLoseEvents()
    {
        var before = Count(EmojiBlocked);
        Parallel.For(0, 1000, _ => TryRecord(ClientApi, new JsonObject { ["ShieldEmoji"] = new JsonArray(1) }));
        Assert.Equal(before + 1000, Count(EmojiBlocked));
    }

    [Fact]
    public async Task EveryHandlerIsOneWayAndKeepsGameStateUntouched()
    {
        var player = new PlayerInstance(new PlayerGameData());
        var before = JsonSerializer.Serialize(player.Data);
        var initial = Count(Malformed);
        (OfflineActionHandler Handler, string Api)[] routes =
        [
            (new LocalDiagnostics(), MediaApi), (new ExtendFightDynamicLog(), DynamicApi),
            (new ExtendFightLog(), FightApi), (new LocalDiagnostics(), CallApi),
            (new LocalDiagnostics(), SurveyApi), (new OnlineActivity(), ClientApi),
            (new OnlineActivity(), SpectateApi), (new GirlRoomLog(), RoomApi)
        ];
        foreach (var (handler, api) in routes)
        {
            Assert.Empty(handler.ResponseApi(api));
            Assert.Empty(CallGSRouter.FailureCallback(api));
            Assert.Null(CallGSRouter.FindSettlement(api));
            for (int i = 0; i < 2; i++)
            {
                var (payload, sync) = await handler.Execute(player, api, new JsonObject());
                Assert.Null(sync);
                Assert.Empty(payload.AsObject());
            }
        }
        Assert.Equal(initial + routes.Length * 2, Count(Malformed));
        Assert.Equal(before, JsonSerializer.Serialize(player.Data));
        Assert.Equal(2, OnlineActivity.Counts(player).Client);
        Assert.Equal(2, OnlineActivity.Counts(player).Spectate);
        var fresh = new PlayerInstance(new PlayerGameData());
        Assert.Equal(0, OnlineActivity.Counts(fresh).Client);
        Assert.Equal(0, OnlineActivity.Counts(fresh).Spectate);
    }
}
