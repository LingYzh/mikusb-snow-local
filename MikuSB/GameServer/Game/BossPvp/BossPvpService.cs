using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database;
using MikuSB.Database.Inventory;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.Proto;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace MikuSB.GameServer.Game.BossPvp;

internal static class BossPvpService
{
    private const uint GroupId = 51;
    private const uint AttemptGroup = 10012;
    private const uint AttemptSeed = 11;
    private const uint AttemptBoss = 12;
    private const uint AttemptDifficulty = 13;
    private const uint RecordSlot = 520;
    // The result dialog offers replacement only for a lower score with a different party.
    // Its callback carries no team id, so keep the party that actually entered this run.
    private sealed class RunRecord
    {
        public uint Seed { get; init; }
        public uint Boss { get; init; }
        public int Difficulty { get; init; }
        public string[] Party { get; init; } = [];
        public int? Score { get; set; }
        public int Previous { get; set; }
        public double Time { get; set; }
        public bool? Accepted { get; set; }
    }
    private const uint ActivitySubId = 0;
    private const uint ChallengeNumSid = 1;
    private const uint DiffStartId = 10;
    private const uint LevelStartSid = 100;
    private const uint LevelStride = 10;
    private const uint BossLineup1 = 15;
    private const uint BossLineup2 = 16;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static async ValueTask<(object Response, NtfSyncPlayer Sync)> HandleGetOpenIdAsync(PlayerInstance player)
    {
        await EnsureBossLineupsAsync(player);

        var sync = new NtfSyncPlayer();
        var season = GetOpenSeason();
        var seasonId = season?.ID ?? 1u;
        var extra = ExtraBoss(season);

        SetStr(player, ActivitySubId, seasonId.ToString(CultureInfo.InvariantCulture), sync);
        SetStr(player, ChallengeNumSid, GetDailyChallengeNum().ToString(CultureInfo.InvariantCulture), sync);

        if (season != null)
        {
            RefreshRewards(player, sync, season);
            var ids = extra == null ? season.BossIds : [.. season.BossIds, extra.nId];
            for (var index = 0; index < ids.Count; index++)
            {
                var bossLevelId = ids[index];
                EnsureStr(player, DiffStartId + (uint)(index + 1), "0", sync);
                EnsureStr(player, GetBossSid(bossLevelId, 1), EmptySnapshotJson(), sync);
                EnsureStr(player, GetBossSid(bossLevelId, 2), EmptySnapshotJson(), sync);
                EnsureStr(player, GetBossSid(bossLevelId, 3), EmptySnapshotJson(), sync);
                EnsureStr(player, GetBossSid(bossLevelId, 4), "0", sync);
                EnsureStr(player, GetBossSid(bossLevelId, 5), "0", sync);
                EnsureStr(player, GetBossSid(bossLevelId, 6), "0", sync);
                EnsureStr(player, GetBossSid(bossLevelId, 7), "0", sync);
                EnsureStr(player, GetBossSid(bossLevelId, 8), "0", sync);
            }
        }

        DatabaseHelper.MarkDirty(player.Uid);
        var response = new
        {
            nID = seasonId,
            tbOfflineBoss = extra,
            tbTimeCfg = new[]
            {
                new
                {
                    nStartTime = -1,
                    nEndTime = -1
                }
            }
        };

        return (response, sync);
    }

    private static bool ValidDifficulty(uint id, int diff) =>
        GameData.BossPvpBossData.TryGetValue(id, out var boss) && diff > 0 && diff <= boss.BossLevel.Count &&
        boss.BossLevel[diff - 1].Count > 0;

    public static object HandleEnterLevel(PlayerInstance player, string param)
    {
        var request = ScriptRequest.Parse(param);
        var id = ScriptRequest.UInt(request?["nID"]);
        var difficulty = ScriptRequest.UInt(request?["nDifficulty"]);
        if (!ValidDifficulty(id, (int)difficulty) || TryGetPositionDiffSid(id) == null ||
            request!["nLevelID"] != null && ScriptRequest.UInt(request["nLevelID"]) != GameData.BossPvpBossData[id].LevelID)
            return new { sErr = "error.BadParam" };

