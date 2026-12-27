using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Exploration.ExplorationTables;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Repression;

[CallGSApi("Repression_ChangeFormation")]
[CallGSApi("Repression_Chapter_Difficult_Select")]
[CallGSApi("Repression_Chapter_EnterLevel")]
[CallGSApi("Repression_Chapter_FirstEnter")]
[CallGSApi("Repression_Chapter_LevelFail")]
[CallGSApi("Repression_Chapter_LevelScoreSelect")]
[CallGSApi("Repression_Chapter_ResetLevel")]
[CallGSApi("Repression_Chapter_STAR_AWARD")]
[CallGSApi("Repression_Chapter_LevelSettlement", Settlement = true)]
internal sealed class RepressionActions : ExplorationAction
{
    private const uint G = 31, Slot = 226;
    private const uint KeySlot = 228, KeySid = 12 * 2 + 1;
    private const string Dir = "dlc/Repression/";
    private static readonly ExplorationCache<ILookup<uint, JsonObject>> Chapters = new(() =>
        Rows(Dir + "chapter").ToLookup(x => x.U("AID")));
    private static readonly ExplorationCache<ILookup<string, JsonObject>> Missions = new(() =>
        Rows("dlc/dlc_mission").Where(m => m["ConditionGoto"]?.ToString() == "Repression_Chapter.GoToRepression")
            .ToLookup(m => TimeText(m["StartTime"]).Trim('[', ']')));
    private static uint Offset(JsonObject chapter) => (chapter.U("Difficult") - 1) * 10 + chapter.U("ID") - 1;

    internal static uint Season(Expedition e) =>
        Chapters.Value.Contains(e.Get(G, 1)) ? e.Get(G, 1) : Latest(Dir + "opentime", "OpenTime").U("AID");

    private sealed class Keys
    {
        public uint Season { get; set; }
        public uint Day { get; set; }
        public uint Issued { get; set; }
    }

    // TxtTutorialRepression2: three keys per day, at most 36 issued in a season.
    // A legacy save may already hold keys or have paid for completed stages.
    internal static void RefreshTickets(Expedition e)
    {
        var season = e.Get(G, 1);
        if (season == 0 || !Chapters.Value.Contains(season)) return;
        var today = OfflineActivityState.SignDayNow();
        var keys = OfflineState.Read<Keys>(e.Player, KeySlot);
        if (keys.Season != season) keys = new Keys { Season = season };
        if (keys.Day >= today) return;
        var balance = e.Get(1, KeySid);
        if (keys.Day == 0)
        {
            var cleared = Chapters.Value[season].SelectMany(c => c["Level"].Numbers()).Distinct()
                .Count(id => e.Get(22, id) != 0);
            keys.Issued = (uint)Math.Min(36L, (long)balance + cleared);
            RecordMissions(e);
        }
        var days = keys.Day == 0 ? (balance == 0 ? 1u : 0u) : today - keys.Day;
        var issued = Math.Max(balance, keys.Issued);
        var add = (uint)Math.Min(Math.Max(0L, 36L - issued), 3L * days);
        if (add > 0) e.Add(1, KeySid, add);
        keys.Issued = issued + add;
        keys.Day = today;
        OfflineState.Write(e.Player, KeySlot, keys);
    }

    // GetMaxUnlockDiff checks the fifth LevelSort entry (the front), never the optional stages.
    private static bool DifficultyOpen(Expedition e, IEnumerable<JsonObject> chapters, uint difficulty) =>
        chapters.Where(c => c.U("Difficult") < difficulty)
            .All(c => c["LevelSort"].At(4).U() is > 0 and var id && e.Get(22, id) != 0);

    private static bool Conflicts(Expedition e, IEnumerable<JsonObject> chapters, JsonObject current, uint[] slots)
    {
        var selected = slots.Where(n => n != 0).ToHashSet();
        if (selected.Count == 0) return false;
        foreach (var chapter in chapters)
        {
            if (chapter.U("Difficult") != current.U("Difficult") || chapter.U("ID") == current.U("ID")) continue;
            var sid = 200 + Offset(chapter) * 15;
            for (uint i = 0; i < 15; i++)
                if (selected.Contains(e.Get(G, sid + i))) return true;
        }
        return false;
    }

