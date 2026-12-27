using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Game.Rogue;
using static MikuSB.GameServer.Game.Rogue.RogueData;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Rogue3D;

internal sealed partial class Maze
{
    private List<uint[]> LevelRewards(JsonObject diff, JsonObject[] completed)
    {
        uint Total(string field, uint multiplier = 10000) =>
            (uint)(completed.Sum(r => (long)r.U(field)) * multiplier / 10000);
        var exp = Total("BaseCoin", diff.U("CoinMultiple"));
        var tech = Total("BaseSciencePoint", diff.U("TechnologyMultiple"));
        var activity = Activity;
        var period = Season;
        List<uint[]> rewards = [];
        if (exp > 0 && activity["ExpItem"].Ids() is { Length: 4 } item) rewards.Add([.. item, exp]);
        if (tech > 0 && activity.U("TechCoin") != 0) rewards.Add([activity.U("TechCoin"), tech]);
        if (period?["SeasonDrop"].Ids() is { Length: 4 } ticket)
        {
            var limit = period.U("DaliyDropLimit");
            var n = Math.Min(Total("BaseTicket"), limit - Math.Min(Get(1011), limit));
            if (n > 0)
            {
                rewards.Add([.. ticket, n]);
                Add(1011, n);
            }
        }
        if (period.U("Type") == 1 && Total("BaseKey") is > 0 and var keys)
            rewards.Add([4, 1, 24, 1, keys]);
        return rewards;
    }

    protected override async Task Grant(IReadOnlyList<uint[]> rows)
    {
        List<uint[]> items = [];
        foreach (var row in rows)
        {
            if (row is [var id, var count]) Credit(id, count);
            else if (row is [4, 1, 18, 1, var exp])
            {
                var level = Math.Max(Get(3), 1u);
                var total = (ulong)Get(2) + exp;
                while (Config("server_05_levelaward_list", level, "Level").U("NeedExp") is > 0 and var need && total >= need)
                {
                    if (Config("server_05_levelaward_list", level + 1, "Level") == null)
                    {
                        total = need;
                        break;
                    }
                    level++;
                    total -= need;
                }
                Put(2, (uint)Math.Min(total, uint.MaxValue));
                Put(3, level);
                Progress(Activity, (t, _) => t == 167 ? level : 0, false);
            }
            else items.Add(row);
        }
        if (items.Count > 0) await base.Grant(items);
    }