        var seed = (uint)Random.Shared.Next(1, int.MaxValue);
        RewardGrant.GetOrCreateAttr(player, AttemptGroup, AttemptSeed).Val = seed;
        RewardGrant.GetOrCreateAttr(player, AttemptGroup, AttemptBoss).Val = id;
        RewardGrant.GetOrCreateAttr(player, AttemptGroup, AttemptDifficulty).Val = difficulty;
        OfflineState.Write(player, RecordSlot, new RunRecord
        {
            Seed = seed, Boss = id, Difficulty = (int)difficulty,
            Party = CaptureOfflineLineup(player, ScriptRequest.UInt(request["nTeamID"]))
        });
        DatabaseHelper.SaveDatabaseType(player.Data);
        return new { nSeed = seed, nID = id };
    }

    // Native elapsed time is in tenths of seconds. The longest Type 1 entry
    // in challenge/bosspvp/entries allows 600 seconds. Older packets omit both.
    private static bool ValidTimes(JsonObject request)
    {
        bool Valid(string key, double max) => !request.TryGetPropertyValue(key, out var raw) ||
            raw is JsonValue n && n.TryGetValue<double>(out var value) && double.IsFinite(value) &&
            value >= 0 && value <= max;
        return Valid("nTime", int.MaxValue) && Valid("ResidueTime", 600);
    }

    public static (JsonNode Response, NtfSyncPlayer Sync) FinishAttempt(PlayerInstance player, JsonNode? param, bool won)
    {
        uint Read(uint sid) => player.Data.Attrs.FirstOrDefault(a => a.Gid == AttemptGroup && a.Sid == sid)?.Val ?? 0;
        if (param is not JsonObject request || ScriptRequest.UInt(request["nSeed"]) is not (> 0 and var seed) ||
            seed != Read(AttemptSeed) || ScriptRequest.UInt(request["nID"]) != Read(AttemptBoss) ||
            ScriptRequest.UInt(request["nDiff"]) != Read(AttemptDifficulty))
            return (new JsonObject(), new NtfSyncPlayer());

        if (!ValidTimes(request))
            return (new JsonObject { ["sErr"] = "error.BadParam" }, new NtfSyncPlayer());
        RewardGrant.GetOrCreateAttr(player, AttemptGroup, AttemptSeed).Val = 0;
        var result = won ? HandleSettlement(player, request) : HandleFail(player, request);
        DatabaseHelper.SaveDatabaseType(player.Data);
        return result;
    }

    public static (object Response, NtfSyncPlayer Sync) HandleRecord(PlayerInstance player, string? param)
    {
        var sync = new NtfSyncPlayer();
        var req = ScriptRequest.Parse(param ?? "");
        if (req?["bRecord"] is not JsonValue flag || !flag.TryGetValue<bool>(out var accept) || !ValidTimes(req))
            return (new { bRecord = false }, sync);
        var run = OfflineState.Read<RunRecord>(player, RecordSlot);
        if (run.Score is not int score || run.Party.Length != 3 || run.Seed != ScriptRequest.UInt(req["nSeed"]) ||
            run.Boss != ScriptRequest.UInt(req["nID"]) || run.Difficulty != ScriptRequest.UInt(req["nDiff"]) ||
            TryGetPositionDiffSid(run.Boss) == null)
            return (new { bRecord = false }, sync);
        if (run.Accepted == null)
        {
            run.Accepted = accept && ReadInt(player, GetBossSid(run.Boss, 4)) == run.Previous;
            if (run.Accepted.Value)
                WriteBestRun(player, run.Boss, run.Party, run.Time, score, sync);
            OfflineState.Write(player, RecordSlot, run);
            DatabaseHelper.SaveDatabaseType(player.Data);
        }
        return (new { bRecord = accept && run.Accepted.Value }, sync);
    }