    internal override async Task<JsonNode> Run(Expedition e, string api, JsonObject p, JsonNode? raw)
    {
        e.Index();
        var season = Season(e);
        var chapters = Chapters.Value[season];
        if (season == 0 || !chapters.Any()) return Bad();
        e.Set(G, 1, season);
        var id = p.U("nID");
        switch (api)
        {
            case "Repression_Chapter_FirstEnter":
                RefreshTickets(e);
                e.Set(G, 6, season);
                return new JsonObject();
            case "Repression_Chapter_Difficult_Select":
                if (!chapters.Any(c => c.U("Difficult") == p.U("nDiff")) ||
                    !DifficultyOpen(e, chapters, p.U("nDiff"))) return Bad();
                e.Max(G, 551, p.U("nDiff"));
                return new JsonObject();
            case "Repression_Chapter_STAR_AWARD":
            {
                var wanted = raw.Numbers().ToHashSet();
                List<uint[]> rows = [];
                var idx = 0;
                foreach (var award in Rows(Dir + "award").Where(x => x.U("Ver") == season).Take(31))
                {
                    var bit = 1u << ++idx;
                    if (!wanted.Contains((uint)idx) || (e.Get(G, 2) & bit) != 0 || e.Get(G, 3) < award.U("Score") ||
                        award["Award"].Items() is not { Length: > 0 } items) continue;
                    e.Set(G, 2, e.Get(G, 2) | bit);
                    rows.AddRange(items);
                }
                return await e.Grant(rows);
            }
            case "Repression_ChangeFormation":
                return Formation(e, chapters, p);
            case "Repression_Chapter_LevelFail":
                return e.Fail(Slot, id);
            case "Repression_Chapter_LevelScoreSelect":
                id = e.Get(G, 11);
                break;
            case "Repression_Chapter_ResetLevel":
                id = p.U("nLevelID");
                break;
        }

        var chapter = chapters.FirstOrDefault(c => c["Level"].Numbers().Contains(id));
        var level = Find(Dir + "level", id);
        if (chapter == null || level == null) return Bad();
        var offset = Offset(chapter);
        var boss = level.U("Type") == 1;
        var teamSid = 200 + offset * 15;
        if (api == "Repression_Chapter_ResetLevel")
        {
            if (!boss || chapter.U("ID") != p.U("nChapterID") || chapter.U("Difficult") != p.U("nDifficult") ||
                !e.Passed(id)) return Bad();
            // Withdrawal removes the garrison and score, not the first-clear payment.
            e.Set(G, 100 + offset, 0);
            for (uint i = 0; i < 15; i++) e.Set(G, teamSid + i, 0);
            if (e.Get(G, 11) == id) ClearCandidate(e);
            if (e.Match(Slot, id) != null) OfflineState.Clear(e.Player, Slot);
            if (OfflineState.Read<SettlementReceipt>(e.Player, Slot + SettlementReceipt.Offset).Request.U("nID") == id)
                OfflineState.Clear(e.Player, Slot + SettlementReceipt.Offset);
            Total(e, chapters);
            return new JsonObject();
        }
        if (api == "Repression_Chapter_LevelScoreSelect")
        {
            if (!boss || p["nType"]?.ToString() is not ("true" or "false" or "1" or "0")) return Bad();
            if (p["nType"].Yes())
            {
                e.Set(G, 100 + offset, e.Get(G, 12));
                for (uint i = 0; i < 15; i++) e.Set(G, teamSid + i, e.Get(G, 13 + i));
            }
            ClearCandidate(e);
            Total(e, chapters);
            return new JsonObject();
        }
        if (api == "Repression_Chapter_EnterLevel")
        {
            if (p.U("nTeamID") == 0 || p.U("nMultiple") > 1) return Bad();
            if (!e.Unlocked(chapter) || !e.Unlocked(level) || !DifficultyOpen(e, chapters, chapter.U("Difficult")))
                return Bad("error.condition_limit");
            var slots = Enumerable.Range(13, 15).Select(s => e.Get(G, (uint)s)).ToArray();
            if (boss && Conflicts(e, chapters, chapter, slots)) return Bad("repression.memlock");
            RefreshTickets(e);
            if (e.Get(22, id) == 0 && e.Get(1, KeySid) == 0) return Bad("repression.ticket_not_enough");
            e.Set(G, 11, 0);
            e.Set(G, 12, 0);
            return e.Begin(Slot, new ExploreRun { Level = id, Chapter = chapter.U("ID"), Team = p.U("nTeamID"),
                Options = boss ? new JsonObject { ["Lineup"] = new JsonArray(slots.Select(n => (JsonNode)n).ToArray()) } : null });
        }
        var run = e.Match(Slot, id, p.U("nSeed"));
        if (run == null || run.Chapter != p.U("nChapterID")) return Bad();
        if (p.ContainsKey("bWin") && !p["bWin"].Yes()) return e.Fail(Slot, id);
        var score = boss ? ExplorationStages.Score(level["Score"], p) : 0;
        if (!score.HasValue) return Bad();
        if (e.Get(22, id) == 0 && !RewardGrant.TryConsumeCash(e.Player, e.Sync, 12, 1))
            return Bad("repression.ticket_not_enough");
        OfflineState.Clear(e.Player, Slot);
        e.Pass(id, p.U("nStar") & StarMask(level["StarCondition"]));
        if (boss)
        {
            e.Set(G, 11, id);
            e.Set(G, 12, score.Value);
            if (run.Options?["Lineup"] is JsonArray { Count: 15 } lineup)
                for (int i = 0; i < 15; i++) e.Set(G, 13 + (uint)i, lineup[i].U());
            RecordMissions(e);
        }
        else Total(e, chapters);
        return new JsonArray();
    }

