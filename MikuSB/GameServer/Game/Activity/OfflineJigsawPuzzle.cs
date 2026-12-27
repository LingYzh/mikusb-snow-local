using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using Newtonsoft.Json.Linq;

namespace MikuSB.GameServer.Game.Activity;

internal static class OfflineJigsawPuzzle
{
    private const uint Group = 34;
    private const uint Remainder = 0;
    private const uint GirlFlags = 1;
    private const uint TuningFlags = 3;
    private const uint HelpTimeStart = 10;
    private const uint EnterTimeStart = 51;
    private const uint PiecesStart = 100;
    private const uint Obtained = 1;
    private const uint Placed = 2;

    private static readonly IReadOnlyList<Schedule> Schedules = LoadSchedules();

    public static void AddVigor(PlayerInstance player, NtfSyncPlayer sync, uint vigor)
    {
        if (Schedules.Count == 0)
            return;
        var rules = Schedules[0];
        var keys = RewardGrant.GetOrCreateAttr(player, RewardGrant.CashGroupId, rules.KeyId * 2 + 1);
        var remaining = Schedules.Sum(schedule => ReadPieces(player, schedule).Count(state => state == 0));
        var limit = Math.Min(rules.KeyLimit, (uint)remaining);
        if (keys.Val >= limit)
            return;

        var excess = RewardGrant.GetOrCreateAttr(player, Group, Remainder);
        var total = excess.Val + vigor;
        Set(player, sync, Remainder, total % rules.ExchangeRate);
        var balance = Math.Min(limit, keys.Val + total / rules.ExchangeRate);
        if (balance != keys.Val)
        {
            keys.Val = balance;
            RewardGrant.SyncAttr(player, sync, keys);
        }
    }