    public static (JsonNode Response, NtfSyncPlayer Sync) HandleSettlement(PlayerInstance player, JsonNode? param)
    {
        var req = param?.Deserialize<SettlementParam>(JsonOptions);
        var sync = new NtfSyncPlayer();
        if (req == null || !ValidDifficulty(req.NId, req.NDiff))
        {
            return (new JsonObject(), sync);
        }

        var totalSid = GetBossSid(req.NId, 7);
        var successSid = GetBossSid(req.NId, 6);
        var diffSid = GetBossSid(req.NId, 8);

        SetStr(player, totalSid, (ReadInt(player, totalSid) + 1).ToString(CultureInfo.InvariantCulture), sync);
        SetStr(player, successSid, (ReadInt(player, successSid) + 1).ToString(CultureInfo.InvariantCulture), sync);

        var clearedDiff = Math.Max(ReadInt(player, diffSid), req.NDiff);
        SetStr(player, diffSid, clearedDiff.ToString(CultureInfo.InvariantCulture), sync);

        var positionSid = TryGetPositionDiffSid(req.NId);
        if (positionSid != null)
        {
            var newPositionDiff = Math.Max(ReadInt(player, positionSid.Value), req.NDiff);
            SetStr(player, positionSid.Value, newPositionDiff.ToString(CultureInfo.InvariantCulture), sync);
        }

        var score = ComputeIntegral(req.NId, req.NDiff, req.ResidueTime);
        var previous = ReadInt(player, GetBossSid(req.NId, 4));
        var run = OfflineState.Read<RunRecord>(player, RecordSlot);
        var matched = run.Seed > 0 && run.Seed == ScriptRequest.UInt(param?["nSeed"]) &&
            run.Boss == req.NId && run.Difficulty == req.NDiff && run.Party.Length == 3;
        if (score > previous)
        {
            var party = matched ? run.Party : CaptureOfflineLineup(player, req.NTeamId);
            WriteBestRun(player, req.NId, party, req.NTime, score, sync);
        }
        else if (matched && score < previous && run.Party.Where((s, i) =>
            s != player.Data.StrAttrs.FirstOrDefault(a => a.Gid == GroupId &&
                a.Sid == GetBossSid(req.NId, (uint)i + 1))?.Val).Any())
        {
            run.Score = score;
            run.Previous = previous;
            run.Time = req.NTime;
            OfflineState.Write(player, RecordSlot, run);
        }

        OfflineActivityQuests.RecordEvent(player, sync, 48, (uint)req.NDiff, 1);
        new OfflineAchievements(player, sync).RecordBoss(req.NId, (uint)req.NDiff, score,
            param?["nExitNum"] is JsonValue exits && exits.TryGetValue<int>(out var exitCount) && exitCount == 0);
        if (GetOpenSeason() is { } season)
            RefreshRewards(player, sync, season);

        return (new JsonObject(), sync);
    }

    public static (JsonNode Response, NtfSyncPlayer Sync) HandleFail(PlayerInstance player, JsonNode? param)
    {
        var req = param?.Deserialize<FailParam>(JsonOptions);
        var sync = new NtfSyncPlayer();
        if (req == null)
        {
            return (new JsonObject(), sync);
        }

        var totalSid = GetBossSid(req.NId, 7);
        SetStr(player, totalSid, (ReadInt(player, totalSid) + 1).ToString(CultureInfo.InvariantCulture), sync);

        return (new JsonObject(), sync);
    }

    public static (object Response, NtfSyncPlayer Sync) HandleMopup(PlayerInstance player, string? param)
    {
        var req = Deserialize<MopupParam>(param);
        var sync = new NtfSyncPlayer();
        if (req == null || !ValidDifficulty(req.NId, req.NDiff) ||
            TryGetPositionDiffSid(req.NId) is not { } position || ReadInt(player, position) <= req.NDiff ||
            req.NDiff != ReadInt(player, GetBossSid(req.NId, 8)) + 1)
        {
            return (new { }, sync);
        }

        var totalSid = GetBossSid(req.NId, 7);
        var successSid = GetBossSid(req.NId, 6);
        var diffSid = GetBossSid(req.NId, 8);

        SetStr(player, totalSid, (ReadInt(player, totalSid) + 1).ToString(CultureInfo.InvariantCulture), sync);
        SetStr(player, successSid, (ReadInt(player, successSid) + 1).ToString(CultureInfo.InvariantCulture), sync);

        var clearedDiff = Math.Max(ReadInt(player, diffSid), req.NDiff);
        SetStr(player, diffSid, clearedDiff.ToString(CultureInfo.InvariantCulture), sync);

        var positionSid = TryGetPositionDiffSid(req.NId);
        if (positionSid != null)
        {
            var newPositionDiff = Math.Max(ReadInt(player, positionSid.Value), req.NDiff + 1);
            SetStr(player, positionSid.Value, newPositionDiff.ToString(CultureInfo.InvariantCulture), sync);
        }

        var score = ComputeIntegral(req.NId, req.NDiff, 0);
        if (score > ReadInt(player, GetBossSid(req.NId, 4)))
        {
            WriteBestRun(player, req.NId, CaptureOfflineLineup(player, 0), 0, score, sync);
        }

        OfflineActivityQuests.RecordEvent(player, sync, 48, (uint)req.NDiff, 1);
        new OfflineAchievements(player, sync).RecordBoss(req.NId, (uint)req.NDiff, score, false);
        if (GetOpenSeason() is { } season)
            RefreshRewards(player, sync, season);
        DatabaseHelper.SaveDatabaseType(player.Data);
        return (new { }, sync);
    }