    private static void ClearCandidate(Expedition e)
    {
        for (uint sid = 11; sid <= 27; sid++) e.Set(G, sid, 0);
    }

    private static JsonObject Formation(Expedition e, IEnumerable<JsonObject> chapters, JsonObject p)
    {
        if (p["tbFormation"] is not JsonArray { Count: 3 } team) return Bad();
        var id = p.U("nID");
        if (id != 0 && !chapters.Any(c => c["Level"].Numbers().Contains(id))) return Bad();
        var slots = new uint[15];
        HashSet<uint> seen = [];
        for (int i = 0; i < team.Count; i++)
        {
            var card = team[i].At(0).U();
            if (card == 0) continue;
            if (!seen.Add(card)) return Bad();
            var start = i * 5;
            slots[start] = card;
            if (team[i].At(1).Yes())
            {
                if (!chapters.SelectMany(c => c["Level"].Numbers())
                    .Any(x => (id == 0 || x == id) && (Find(Dir + "level", x)?["TrailCard"]).Numbers().Contains(card)))
                    return Bad();
                continue;
            }
            var owned = e.Player.CharacterManager.GetCharacterByGUID(card);
            if (owned == null || owned.WeaponUniqueId == 0) return Bad();
            slots[start + 1] = owned.WeaponUniqueId;
            var pos = start + 2;
            foreach (var (_, value) in owned.SupportSlots.OrderBy(x => x.Key).Take(3)) slots[pos++] = value;
        }
        if (id != 0 && Find(Dir + "level", id).U("Type") == 1 &&
            Conflicts(e, chapters, chapters.First(c => c["Level"].Numbers().Contains(id)), slots))
            return Bad("repression.memlock");
        if (e.Get(G, 11) != 0) ClearCandidate(e);
        for (uint i = 0; i < slots.Length; i++) e.Set(G, 13 + i, slots[i]);
        return new JsonObject();
    }

    private static void Total(Expedition e, IEnumerable<JsonObject> chapters)
    {
        uint score = 0;
        foreach (var chapter in chapters)
        {
            score += e.Get(G, 100 + Offset(chapter));
            foreach (var id in chapter["Level"].Numbers())
            {
                if (e.Get(22, id) == 0 || Find(Dir + "level", id) is not { } row || row.U("Type") != 0) continue;
                score += row["Score"].At(0).U();
            }
        }
        e.Set(G, 3, score);
        RecordMissions(e);
    }

    private static void RecordMissions(Expedition e)
    {
        var season = e.Get(G, 1);
        var start = Find(Dir + "opentime", season, "AID")?["OpenTime"].At(0)?.ToString();
        if (start == null) return;
        foreach (var row in Missions.Value[start])
        {
            var id = row.U("MissionID");
            if ((e.Get(14, id) & 1) != 0) continue;
            uint value;
            if (row.U("Type") == 128 && row["Param"].At(0).U() == 15)
            {
                var levels = row["Param"].At(1).Numbers().Distinct();
                // 65001 repeats 5328. Describe93_1 requires all three difficulty-I fronts.
                if (id == 65001 && season == 3)
                    levels = Chapters.Value[season].Where(c => c.U("Difficult") == 1)
                        .Select(c => c["LevelSort"].At(4).U()).Distinct();
                value = (uint)levels.Count(n => n != 0 && e.Get(22, n) > 0);
            }
            else if (row.U("Type") == 141) value = e.Get(G, 3);
            else continue;
            e.Max(14, id, Math.Min(value, row.U("CheckValue")) << 1);
        }
    }
}