    public static async Task<JsonObject> Handle(PlayerInstance player, NtfSyncPlayer sync, string action, JsonElement request)
    {
        var id = Number(request, "nId");
        var scheduleId = Number(request, action is "PutPiece" or "UseHelp" or "GetReward" ? "nActId" : "nId");
        var schedule = Schedules.FirstOrDefault(entry => entry.Id == scheduleId);
        if (schedule is null)
            return Error("error.BadParam");
        var now = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var mask = 1u << (int)schedule.Id;
        var gotGirl = (Read(player, GirlFlags) & mask) != 0;
        if (action == "GetGirl")
        {
            if (gotGirl)
                return Error("ui.TxtReceived");
            var template = GameResourceTemplateId.FromGdpl(schedule.Girl);
            if (!player.CharacterManager.CharacterData.Characters.Any(girl => girl.TemplateId == template && girl.Expiration == 0))
                await RewardGrant.GrantAsync(player, sync, schedule.Girl);
            Set(player, sync, GirlFlags, Read(player, GirlFlags) | mask);
            RewardGrant.Save(player);
            return new JsonObject { ["nId"] = schedule.Id, ["tbGirl"] = JsonSerializer.SerializeToNode(schedule.Girl) };
        }

        if (!gotGirl)
            return Error("error.BadParam");

        var states = ReadPieces(player, schedule);
        if (action == "GetPiece")
        {
            var phase = Number(request, "nStage");
            var count = Number(request, "nNum");
            // Drawing twice is valid only after the client saw the first batch.
            // Old clients omitted nDrawn, keep their original request format working.
            if (request.TryGetProperty("nDrawn", out var drawn) && (drawn.ValueKind != JsonValueKind.Number ||
                !drawn.TryGetUInt32(out var expected) || expected != states.Count(s => s != 0)))
                return Error("error.BadParam");
            if (Number(request, "nActivityId") != schedule.ActivityId || phase == 0 || phase > schedule.Phases.Length ||
                count == 0 || count > schedule.MaxDraw)
                return Error("error.BadParam");
            var entered = Read(player, EnterTimeStart + schedule.Id);
            var phaseStart = OfflineActivityState.StartUnix + (entered is > 0 and < OfflineActivityState.StartUnix
                ? 0 : schedule.PhaseDelays[phase - 1]);
            if (now < phaseStart || schedule.Phases.Take((int)phase - 1).Any(pieces => pieces.Any(piece => states[piece - 1] == 0)))
                return Error("ui.TxtLockTime");

            var remaining = schedule.Phases[phase - 1].Where(piece => states[piece - 1] == 0).ToArray();
            if (count > remaining.Length)
                return Error("jigsawpuzzle.jigsawpuzzle_ui5");
            if (!RewardGrant.TryConsumeCash(player, sync, schedule.KeyId, count))
                return Error("jigsawpuzzle.jigsawpuzzle_ui4");

            Random.Shared.Shuffle(remaining);
            var picked = remaining.Take((int)count).ToArray();
            foreach (var piece in picked)
            {
                await RewardGrant.GrantAsync(player, sync, schedule.Pieces[piece - 1]);
                SetPiece(player, sync, schedule.Id, piece, Obtained);
            }
            RewardGrant.Save(player);
            return new JsonObject { ["nId"] = schedule.Id, ["tbGet"] = JsonSerializer.SerializeToNode(picked) };
        }

        if (action is "PutPiece" or "UseHelp")
        {
            if (id == 0 || id > states.Length || states[id - 1] != Obtained)
                return Error("error.BadParam");
            if (action == "UseHelp")
            {
                var helpSid = HelpTimeStart + schedule.Id;
                if (now < Read(player, helpSid) + schedule.HelpInterval)
                    return Error("ui.TxtLockTime");
                Set(player, sync, helpSid, now);
            }
            SetPiece(player, sync, schedule.Id, id, Placed);
            states[id - 1] = Placed;
            RecordProgress(player, sync, schedule, states, mask);
            RewardGrant.Save(player);
            return new JsonObject { ["nId"] = id, ["nActId"] = schedule.Id };
        }

        if (action == "SetActive")
        {
            if (states.Any(state => state != Placed) || (Read(player, TuningFlags) & mask) != 0)
                return Error("error.BadParam");
            Set(player, sync, TuningFlags, Read(player, TuningFlags) | mask);
            RecordProgress(player, sync, schedule, states, mask);
            RewardGrant.Save(player);
            return new JsonObject { ["nId"] = schedule.Id };
        }

        if (action != "GetReward")
            return Error("error.BadParam");

        bool all = request.TryGetProperty("nId", out var task) && task.ValueKind == JsonValueKind.Number &&
                   task.TryGetInt32(out var index) && index == -1;
        if (!all && !schedule.Tasks.Contains(id)) return Error("error.BadParam");
        RecordProgress(player, sync, schedule, states, mask);
        var rewards = new List<uint[]>();
        foreach (var quest in schedule.Tasks)
        {
            if ((all || quest == id) && await OfflineActivityQuests.ClaimQuest(player, sync, quest) is { } granted)
                rewards.AddRange(granted);
        }
        if (sync.Custom.Count > 0)
            RewardGrant.Save(player);
        return new JsonObject { ["tbReward"] = RewardGrant.ToAwardArray(rewards) };
    }

    public static void RecordEntry(PlayerInstance player, JsonElement request)
    {
        var id = Number(request, "nId");
        if (!Schedules.Any(schedule => schedule.Id == id))
            return;
        var attr = RewardGrant.GetOrCreateAttr(player, Group, EnterTimeStart + id);
        if (attr.Val != 0)
            return;
        attr.Val = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        RewardGrant.Save(player);
    }

    private static void RecordProgress(PlayerInstance player, NtfSyncPlayer sync, Schedule schedule, uint[] states, uint mask)
    {
        var phases = schedule.Phases.Select((pieces, index) => (pieces, index))
            .Where(phase => phase.pieces.All(piece => states[piece - 1] == Placed))
            .Select(phase => (uint)phase.index + 1).ToHashSet();
        OfflineActivityQuests.RecordPuzzleProgress(player, sync, schedule.Tasks,
            (uint)states.Count(state => state == Placed), phases, (Read(player, TuningFlags) & mask) != 0);
    }

