using MikuSB.GameServer.Server.CallGS;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using static MikuSB.GameServer.Game.Diagnostics.LocalGameMetrics.Counter;

namespace MikuSB.GameServer.Game.Diagnostics;

// Process-wide, fixed-size counters. Never store payloads, client-supplied keys, or player references.
internal static class LocalGameMetrics
{
    internal enum Counter
    {
        Unknown, Malformed,
        Share, ShareResult, DownloadStart, DownloadEnd,
        Dynamic, DynamicEmpty, Characters, Active, DealtDamage,
        Extended, ExtendedEmpty, History, Gamepad, Performance, Frames, Extra,
        Periodic, Leave, Quit, OtherCall, ExitSeconds,
        SurveyClosed, SurveyContinued,
        ArEnter, ArError, ArQuit, GiftOpen, GiftClose, EmojiBlocked, EmojiEnabled, Music, OnlinePerformance,
        Race, Survival, ScoreMode, HideAndSeek, Escape, ChallengeMode, OtherSpectate,
        Room, Cameras, Interactions, Props
    }

    private static readonly long[] Totals = new long[Enum.GetValues<Counter>().Length];
    internal static long Count(Counter key) => Volatile.Read(ref Totals[(int)key]);
    private static void Add(Counter key, long n = 1) => Interlocked.Add(ref Totals[(int)key], n);

    // A recognized one-way message is consumed even if malformed. It can never grant progress.
    internal static bool TryRecord(string api, JsonNode? args)
    {
        var req = args as JsonObject;
        Counter kind;
        try
        {
            kind = api switch
            {
                "DownloadMultMediaLog" => Media(req?["tbLog"]),
                "ExtendFightDynamicLog" => FightDynamic(req?["tbLog"]),
                "ExtendFightLog" => Fight(req?["tbLog"]),
                "CallmeLogic_RecordLog" => Call(req?["tbLog"]),
                "SurveyLogic_WriteLog" => Survey(ScriptRequest.Text(req?["logstr"])),
                "Online_ClientLog" => Client(req),
                "Online_RecordPartySpectateLog" => Spectate(req?["tbLog"]),
                "GirlRoomLog" => GirlRoom(ScriptRequest.Text(req?["sLog"])),
                _ => Unknown
            };
        }
        catch (JsonException) { kind = Malformed; } // The room log embeds a second, independent JSON value.
        catch (InvalidOperationException) { kind = Malformed; } // Invalid Unicode escape on deferred decoding.
        if (kind == Unknown) return false;
        Add(kind);
        return true;
    }

    internal static string Summary() =>
        $"分享{Count(Share)}、附结果{Count(ShareResult)}，邮件下载发起{Count(DownloadStart)}、完成{Count(DownloadEnd)}\n" +
        $"动态战斗非空{Count(Dynamic)}、空表{Count(DynamicEmpty)}，角色{Count(Characters)}、上场{Count(Active)}、造成伤害{Count(DealtDamage)}\n" +
        $"战斗扩展非空{Count(Extended)}、空表{Count(ExtendedEmpty)}，历程{Count(History)}、手柄{Count(Gamepad)}、性能{Count(Performance)}、有帧数据{Count(Frames)}、玩法字段{Count(Extra)}\n" +
        $"陪伴定时{Count(Periodic)}、离开{Count(Leave)}、退游{Count(Quit)}、其他{Count(OtherCall)}，离开及退游合计{Count(ExitSeconds)}秒\n" +
        $"评分窗关闭{Count(SurveyClosed)}、继续{Count(SurveyContinued)}，联机性能{Count(OnlinePerformance)}\n" +
        $"观战竞速{Count(Race)}、生存{Count(Survival)}、积分{Count(ScoreMode)}、躲猫猫{Count(HideAndSeek)}、漏洞逃脱{Count(Escape)}、漏洞挑战{Count(ChallengeMode)}、其他{Count(OtherSpectate)}\n" +
        $"AR进入{Count(ArEnter)}、非零码{Count(ArError)}、退出{Count(ArQuit)}，推荐开/关{Count(GiftOpen)}/{Count(GiftClose)}，表情屏蔽/取消{Count(EmojiBlocked)}/{Count(EmojiEnabled)}，切曲{Count(Music)}\n" +
        $"互动房间{Count(Room)}次，机位{Count(Cameras)}、交互{Count(Interactions)}、道具使用{Count(Props)}，各类格式异常共{Count(Malformed)}";