    private static bool RefreshRewards(PlayerInstance player, NtfSyncPlayer sync, BossPvpBossChallengeExcel season)
    {
        var changed = false;
        foreach (var id in season.tbTaskID)
        {
            // The first parameter is the position in this season, not a boss ID.
            if (OfflineActivityQuests.Parameters(id) is not [var position, var difficulty] ||
                position == 0 || position > season.BossIds.Count)
                continue;
            var boss = season.BossIds[(int)position - 1];
            var cleared = ReadInt(player, GetBossSid(boss, 8));
            if (cleared >= difficulty && ValidDifficulty(boss, cleared))
                changed |= OfflineActivityQuests.RecordGameResult(player, sync, id, 1);
        }
        return changed;
    }

    public static async Task<(JsonObject Response, NtfSyncPlayer Sync)> HandleGetReward(PlayerInstance player, string param)
    {
        var sync = new NtfSyncPlayer();
        var rewards = new List<uint[]>();
        if (GetOpenSeason() is { } season && ScriptRequest.Parse(param)?["tbTaskID"] is JsonArray tasks)
        {
            var changed = RefreshRewards(player, sync, season);
            foreach (var id in tasks.Select(ScriptRequest.UInt).Distinct())
                if (season.tbTaskID.Contains(id) && await OfflineActivityQuests.ClaimQuest(player, sync, id) is { } items)
                    rewards.AddRange(items);
            if (rewards.Count > 0)
                RewardGrant.Save(player);
            else if (changed)
                DatabaseHelper.SaveDatabaseType(player.Data);
        }
        return (new JsonObject { ["tbAward"] = RewardGrant.ToAwardArray(rewards) }, sync);
    }

    private static async ValueTask EnsureBossLineupsAsync(PlayerInstance player)
    {
        var lineups = player.LineupManager.LineupData.LineupInfo;
        var baseLineup = lineups.GetValueOrDefault(1) ?? lineups.Values.FirstOrDefault();
        if (baseLineup == null)
        {
            return;
        }

        if (!lineups.ContainsKey((int)BossLineup1))
        {
            await player.LineupManager.UpdateLineup((int)BossLineup1, baseLineup.Member1, baseLineup.Member2, baseLineup.Member3, true);
        }

        if (!lineups.ContainsKey((int)BossLineup2))
        {
            await player.LineupManager.UpdateLineup((int)BossLineup2, baseLineup.Member1, baseLineup.Member2, baseLineup.Member3, true);
        }
    }

    private static void WriteBestRun(PlayerInstance player, uint bossLevelId, string[] party, double finishTime, int score, NtfSyncPlayer sync)
    {
        for (uint i = 0; i < 3; i++)
            SetStr(player, GetBossSid(bossLevelId, i + 1), party[i], sync);
        SetStr(player, GetBossSid(bossLevelId, 4), score.ToString(CultureInfo.InvariantCulture), sync);
        SetStr(player, GetBossSid(bossLevelId, 5), Math.Max(0, (int)Math.Floor(finishTime)).ToString(CultureInfo.InvariantCulture), sync);
    }

    internal static string[] CaptureOfflineLineup(PlayerInstance player, uint id) =>
        CaptureLineupSnapshots(player, id).Select(row => JsonSerializer.Serialize(row, JsonOptions)).ToArray();

    private static BossPvpRoleSnapshot[] CaptureLineupSnapshots(PlayerInstance player, uint lineupId)
    {
        var lineups = player.LineupManager.LineupData.LineupInfo;
        var lineup = lineups.GetValueOrDefault((int)lineupId)
            ?? lineups.GetValueOrDefault((int)BossLineup1)
            ?? lineups.GetValueOrDefault(1)
            ?? lineups.Values.FirstOrDefault();

        if (lineup == null)
        {
            return [new(), new(), new()];
        }

        return
        [
            CaptureRoleSnapshot(player, lineup.Member1),
            CaptureRoleSnapshot(player, lineup.Member2),
            CaptureRoleSnapshot(player, lineup.Member3)
        ];
    }