    private void RecordClear(JsonObject data, uint diff, bool season)
    {
        if ((season ? Season : Activity) is not { } activity) return;
        var mission = Field(data, "tbMission");
        uint Count(int i) => SavedNumber(mission is JsonObject o ? o[i.ToString()] : mission.At(i - 1));
        var buffs = Field(data, "tbBuffs").List();
        var curses = Field(data, "tbCurses").List();
        var members = Field(data, "tbFormat").List();
        var memberCount = members.Count;
        var cards = members.OfType<JsonObject>().Select(member => Cards.Value.GetValueOrDefault(
            Field(member, "card")?.ToString() ?? "")).OfType<JsonObject>().ToArray();
        var knownTeam = cards.Length == memberCount && memberCount > 0;
        var talentId = SavedNumber(Field(data, "talentId"));
        var talent = Config("server_03_talent", talentId, "TalentID");
        var maxSuit = talent?["SuitSkill"].List().LastOrDefault().At(0).Num() ?? 0;
        var effects = buffs.Select(b => Config("server_09_buff", SavedNumber(b.At(0)), "Buffid")).OfType<JsonObject>().ToArray();
        var suits = effects.Where(e => e.U("SuitType") > 0).ToLookup(e => e.U("SuitType"));
        var dangerValue = Field(data, "danger_value");
        var danger = double.TryParse(dangerValue?.ToString(), out var value) && double.IsFinite(value)
            ? Rows(Root + "04_danger").Count(r => r.U("DangerNum") <= value) : 0;
        var personal = buffs.Select(b => b.At(1).Num()).Where(i => i > 0 && i <= memberCount)
            .GroupBy(i => i).Select(g => g.Count()).DefaultIfEmpty().Max();
        Progress(activity, (type, args) => type switch
        {
            169 => SavedNumber(Field(data, "coin")),
            176 => (uint)personal,
            177 => (uint)suits.Count,
            178 when args.Length > 0 => (uint)effects.Count(e => e.U("Quality") == args[0]),
            _ => 0
        }, false);
        Progress(activity, (type, args) => type switch
        {
            159 => Count(8), 160 => Count(9), 163 => Count(6), 168 => Count(2), 186 => Count(11),
            161 when curses.Count == 0 && diff >= args.FirstOrDefault() => 1,
            162 when memberCount > 0 && diff >= args.FirstOrDefault() &&
                Enumerable.Range(1, memberCount).All(i => curses.Any(c => c.At(1).Num() == i)) => 1,
            164 when args.Length == 2 && diff >= args[0] && memberCount == args[1] => 1,
            165 when knownTeam && args.Length == 2 && diff >= args[1] && cards.All(c => c.U("LimitWeapon") == args[0]) => 1,
            >= 170 and <= 173 when args.Length == 0 || args[0] == diff => Count((int)type - 169),
            174 when args.Length == 2 && diff == args[0] && buffs.Count <= args[1] => 1,
            175 when diff >= args.FirstOrDefault() && buffs.All(b => b.At(1).Num() == 0) => 1,
            179 when args.Length == 2 && talentId == args[0] && diff >= args[1] => 1,
            180 when maxSuit != 0 && suits[talent.U("SuitType")].Count() >= maxSuit => 1,
            181 when diff == args.FirstOrDefault() => 1,
            182 when diff >= args.FirstOrDefault() => 1,
            183 when danger > 0 && diff >= 3 && danger == args.FirstOrDefault() => 1,
            184 when danger > 0 && args.Length == 2 && diff >= args[0] && danger <= args[1] => 1,
            185 when diff >= args.FirstOrDefault() && Count(10) == 0 => 1,
            196 when knownTeam && args.Length == 2 && diff == args[1] &&
                cards.Select(c => c.U("LimitWeapon")).Distinct().Count() >= args[0] => 1,
            197 when knownTeam && args.Length == 2 && diff == args[0] && cards.All(c => c.U("Color") <= args[1]) => 1,
            198 when knownTeam && diff == args.FirstOrDefault() && cards.GroupBy(c => c.U("Detail"))
                .Any(g => g.Select(c => c.U("Particular")).Distinct().Count() > 1) => 1,
            199 when args.Length == 3 && talentId == args[0] && diff == args[1] && Field(data, "nodeId").Num() >= args[2] => 1,
            _ => 0
        });
    }

    private async Task<JsonObject> Progression(string api, JsonNode? args)
    {
        var req = args as JsonObject ?? [];
        if (api == "Rogue3D_GetSeasonLotteryAward") return await Lottery(req);
        if (api.EndsWith("Tech"))
        {
            var id = req.U("nTechId");
            var row = Config("server_02_science", id);
            if (row == null || id is < 100 or > 300) return Error();
            var level = Get(id);
            if (api.EndsWith("RestrictTech"))
            {
                var state = req.U("nRestrict", 2);
                if (level == 0 || state > 1) return Error();
                Put(id + 400, state);
            }
            else
            {
                var pre = row["UnlockCondition"].Ids();
                if (pre.Length > 0 && !pre.Any(i => Get(i) > 0) || level >= row.U("MaxLevel")) return Error();
                var next = Config("server_06_sciencelevel", row["LevelList"].At((int)level).Num());
                if (next?["Cost"].Ids() is not [var money, var cost] || cost == 0 || !Spend(money, cost)) return Error();
                Add(id);
                Progress(Activity, (type, p) => type == 4 && p.FirstOrDefault() == money ? cost : 0);
                Progress(Activity, (type, p) => type == 166 && p.Length > 0
                    ? (uint)Player.Data.Attrs.Count(a => a.Gid == 124 && a.Sid is >= 100 and <= 300 && a.Val >= p[0]) : 0, false);
            }
            return new JsonObject { ["nTechId"] = id, ["nRestrict"] = Get(id + 400) };
        }
        bool monster = api.EndsWith("MonsterRikiAward");
        var ids = (monster ? args : req["tbIdList"]).Ids().Distinct().ToArray();
        if (ids.Length == 0) return Error();
        List<uint[]> rewards = [];
        JsonArray groups = [];
        foreach (var id in ids)
        {
            var sid = monster ? 2961 + (id + 31) / 32 : 40 + id / 30;
            var bit = monster ? id % 32 : id % 30;
            if (id == 0 || Has(sid, bit)) continue;
            if (monster)
            {
                var row = Config("monster_riki_rewards", id);
                if (row == null || row.U("RikiCount") > Get(3001)) continue;
                var group = row["Rewards"].List();
                groups.Add(group.DeepClone());
                rewards.AddRange(group.Select(r => r.Ids()));
            }
            else
            {
                if (id > Get(3) || Config("server_05_levelaward_list", id, "Level")?["AwardList"].Ids()
                    is not { Length: >= 4 } reward) continue;
                rewards.Add(reward);
            }
            Flag(sid, bit);
        }
        await Grant(rewards);
        return new JsonObject { ["tbAwardList"] = monster ? groups : AwardRows(rewards) };
    }

