using MikuSB.GameServer.Game.OnlineLocal;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.GameServer.Server.CallGS.Handlers.OnlineLocal;
using MikuSB.Proto;
using System.Globalization;
using static MikuSB.GameServer.Game.Activity.LocalTables;
using static MikuSB.GameServer.Game.OnlineLocal.OnlineTables;

namespace MikuSB.GameServer.Server.Packet.Recv.OnlineLocal;

// Ranks are a view of this save only. No cross-server position, mail, or rewards are inferred.
internal static class OnlineRanks
{
    private static string Key(uint value) => value.ToString(CultureInfo.InvariantCulture);

    internal static RankList List(PlayerInstance player, string name)
    {
        if (name.Length is 0 or > 96 || name.Any(char.IsControl)) return new RankList();
        var p = new OnlineState(player, null);
        var result = new RankList { RankName = name };
        var uid = Key((uint)player.Uid);
        var team = false;
        uint Read(uint group, uint sid) => uint.TryParse(player.Data.StrAttrs.FirstOrDefault(a =>
            a.Gid == group && a.Sid == sid)?.Val, out var value) ? value : 0;
        var entries = new List<RankList.Types.ListItem>();
        void Add(string member, long score, string info = "")
        {
            if (score <= 0 || member.Length == 0) return;
            entries.Add(new RankList.Types.ListItem
            {
                MemberName = member, Score = (uint)Math.Min(score, uint.MaxValue), Info = info
            });
        }

        if (name.StartsWith("WorldBoss_Rank_", StringComparison.Ordinal))
        {
            var season = Rows(WorldList).FirstOrDefault(row => name == "WorldBoss_Rank_" + row.Number("ReferRank1")
                || name == "WorldBoss_Rank_" + row.Number("ReferRank2"));
            if (season == null) return result;
            team = name == "WorldBoss_Rank_" + season.Number("ReferRank1");
            var records = OnlineLogin.Results(p, season).OrderByDescending(r => r.Score).ThenBy(r => r.Time);
            var seen = new HashSet<string>();
            foreach (var record in records)
            {
                var key = team ? string.Concat(record.Team.Order().Select(v =>
                    v.ToString("D5", CultureInfo.InvariantCulture))) : uid;
                if (seen.Add(key)) Add(key, record.Score, Key(record.Time));
            }
        }
        else if (name == "OnlineBossCoop_Rank" + p.Get(120, 1) &&
                 Row("dlc/onlineboss/timelist", p.Get(120, 1)) is { } period)
        {
            Add(uid, SoloStages.TotalDamage(p, period));
        }
        else if (name.StartsWith("VirCapture_Rank", StringComparison.Ordinal))
        {
            // The active trial keeps one best score and the entry lineup from that same run.
            // Trial 5880 appears in two seasons, so a cleared map alone cannot select a rank.
            var id = p.Get(128, 6);
            var level = Row("dlc/vircapture/trial_timelist", id).Number("TrialId");
            var best = p.Get(128, 7);
            if (name == "VirCapture_Rank" + id && best > 0 && p.Get(22, level) > 0 &&
                Row("dlc/vircapture/trial", level, "ID") != null &&
                player.Data.StrAttrs.FirstOrDefault(a => a.Gid == 57 && a.Sid == 2)?.Val is { } history &&
                ScriptRequest.ParseNode(history).At(0) == best)
                Add(uid, best);
        }
        else if (name == "RichmanGirlFansRank")
        {
            p.Index(118);
            foreach (var candidate in Rows("challenge/chess/chess_richmanawards"))
            {
                var id = candidate.Number("Id");
                if (Row("dlc/richman/def/02_npcs", id) != null) Add(Key(id), p.Get(118, id * 2 + 1));
            }
        }
        else if (name == "RichManLoveEndLike")
        {
            // Only this player's like contributes. A saved flag is a single vote, never a global total.
            p.Index(131);
            foreach (var ending in Rows("dlc/richman_love/def/12_end"))
            {
                var id = ending.Number("id");
                if (id > 0 && p.Get(131, id) > 0 && p.Get(131, 25 + id) > 0) Add(Key(id), 1);
            }
        }
        else if (name.StartsWith("DreamCard_Rank", StringComparison.Ordinal))
        {
            // LuckyRank requests one challenge in the selected period. GetMaxScore uses the best
            // recorded difficulty, not the sum of the scores or the current unfinished run.
            // The selected period can change while previous, uniquely numbered levels
            // still have settled scores. Never project one level onto another period.
            var periods = Rows("dlc/DreamCard/chall_time");
            var level = periods.SelectMany(period => Numbers(period["ChallengeID"])
                .Where(v => name == $"DreamCard_Rank{period.Number("ChallTimeID")}_{v}")).FirstOrDefault();
            if (level != 0 && periods.Count(row => Numbers(row["ChallengeID"]).Contains(level)) != 1)
                return result;
            if (level != 0)
            {
                p.Index(152);
                var best = Rows("dlc/DreamCard/challenge").Where(r => r.Number("ChallengeId") == level)
                    .Select(r => p.Get(152, level * 10 + 4 + r.Number("HardStage"))).DefaultIfEmpty().Max();
                Add(uid, best);
            }
        }
        else if (name.StartsWith("DreamCard_EndlessRank_", StringComparison.Ordinal))
        {
            // Endless saves keep the final total only, without per-build (UP) scores.
            var level = Rows("dlc/DreamCard/endless").Select(r => r.Number("EndlessID"))
                .FirstOrDefault(v => name == $"DreamCard_EndlessRank_{v}");
            if (level != 0) Add(uid, p.Get(152, level * 10 + 5));
        }
        else if (name.StartsWith("SeasonBossChallenge_Rank", StringComparison.Ordinal))
        {
            // SeasonBossLogic.GetTotalIntegral sums the recorded levels of both zones in one term.
            var periods = Rows("challenge/seasonboss/seasonlist").Where(r =>
                r.Number("ActID") == p.Get(18, 1) && r.Number("ReferRank") != 0 &&
                Row("challenge/seasonboss/seasonranktime", r.Number("ReferRank"), "ID") is { } rank &&
                name == "SeasonBossChallenge_Rank" + rank.Number("ReferRank"));
            var levels = periods.SelectMany(row => Numbers(row["LevelList"])).Distinct();
            Add(uid, levels.Sum(level => (long)Read(26, 104 + level * 10)));
        }
        else if (name.StartsWith("BossChallenge_Rank", StringComparison.Ordinal))
        {
            var id = Read(51, 0);
            if (name == "BossChallenge_Rank" + id &&
                Row("challenge/bosspvp/boss_challenge", id, "ID") is { } act)
            {
                var bosses = act.Where(field => field.Key.StartsWith("Boss", StringComparison.Ordinal) &&
                    int.TryParse(field.Key.AsSpan(4), out _)).Select(field => act.Number(field.Key)).Where(v => v > 0);
                Add(uid, bosses.Distinct().Sum(boss => (long)Read(51, 104 + boss * 10)));
            }
        }
        // WorldBossRank assigns distinct lineup places by score, earlier time, then higher numeric ID.
        var ordered = entries.OrderByDescending(r => r.Score).ThenBy(r =>
            uint.TryParse(r.Info, out var time) ? time : 0);
        result.List.AddRange(team
            ? ordered.ThenByDescending(r => ulong.Parse(r.MemberName, CultureInfo.InvariantCulture))
            : ordered.ThenBy(r => r.MemberName, StringComparer.Ordinal));
        return result;
    }

    internal static RankInfo Query(PlayerInstance player, StringArray request)
    {
        var answer = new RankInfo();
        if (request.List.Count is < 1 or > 2) return answer;
        var list = List(player, request.List[0]).List;
        var key = request.List.Count == 2 ? request.List[1] : Key((uint)player.Uid);
        answer.Sum = (uint)list.Count;
        var row = list.FirstOrDefault(r => r.MemberName == key);
        if (row == null) return answer;
        var team = request.List[0].StartsWith("WorldBoss_Rank_", StringComparison.Ordinal) &&
            Rows(WorldList).Any(r => request.List[0] == "WorldBoss_Rank_" + r.Number("ReferRank1"));
        answer.Rank = 1u + (uint)(team ? list.IndexOf(row) : list.Count(r => r.Score > row.Score));
        answer.Score = row.Score;
        answer.Info = row.Info;
        return answer;
    }
}