    private static BossPvpRoleSnapshot CaptureRoleSnapshot(PlayerInstance player, uint characterGuid)
    {
        if (characterGuid == 0)
        {
            return new BossPvpRoleSnapshot();
        }

        var character = player.CharacterManager.GetCharacterByGUID(characterGuid);
        if (character == null)
        {
            return new BossPvpRoleSnapshot();
        }

        var snapshot = new BossPvpRoleSnapshot
        {
            Role = character.Guid,
            Weapon = character.WeaponUniqueId
        };

        var weapon = player.InventoryManager.GetWeaponItem(character.WeaponUniqueId);
        if (weapon != null)
        {
            snapshot.Wgdpl = BuildWeaponGdpl(weapon);
            snapshot.Wslot = weapon.PartSlots;
        }

        var supports = character.SupportSlots
            .OrderBy(x => x.Key)
            .Select(x => x.Value)
            .Where(x => x != 0)
            .Take(3)
            .ToArray();

        if (supports.Length > 0)
        {
            snapshot.S1 = supports[0];
            snapshot.Sgdpl1 = BuildSupportGdpl(player.InventoryManager.GetSupportCardItem(supports[0]));
        }

        if (supports.Length > 1)
        {
            snapshot.S2 = supports[1];
            snapshot.Sgdpl2 = BuildSupportGdpl(player.InventoryManager.GetSupportCardItem(supports[1]));
        }

        if (supports.Length > 2)
        {
            snapshot.S3 = supports[2];
            snapshot.Sgdpl3 = BuildSupportGdpl(player.InventoryManager.GetSupportCardItem(supports[2]));
        }

        return snapshot;
    }

    private static List<uint> BuildWeaponGdpl(GameWeaponInfo weapon)
    {
        var gdpl = DecodeGdpl(weapon.TemplateId);
        gdpl.Add(weapon.Level);
        gdpl.Add(weapon.Evolue);
        return gdpl;
    }

    private static List<uint> BuildSupportGdpl(GameSupportCardInfo? support)
    {
        if (support == null)
        {
            return [];
        }

        var gdpl = DecodeGdpl(support.TemplateId);
        gdpl.Add(support.Level);
        gdpl.Add(0);
        return gdpl;
    }

    private static List<uint> DecodeGdpl(ulong templateId)
    {
        return
        [
            (uint)(templateId & 0xFFFF),
            (uint)((templateId >> 16) & 0xFFFF),
            (uint)((templateId >> 32) & 0xFFFF),
            (uint)((templateId >> 48) & 0xFFFF)
        ];
    }

    private static int ComputeIntegral(uint bossLevelId, int diff, double residueTime)
    {
        if (!GameData.BossPvpBossData.TryGetValue(bossLevelId, out var boss) || diff <= 0 || diff > boss.BossLevel.Count)
        {
            return 0;
        }

        var info = boss.BossLevel[diff - 1];
        if (info.Count == 0)
        {
            return 0;
        }

        var multiplier = info.Count > 2 ? info[2] : 0;
        var baseScore = info.Count > 3 ? info[3] : 0;
        var residueScore = info.Count > 4 ? info[4] : 0;
        var total = (baseScore + residueScore * Math.Max(0, residueTime)) * multiplier;
        return (int)Math.Floor(total + 0.5);
    }

    private static uint? TryGetPositionDiffSid(uint bossLevelId)
    {
        var season = GetOpenSeason();
        if (season == null)
        {
            return null;
        }

        var index = season.BossIds.FindIndex(x => x == bossLevelId);
        if (index < 0 && ExtraBoss(season)?.nId == bossLevelId) index = season.BossIds.Count;
        return index >= 0 ? DiffStartId + (uint)(index + 1) : null;
    }

    // The offline list keeps both 69 and 247 at their original indices. They
    // share map 518. Map 545 is only present in the later, already closed weeks.
    private sealed record ExtraEntry(uint nId, uint nSource);
    private static ExtraEntry? ExtraBoss(BossPvpBossChallengeExcel? season)
    {
        if (season?.ID != 1 || !GameData.BossPvpBossChallengeData.TryGetValue(130, out var source) ||
            !(ParseBossTime(source.EndTime) <= DateTimeOffset.Now) || !source.BossIds.Contains(258) ||
            !GameData.BossPvpBossData.TryGetValue(258, out var stage) || stage.LevelID != 545 ||
            stage.BossID != 6001406 || season.BossIds.Any(id =>
                GameData.BossPvpBossData.TryGetValue(id, out var row) && row.LevelID == stage.LevelID && row.BossID == stage.BossID))
            return null;
        return new ExtraEntry(stage.ID, source.ID);
    }