    private async Task<JsonObject> Lottery(JsonObject req)
    {
        var index = req.U("nIndex");
        var times = req.U("nTimes");
        var config = Season;
        if (config?["PoolList"].Ids() is not { Length: > 0 } list || index == 0 || index > list.Length ||
            times is not (1 or 10) || config["PoolTicket"] is not JsonObject prices ||
            prices[times.ToString()].Ids() is not [var money, var cost] || cost == 0 || Cash(money) < cost) return Error();
        var pool = list[index - 1];
        var rows = Rows(Root + "server_13_seasonpool");
        uint Slot(JsonObject r) => 1100 + (r.U("PoolId") - 1) * 10 + r.U("Position");
        if (pool != list[0] && !rows.Any(r => r.U("PoolId") == pool - 1 && r.U("IsRare") == 1 &&
            Get(Slot(r)) >= r.U("Counts"))) return Error();
        var available = rows.Where(r => r.U("PoolId") == pool)
            .ToDictionary(r => r, r => r.U("Counts", uint.MaxValue) - Math.Min(Get(Slot(r)), r.U("Counts", uint.MaxValue)));
        List<uint[]> rewards = [];
        Dictionary<uint, uint> hits = [];
        for (var i = 0; i < times; i++)
        {
            var row = Pick(available.Keys.Where(r => available[r] > 0), r => r.U("Weight"));
            if (row == null || row["Item"].Ids() is not { Length: >= 4 } item) return Error();
            available[row]--;
            hits[Slot(row)] = hits.GetValueOrDefault(Slot(row)) + 1;
            rewards.Add(item);
        }
        if (!Spend(money, cost)) return Error();
        foreach (var (sid, n) in hits) Add(sid, n);
        await Grant(rewards);
        Progress(config, (type, _) => type == 200 ? times : 0);
        return new JsonObject { ["tbAwardList"] = AwardRows(rewards) };
    }

    // RecordKillMons coalesces repeated kills into a single pair per template.
    private static bool ValidMonsterReport(JsonNode? data)
    {
        if (data is not (null or JsonArray or JsonObject { Count: 0 })) return false;
        HashSet<uint> seen = [];
        foreach (var pair in data.List())
        {
            var id = pair.At(0).Num();
            if (pair is not JsonArray { Count: 2 } || !seen.Add(id) || Config("monster_count", id) == null ||
                SavedNumber(pair.At(1)) is 0 or > ushort.MaxValue) return false;
        }
        return true;
    }

    // Mirror GetMonsterKillCount/GetMonsterRikiCount's unusual one-bit offset and id % divisor layout.
    private JsonArray MonsterDrops(JsonNode? fights)
    {
        JsonArray drops = [];
        var limits = Activity["DropRikiLimit"].Ids();
        foreach (var pair in fights.List().Take(600))
        {
            var id = pair.At(0).Num();
            var count = SavedNumber(pair.At(1));
            if (count == 0 || Config("monster_count", id) is not { } row) continue;
            var type = (int)row.U("MonsterType") - 1;
            if (type < 0 || type >= limits.Length) continue;
            var killSid = 2501 + (id - 1) / 3;
            var killShift = (int)(id % 3 * 10 + 1);
            var starsSid = 2801 + (id - 1) / 10;
            var starsShift = (int)(id % 10 * 3 + 1);
            var stars = (Get(starsSid) >> starsShift) & 7;
            var kills = (Get(killSid) >> killShift) & 1023;
            if (stars >= row.U("RikiMaxCount")) continue;
            kills = Math.Min(1023, kills + Math.Min(count, 1023));
            var rate = row["DropRandom"].At((int)stars).List()
                .FirstOrDefault(rule => rule.At(0).Num() <= kills).At(1).Num();
            if (limits[type] > 0 && Random.Shared.Next(10000) < rate)
            {
                limits[type]--;
                Put(starsSid, (Get(starsSid) & ~(7u << starsShift)) | (stars + 1) << starsShift);
                Add(3001);
                drops.Add(id);
            }
            Put(killSid, (Get(killSid) & ~(1023u << killShift)) | kills << killShift);
        }
        return drops;
    }
}