    private static uint[] ReadPieces(PlayerInstance player, Schedule schedule)
    {
        uint start = PiecesStart + (schedule.Id - 1) * 5;
        var states = new uint[schedule.Pieces.Length];
        for (var offset = 0; offset < states.Length; offset += 10)
        {
            var packed = Read(player, start + (uint)offset / 10);
            for (var bit = 0; bit < 10 && offset + bit < states.Length; bit++)
                states[offset + bit] = (packed >> (bit * 3)) & 7;
        }
        return states;
    }

    private static void SetPiece(PlayerInstance player, NtfSyncPlayer sync, uint schedule, uint piece, uint state)
    {
        var sid = PiecesStart + (schedule - 1) * 5 + (piece - 1) / 10;
        var bit = (int)(((piece - 1) % 10) * 3);
        Set(player, sync, sid, (Read(player, sid) & ~(7u << bit)) | (state << bit));
    }

    private static uint Read(PlayerInstance player, uint sid) =>
        player.Data.Attrs.FirstOrDefault(attr => attr.Gid == Group && attr.Sid == sid)?.Val ?? 0;

    private static void Set(PlayerInstance player, NtfSyncPlayer sync, uint sid, uint value)
    {
        PlayerAttr attr = RewardGrant.GetOrCreateAttr(player, Group, sid);
        if (attr.Val == value)
            return;
        attr.Val = value;
        RewardGrant.SyncAttr(player, sync, attr);
    }

    private static uint Number(JsonElement request, string name) =>
        request.ValueKind == JsonValueKind.Object && request.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetUInt32(out var number) ? number : 0;

    private static JsonObject Error(string key) => new() { ["sErr"] = key };

    private static IReadOnlyList<Schedule> LoadSchedules()
    {
        var activities = GameData.ActivityData.Values.Where(row => row.Class == "jigsaw_puzzle" && OfflineActivityState.IsPublished(row.Id))
            .ToDictionary(row => (row.CustomData1 as JArray)?[0]?.Value<uint>() ?? 0, row => row.Id);
        var path = Path.Combine(OfflineActivityState.ResourceRoot, "activity", "jigsaw_puzzle");
        var scheduleFile = Path.Combine(path, "jigsawpuzzle.json");
        var pieceFile = Path.Combine(path, "jigsawpuzzle_piece.json");
        if (activities.Count == 0 || !File.Exists(scheduleFile) || !File.Exists(pieceFile))
            return [];
        var schedules = JsonSerializer.Deserialize<PuzzleConfig[]>(File.ReadAllBytes(scheduleFile)) ?? [];
        var pieces = JsonSerializer.Deserialize<PieceConfig[]>(File.ReadAllBytes(pieceFile)) ?? [];
        return schedules.Where(row => activities.ContainsKey(row.ScheduleID) && row.ExchangeRate > 0 && row.Multiple is { Length: > 0 })
            .Select(row => new Schedule(row.ScheduleID,
            activities[row.ScheduleID], row.KeyID, row.KeyLimit, row.ExchangeRate, row.HitInterval, row.Multiple.Max(),
            row.RoleID, row.TaskID, row.PhaseTime, row.PhasePiece,
            pieces.Where(piece => piece.ScheduleID == row.ScheduleID).OrderBy(piece => piece.ID).Select(piece => piece.ItemID).ToArray()
        )).ToArray();
    }

    private sealed record Schedule(uint Id, uint ActivityId, uint KeyId, uint KeyLimit, uint ExchangeRate, uint HelpInterval,
        uint MaxDraw, uint[] Girl, uint[] Tasks, uint[] PhaseDelays, uint[][] Phases, uint[][] Pieces);
    private sealed record PuzzleConfig(uint ScheduleID, uint KeyID, uint KeyLimit, uint ExchangeRate, uint HitInterval,
        uint[] Multiple, uint[] RoleID, uint[] TaskID, uint[] PhaseTime, uint[][] PhasePiece);
    private sealed record PieceConfig(uint ScheduleID, uint ID, uint[] ItemID);
}
