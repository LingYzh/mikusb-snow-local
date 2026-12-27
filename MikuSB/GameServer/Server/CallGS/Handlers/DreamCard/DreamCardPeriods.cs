using MikuSB.GameServer.Game.Festival;
using MikuSB.GameServer.Game.Player;
using static MikuSB.GameServer.Game.Festival.FestivalData;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.DreamCard;

// The twelve challenge IDs and four endless IDs are disjoint. Scores, unlocks and
// task rewards already have distinct keys. Only the live board (62/1..604) is shared.
internal static class DreamCardPeriods
{
    private const uint Slot = 521;
    private sealed class Boards
    {
        public uint Default { get; set; }
        public Dictionary<uint, Dictionary<uint, string>> Stored { get; set; } = [];
    }

    private sealed record Period(uint Id, long Start, long End, uint[] Challenges, uint Endless);

    private static readonly Period[] Config = (
        from c in Rows("dlc/DreamCard/chall_time")
        join e in Rows("dlc/DreamCard/endless") on Timestamp(c["StartTime"]) equals Timestamp(e["StartTime"])
        let challenges = c["ChallengeID"].Ids()
        where c.U("ChallTimeID") > 0 && e.U("EndlessID") > 0 && challenges.Length == 3
              && Timestamp(c["EndTime"]) == Timestamp(e["EndTime"])
              && challenges.All(id => DreamCardActions.Level(id, 2, 1) != null)
        orderby Timestamp(c["StartTime"])
        select new Period(c.U("ChallTimeID"), Timestamp(c["StartTime"]), Timestamp(c["EndTime"]), challenges, e.U("EndlessID"))
    ).ToArray();

    private static Period? Of(uint id) => Config.FirstOrDefault(c => c.Id == id);

    internal static JsonObject? Open(FestivalPlayer p, JsonObject? request, long now)
    {
        var current = Of(p.Get(152, 0));
        var latest = Config.LastOrDefault(c => c.Start <= now);
        if (latest == null) return null;
        var raw = p.Str(62, 601);
        var archive = string.IsNullOrWhiteSpace(raw) || raw == "null" ? null : ScriptRequest.Parse(raw);
        var resume = archive == null ? null : Config.FirstOrDefault(c => c.Endless == archive.U("LevelId"));
        var active = resume ?? current ?? latest;
        var selected = active;
        // Old clients could save e.g. endless 101 while FestivalLogin filled period 4.
        // Remember that original default, then resume the board by its actual level.
        if (request?.ContainsKey("nOfflinePeriod") != true && resume != null && current != null &&
            resume != current && p.Str(OfflineState.ServerGroup, Slot) == null)
            OfflineState.Write(p.Player, Slot, new Boards { Default = current.Id });
        if (request != null && request.ContainsKey("nOfflinePeriod"))
        {
            if (request["nOfflinePeriod"] is not JsonValue v || !v.TryGetValue<uint>(out var id)) return null;
            var storage = OfflineState.ReadLedger<Boards>(p.Player, Slot);
            var target = id > 0 ? Of(id) : Of(storage.Default) ?? current ?? latest;
            if (target == null || target.Start > now) return null;

            if (target != active)
            {
                // Do not discard an unknown legacy board or restore a board under the wrong ID.
                if (!string.IsNullOrWhiteSpace(raw) && raw != "null" && resume == null) return null;
                var prior = p.Player.Data.StrAttrs.Where(x => x.Gid == 62 && x.Sid is >= 1 and <= 604 && x.Val != "null")
                    .ToDictionary(x => x.Sid, x => x.Val);
                if (prior.Keys.Any(k => k != 604) && resume == null) return null;
                var next = storage.Stored.GetValueOrDefault(target.Id) ?? [];
                if (next.Keys.Any(k => k != 604) && (next.Keys.Any(k => k is < 1 or > 604) ||
                    !next.TryGetValue(601, out var summary) || ScriptRequest.Parse(summary).U("LevelId") != target.Endless)) return null;

                if (storage.Default == 0) storage.Default = (current ?? active).Id;
                if (prior.Count > 0) storage.Stored[active.Id] = prior;
                storage.Stored.Remove(target.Id);
                foreach (var key in prior.Keys.Except(next.Keys)) p.Text(62, key, "null");
                foreach (var (key, value) in next) p.Text(62, key, value);
                OfflineState.Write(p.Player, Slot, storage);
                if (OfflineState.Read<FestivalRun>(p.Player, DreamCardActions.Slot).Mode is 2 or 3)
                    OfflineState.Clear(p.Player, DreamCardActions.Slot);
                selected = target;
            }
            // If the first callback went missing, an explicit retry also resyncs cleared cells.
            foreach (var row in p.Player.Data.StrAttrs)
                if (row.Gid == 62 && row.Sid is >= 1 and <= 604)
                    p.Sync.CustomStr[p.Player.ToShiftedAttrKey(row.Gid, row.Sid)] = row.Val;
        }

        p.Set(152, 0, selected.Id);
        return new JsonObject
        {
            ["nId"] = selected.Id, ["nEndless"] = selected.Endless, ["nStartTime"] = selected.Start,
            ["nEndTime"] = Math.Max(selected.End, 2082657600L)
        };
    }

    internal static bool Matches(FestivalPlayer p, uint mode, uint level)
    {
        var period = Of(p.Get(152, 0));
        return period == null || mode switch
        {
            2 => period.Challenges.Contains(level),
            3 => period.Endless == level,
            _ => true
        };
    }

    internal static bool LegacyBoard(FestivalPlayer p, uint level)
    {
        if (p.Str(OfflineState.ServerGroup, Slot) != null) return false;
        var summary = p.Str(62, 601);
        return string.IsNullOrEmpty(summary) || summary == "null" || ScriptRequest.Parse(summary).U("LevelId") == level;
    }

    internal static bool CanWrite(FestivalPlayer p, JsonObject row)
    {
        if (row.ContainsKey("nOfflinePeriod") && (ScriptRequest.UInt(row["nOfflinePeriod"]) is not (> 0 and var period)
            || period != p.Get(152, 0))) return false;
        if (row.ContainsKey("nOfflineSeed"))
        {
            var run = OfflineState.Read<FestivalRun>(p.Player, DreamCardActions.Slot);
            if (run.Mode != 3 || run.Result != null || run.Seed == 0 || run.Seed != ScriptRequest.UInt(row["nOfflineSeed"]) ||
                !Matches(p, run.Mode, run.Id)) return false;
        }
        return true;
    }
}