    private static double Number(JsonNode? node)
    {
        if (node is not JsonValue v) return double.NaN;
        if (v.TryGetValue<double>(out var d)) return double.IsFinite(d) ? d : double.NaN;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<uint>(out var u)) return u;
        if (v.TryGetValue<long>(out var l)) return l;
        return double.NaN;
    }

    private static bool IsText(JsonNode? node) => node?.GetValueKind() == JsonValueKind.String;
    private static bool IsId(JsonNode? node) => node?.GetValueKind() is JsonValueKind.Number or JsonValueKind.String;
    private static bool Digits(ReadOnlySpan<char> s) => !s.IsEmpty && !s.ContainsAnyExceptInRange('0', '9');

    private static bool Parts(ReadOnlySpan<char> text, int expected)
    {
        if (text.Length > 128) return false;
        foreach (var range in text.Split('-'))
            if (!Digits(text[range]) || --expected < 0) return false;
        return expected == 0;
    }

    private static Counter Media(JsonNode? node)
    {
        if (node is not JsonObject { Count: 1 } obj) return Malformed;
        if (obj["MailDownload"] is JsonArray { Count: 3 } mail && IsId(mail[0]) && IsText(mail[1]))
            return Number(mail[2]) switch { 1 => DownloadStart, 2 => DownloadEnd, _ => Malformed };
        if (obj["Share"] is JsonArray { Count: 5 } share && IsId(share[0]) && IsText(share[1]) &&
            ScriptRequest.Text(share[2]) is { } result && IsText(share[3]) &&
            Number(share[4]) is 0 or 1 or 2 or 3 or 4 or 5 or 6 or 7)
        {
            if (result is not ("" or "NULL")) Add(ShareResult);
            return Share;
        }
        return Malformed;
    }

    private static Counter FightDynamic(JsonNode? node)
    {
        // LaunchLog.LogFightDynamic fills i+1 for each slot it finds. Holes can encode as nulls or keyed tables.
        if (node is JsonArray { Count: 0 } or JsonObject { Count: 0 }) return DynamicEmpty;
        if (node is not (JsonArray { Count: <= 3 } or JsonObject { Count: <= 3 })) return Malformed;
        int total = 0, active = 0, damage = 0;
        for (int i = 0; i < 3; i++)
        {
            var row = node is JsonArray slots ? i < slots.Count ? slots[i] : null :
                node[i switch { 0 => "1", 1 => "2", _ => "3" }];
            if (row == null) continue;
            if (row is not JsonArray { Count: 18 } fields ||
                fields.Any(f => f?.GetValueKind() != JsonValueKind.Number)) return Malformed;
            var effectiveDamage = Number(fields[11]);
            var timeOnScreen = Number(fields[12]);
            if (!(effectiveDamage >= 0 && timeOnScreen >= 0)) return Malformed;
            total++;
            if (timeOnScreen > 0) active++;
            if (effectiveDamage > 0) damage++;
        }
        if (total == 0 || node is JsonObject map && map.Count != total) return Malformed;
        Add(Characters, total);
        Add(Active, active);
        Add(DealtDamage, damage);
        return Dynamic;
    }

    private static bool IsPerformance(JsonNode? node) =>
        node is JsonArray { Count: 7 } fields && fields.All(IsText);

    private static Counter Fight(JsonNode? node)
    {
        if (node is JsonArray { Count: 0 } or JsonObject { Count: 0 }) return ExtendedEmpty;
        if (node is not JsonObject { Count: <= 12 } data) return Malformed;
        int history = 0, pad = 0, perf = 0, fps = 0, extra = 0;
        foreach (var (key, value) in data)
        {
            switch (key)
            {
                case "FightHistory" when value is JsonArray { Count: 5 } h && Number(h[0]) >= 0 &&
                    IsId(h[1]) && IsText(h[2]) && IsText(h[3]) && Number(h[4]) is 0 or 1:
                    history++;
                    if (Number(h[4]) == 1) pad++;
                    break;
                case "LevelPerformance" when IsPerformance(value):
                    perf++;
                    if (ScriptRequest.Text(value![2]) is { Length: > 0 } detail && detail != "NULL") fps++;
                    break;
                case "LevelFinish" when value is JsonArray { Count: 36 }:
                case "SimpleDefenseLevel" when value is JsonArray { Count: 12 }:
                case "DefenseLevel" when value is JsonArray { Count: 10 }:
                case "FarmWarLevel" when value is JsonArray { Count: 14 }:
                case "MonsterFight" when value is JsonArray { Count: 12 } || ScriptRequest.Text(value) == "NULL":
                case "VircaptureMonster" when value is JsonArray { Count: 7 }:
                case "RogueScoreLevelEx" or "DonoDuelRogueRoom" when value is JsonArray { Count: 9 }:
                case "FightRecont" when value is JsonArray { Count: 0 or 23 } or JsonObject { Count: 0 }:
                    extra++;
                    break;
                default:
                    return Malformed;
            }
        }
        if (history != 0) Add(History);
        if (pad != 0) Add(Gamepad);
        if (perf != 0) Add(Performance);
        if (fps != 0) Add(Frames);
        if (extra != 0) Add(Extra, extra);
        return Extended;
    }

    private static Counter Call(JsonNode? node)
    {
        if (node is not JsonArray { Count: 7 } fields || !Parts(ScriptRequest.Text(fields[0]), 4) ||
            Number(fields[3]) is not (1 or 2) || !IsText(fields[4]) || !Parts(ScriptRequest.Text(fields[5]), 2) ||
            Number(fields[6]) is not (1 or 2)) return Malformed;
        var seconds = Number(fields[2]);
        if (!(seconds >= 0 && seconds <= uint.MaxValue && seconds == Math.Truncate(seconds))) return Malformed;
        var kind = Number(fields[1]) switch { 0 => OtherCall, 1 => Periodic, 2 => Leave, 3 => Quit, _ => Malformed };
        // Every heartbeat reports time since entry. Adding those durations would count the same time repeatedly.
        if (kind is Leave or Quit) Add(ExitSeconds, (long)seconds);
        return kind;
    }

    private static Counter Survey(ReadOnlySpan<char> text)
    {
        Span<Range> parts = stackalloc Range[6];
        if (text.Length > 128 || text.Split(parts, '|') != 5 ||
            text[parts[0]] is not ("Chapter" or "Gacha" or "Online" or "RBreak") ||
            !Digits(text[parts[1]])) return Malformed;
        var step = text[parts[2]];
        var detail = text[parts[3]];
        var action = text[parts[4]];
        if (step is "1" && detail is "0" && action is "1") return SurveyClosed;
        // The destination can imply a score range. Merge both destinations and discard the whole selection history.
        if (step is not "2" || action is not ("2" or "3") || detail is not ['{', .., '}']) return Malformed;
        int fields = 0;
        var list = detail[1..^1];
        foreach (var range in list.Split(','))
        {
            var item = list[range];
            if (item is not (['-','1'] or [>= '1' and <= '5'])) return Malformed;
            fields++;
        }
        return fields == 3 ? SurveyContinued : Malformed;
    }

    private static Counter Client(JsonObject? req)
    {
        if (req is not { Count: 1 }) return Malformed;
        if (req["AREnter"] is JsonArray { Count: 4 } ar && Parts(ScriptRequest.Text(ar[0]), 4) &&
            double.IsFinite(Number(ar[1])) && IsText(ar[2]) && IsText(ar[3]))
        {
            if (Number(ar[1]) != 0) Add(ArError);
            return ArEnter;
        }
        if (req["ARQuit"] is JsonArray { Count: 4 } quit && Parts(ScriptRequest.Text(quit[0]), 4) &&
            Number(quit[1]) >= 0 && Number(quit[2]) >= 0 && IsText(quit[3])) return ArQuit;
        if (req["GiftboxSuggest"] is JsonArray { Count: 5 } gift && IsId(gift[0]) &&
            Number(gift[2]) >= 0 && Number(gift[3]) >= 0 && Number(gift[4]) >= 0)
            return Number(gift[1]) switch { 1 => GiftOpen, 2 => GiftClose, _ => Malformed };
        if (req["ShieldEmoji"] is JsonArray { Count: 1 } emoji)
            return Number(emoji[0]) switch { 1 => EmojiBlocked, 2 => EmojiEnabled, _ => Malformed };
        if (req["ChangeMainScene"] is JsonArray { Count: 3 } scene && Number(scene[0]) == 2 &&
            Number(scene[1]) > 0 && IsId(scene[2])) return Music;
        return IsPerformance(req["LevelPerformance"]) ? OnlinePerformance : Malformed;
    }

    private static Counter Spectate(JsonNode? node)
    {
        if (node is not JsonArray { Count: 2 } fields || ScriptRequest.Text(fields[1]) is not { } tag ||
            !Parts(tag, 3)) return Malformed;
        var levelType = Number(fields[0]);
        if (!(levelType > 0 && levelType <= uint.MaxValue && levelType == Math.Truncate(levelType))) return Malformed;
        // Only the final component is a WPGameConfig.LevelType. The other two are activity and map IDs.
        if (levelType != 107) return OtherSpectate;
        return tag.AsSpan(tag.LastIndexOf('-') + 1) switch
        {
            "1" => Race, "2" => Survival, "3" => ScoreMode, "4" => HideAndSeek,
            "5" => Escape, "6" => ChallengeMode, _ => OtherSpectate
        };
    }

    private static Counter GirlRoom(string? text)
    {
        // Camera actions are JSON. A socket, scenario or action name inside it can itself contain a pipe.
        Span<Range> parts = stackalloc Range[4];
        if (text is not { Length: <= 16384 } || text.AsSpan().Split(parts, '|') != 4) return Malformed;
        var log = text.AsSpan();
        var last = log.LastIndexOf('|');
        if (last <= parts[3].Start.Value || !Parts(log[parts[0]], 4) || !Parts(log[parts[1]], 4) ||
            (!log[parts[2]].IsEmpty && !Parts(log[parts[2]], 4))) return Malformed;

        long props = 0, actions = 0;
        int cameras = 0;
        var propLog = log[(last + 1)..];
        if (propLog is not "NULL")
        {
            foreach (var range in propLog.Split(','))
            {
                var pair = propLog[range];
                var dash = pair.IndexOf('-');
                if (dash <= 0 || !Digits(pair[..dash]) ||
                    !uint.TryParse(pair[(dash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var uses) ||
                    uses == 0) return Malformed;
                props += uses;
            }
        }
        using var doc = JsonDocument.Parse(text.AsMemory()[parts[3].Start..last], new JsonDocumentOptions
            { MaxDepth = 3, AllowDuplicateProperties = false });
        var root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Object)
        {
            foreach (var camera in root.EnumerateObject())
            {
                if (!Digits(camera.Name)) return Malformed;
                cameras++;
                if (camera.Value.ValueKind == JsonValueKind.Array && camera.Value.GetArrayLength() == 0) continue;
                if (camera.Value.ValueKind != JsonValueKind.Object) return Malformed;
                foreach (var box in camera.Value.EnumerateObject())
                {
                    // AddBoxLog accepts both numeric IDs and named actions such as Story, Egg and MusicQTE.
                    if (string.IsNullOrWhiteSpace(box.Name) || box.Value.ValueKind != JsonValueKind.Number ||
                        !box.Value.TryGetUInt32(out var taps) || taps == 0) return Malformed;
                    actions += taps;
                }
            }
        }
        else if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() != 0) return Malformed;
        Add(Cameras, cameras);
        Add(Interactions, actions);
        Add(Props, props);
        return Room;
    }
}