    private static BossPvpBossChallengeExcel? GetOpenSeason()
    {
        var now = DateTimeOffset.Now;
        var current = GameData.BossPvpBossChallengeData.Values
            .OrderBy(x => x.ID)
            .FirstOrDefault(x =>
            {
                var startAt = ParseBossTime(x.StartTime);
                var endAt = ParseBossTime(x.EndTime);
                return startAt != null && endAt != null && now >= startAt && now <= endAt;
            });

        return current ?? GameData.BossPvpBossChallengeData.Values.OrderBy(x => x.ID).FirstOrDefault();
    }

    private static uint GetDailyChallengeNum()
    {
        var now = DateTime.Now;
        if (now.Hour < 4)
        {
            now = now.AddHours(-4);
        }

        var week = now.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)now.DayOfWeek;
        return GameData.BossPvpNumData.TryGetValue((uint)week, out var count) ? count.Num : 8;
    }

    private static int ReadInt(PlayerInstance player, uint sid)
    {
        var attr = player.Data.StrAttrs.FirstOrDefault(x => x.Gid == GroupId && x.Sid == sid)?.Val;
        return int.TryParse(attr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;
    }

    private static void EnsureStr(PlayerInstance player, uint sid, string value, NtfSyncPlayer sync)
    {
        var attr = player.Data.StrAttrs.FirstOrDefault(x => x.Gid == GroupId && x.Sid == sid);
        if (attr != null)
        {
            return;
        }

        SetStr(player, sid, value, sync);
    }

    private static void SetStr(PlayerInstance player, uint sid, string value, NtfSyncPlayer sync)
    {
        player.SetStrAttr(GroupId, sid, value);
        sync.CustomStr[player.ToShiftedAttrKey(GroupId, sid)] = value;
    }

    private static uint GetBossSid(uint bossLevelId, uint offset) => (LevelStride * bossLevelId) + LevelStartSid + offset;

    private static string EmptySnapshotJson() => System.Text.Json.JsonSerializer.Serialize(new BossPvpRoleSnapshot(), JsonOptions);

    private static T? Deserialize<T>(string? param)
    {
        if (string.IsNullOrWhiteSpace(param))
        {
            return default;
        }

        return System.Text.Json.JsonSerializer.Deserialize<T>(param, JsonOptions);
    }

    private static DateTimeOffset? ParseBossTime(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var raw = value.Trim().Trim('[', ']');
        if (!DateTime.TryParseExact(raw, "yyyyMMddHHmm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var localTime))
        {
            return null;
        }

        return new DateTimeOffset(localTime);
    }

    private sealed class SettlementParam
    {
        [JsonPropertyName("nID")] public uint NId { get; set; }
        [JsonPropertyName("nDiff")] public int NDiff { get; set; }
        [JsonPropertyName("nTime")] public double NTime { get; set; }
        [JsonPropertyName("ResidueTime")] public double ResidueTime { get; set; }
        [JsonPropertyName("nTeamID")] public uint NTeamId { get; set; }
    }

    private sealed class FailParam
    {
        [JsonPropertyName("nID")] public uint NId { get; set; }
    }

    private sealed class MopupParam
    {
        [JsonPropertyName("nID")] public uint NId { get; set; }
        [JsonPropertyName("nDiff")] public int NDiff { get; set; }
    }

    private sealed class BossPvpRoleSnapshot
    {
        [JsonPropertyName("role")] public uint Role { get; set; }
        [JsonPropertyName("weapon")] public uint Weapon { get; set; }
        [JsonPropertyName("s1")] public uint S1 { get; set; }
        [JsonPropertyName("s2")] public uint S2 { get; set; }
        [JsonPropertyName("s3")] public uint S3 { get; set; }
        [JsonPropertyName("wgdpl")] public List<uint> Wgdpl { get; set; } = [];
        [JsonPropertyName("wslot")] public Dictionary<uint, ulong> Wslot { get; set; } = [];
        [JsonPropertyName("sgdpl1")] public List<uint> Sgdpl1 { get; set; } = [];
        [JsonPropertyName("sgdpl2")] public List<uint> Sgdpl2 { get; set; } = [];
        [JsonPropertyName("sgdpl3")] public List<uint> Sgdpl3 { get; set; } = [];
    }
}
