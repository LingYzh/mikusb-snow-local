using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.GameServer.Game.Rogue;
using static MikuSB.GameServer.Game.Rogue.RogueData;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Rogue3D;

internal sealed partial class Maze
{
    private sealed class Battle
    {
        public uint Id { get; set; }
        public uint Seed { get; set; }
        public uint? SeasonId { get; set; }
        public uint[] StartingBuffs { get; set; } = [];
        public JsonObject? Result { get; set; }
    }

    private static JsonObject? Buff(uint id) => Config("score_model/score_buff", id);
    private bool BuffOwned(uint id) => Buff(id).U("Unlock") == 1 || Has(2441 + id / 30, id % 30);
    private async Task<JsonNode> Score(string api, JsonObject req)
    {
        switch (api)
        {
            case "Rogue3DScoreModel_SaveBuffPlan":
                var index = req.U("nIndex");
                if (index is 0 or > 6 || req["tbPlayerBuff"] is not (JsonArray or JsonObject { Count: 0 }) ||
                    req["tbCommonBuff"] is not (JsonArray or JsonObject { Count: 0 })) return Error();
                var players = req["tbPlayerBuff"].List();
                var common = req["tbCommonBuff"].List();
                if (players.Count > 15 || players.Count % 5 != 0 || common.Count > 250 ||
                    common.Any(v => Buff(v.Num()) == null)) return Error();
                for (var i = 0; i < players.Count; i++)
                    if (i % 5 == 0 ? players[i] is not JsonValue v || !v.TryGetValue<string>(out var key) || key.Length > 64
                        : players[i]?.ToString() != "" && Buff(players[i].Num()) == null) return Error();
                Save(6 + index, new JsonObject { ["tbPlayerBuff"] = players.DeepClone(), ["tbCommonBuff"] = common.DeepClone() });
                return new JsonObject { ["nIndex"] = index };
            case "Rogue3DScoreModel_BuyBuff":
                var buff = req.U("nBuffId");
                if (Buff(buff)?["UnlockCoin"].Ids() is not [var coin, var cost] ||
                    BuffOwned(buff) || cost == 0 || !Spend(coin, cost)) return Error();
                Flag(2441 + buff / 30, buff % 30);
                return new JsonObject { ["nBuffId"] = buff };
            case "Rogue3DScoreModel_LevelScoreAward":
                var battle = req.U("nLevelId");
                var list = Config("score_model/score_battle", battle).U("ScoreList");
                var requested = req["tbIdList"].Ids().ToHashSet();
                if (list == 0 || requested.Count == 0 || Get(1001) != 0 &&
                    Season?["ScoreBattle"].Ids().Contains(battle) != true) return Error();
                List<uint[]> awards = [];
                JsonArray groups = [];
                foreach (var row in Rows(Root + "score_model/score_reward").Where(r => r.U("ScoreBattle") == list))
                {
                    var n = row.U("ID");
                    if (!requested.Contains(n) || Has(2420 + battle, n % 30) || Get(2400 + battle) < row.U("TargetScore")) continue;
                    // The UI calls Launch.Merg once per threshold, while the grant uses a flat item list.
                    var group = row["Reward"].List();
                    groups.Add(group.DeepClone());
                    awards.AddRange(group.Select(r => r.Ids()));
                    Flag(2420 + battle, n % 30);
                }
                await Grant(awards);
                return new JsonObject { ["tbAwardList"] = groups, ["nLevelId"] = battle };
        }
        var material = api.Contains("BuffLevel");
        var id = req.U("nBattleId");
        var config = Config(material ? "score_model/materialbuff_battle" : "score_model/score_battle", id);
        if (config == null || config.U("Level") != req.U("nID") || Get(1001) != 0 &&
            Season?[material ? "MaterialBuffBattle" : "ScoreBattle"].Ids().Contains(id) != true) return Error();
        uint slot = material ? 103u : 104u;
        if (api.Contains("_Enter"))
        {
            var starting = req["tbBuffList"].Ids();
            if (req["tbBuffList"] is not (null or JsonArray or JsonObject { Count: 0 }) ||
                starting.Distinct().Count() != starting.Length || starting.Any(n => Buff(n) == null || !BuffOwned(n)) ||
                starting.Sum(n => (long)Buff(n).U("Cost")) > config.U("CostVolume", uint.MaxValue)) return Error();
            RefreshLimits();
            if (Get(9) >= Activity.U("DailyCount", uint.MaxValue)) return Error();
            var battle = new Battle { Id = id, Seed = Seed(), SeasonId = Get(1001), StartingBuffs = starting };
            OfflineState.Write(Player, slot, battle);
            return new JsonObject { ["nSeed"] = battle.Seed };
        }
        var active = OfflineState.Read<Battle>(Player, slot);
        if (active.Id != id || active.Seed == 0 || active.Seed != req.U("nSeed") ||
            active.SeasonId is { } period && period != Get(1001)) return Error();
        if (active.Result != null) return active.Result;
        JsonObject result;
        if (material)
        {
            var waves = req.U("nWaves", uint.MaxValue);
            if (waves > config.U("Waves")) return Error();
            var rows = Rows(Root + "score_model/materialbuffdrop")
                .Where(r => r.U("MaterialBuffBattleID") == id && r.U("Waves") <= waves)
                .OrderBy(r => r.U("Waves")).ToArray();
            if (rows.Length != waves || !ValidMaterialReport(req, rows, active.StartingBuffs)) return Error();
            var rewards = rows.SelectMany(r => r["CoinReward"].List()).Select(v => v.Ids()).ToList();
            var kept = req["tbSaveBuff"].Ids().ToHashSet();
            // The client pays duplicate compensation when selecting, even if the buff is later discarded.
            // A new unlock, in contrast, must still be equipped at settlement.
            var selected = req["tbSelectBuff"].Ids();
            foreach (var b in selected)
                if (BuffOwned(b) && Buff(b)?["CoinReward"].Ids() is { Length: 5 } coin) rewards.Add(coin);
            foreach (var b in kept.Intersect(selected))
                if (!BuffOwned(b)) Flag(2441 + b / 30, b % 30);
            IndexGroup();
            JsonArray parts = [];
            DropParts(rows, parts);
            await Grant(rewards);
            result = new JsonObject { ["tbAward"] = AwardRows(rewards), ["nWaves"] = waves,
                ["tbMonsterDropRiki"] = MonsterDrops(req["tbKillMons"]), ["tbUavPart"] = parts };
        }
        else
        {
            ulong total = 0;
            JsonArray kills = [];
            if (req["tbMonsterList"] is not (JsonArray or JsonObject { Count: 0 }) ||
                req["tbLastBoss"] is not (null or JsonArray or JsonObject { Count: 0 })) return Error();
            HashSet<uint> seen = [];
            foreach (var pair in req["tbMonsterList"].List())
            {
                if (pair.Ids() is not [var key, var count] || count is 0 or > 65535 ||
                    !seen.Add(key) || !Point(key, id, out var points, out var monster)) return Error();
                total += (ulong)points * count;
                if (monster != 0) kills.Add(new JsonArray(monster, count));
            }
            if (req["tbLastBoss"] is JsonArray { Count: > 0 } boss)
            {
                var ratio = boss.At(1).Num(uint.MaxValue);
                if (boss.Count != 2 || ratio > 10000 || !Point(boss.At(0).Num(), id, out var points, out _)) return Error();
                total += (ulong)points * ratio / 10000;
            }
            if (total > uint.MaxValue) return Error();
            var old = Get(2400 + id);
            Put(2400 + id, Math.Max(old, (uint)total));
            result = new JsonObject { ["nNewScore"] = (uint)total, ["nOldScore"] = old, ["tbAward"] = new JsonArray(),
                ["tbMonsterDropRiki"] = MonsterDrops(kills) };
        }
        RefreshLimits();
        Add(9);
        active.Result = result;
        OfflineState.Write(Player, slot, active);
        return result;
    }

    private static bool ValidMaterialReport(JsonObject req, JsonObject[] rows, uint[] starting)
    {
        if (req["tbSelectBuff"] is not (null or JsonArray or JsonObject { Count: 0 }) ||
            req["tbSaveBuff"] is not (null or JsonArray or JsonObject { Count: 0 }) ||
            !ValidMonsterReport(req["tbKillMons"])) return false;
        var selected = req["tbSelectBuff"].Ids();
        var kept = req["tbSaveBuff"].Ids();
        if (selected.Length > rows.Sum(r => (int)r.U("BuffRewardNum")) ||
            kept.Length > selected.Length + starting.Length || kept.Distinct().Count() != kept.Length ||
            kept.Except(selected).Except(starting).Any()) return false;
        // tbSelectedBuffs preserves selection order. A wave with no choice may be skipped.
        var next = 0;
        foreach (var row in rows)
        {
            for (var i = 0; i < row.U("BuffRewardNum") && next < selected.Length; i++)
            {
                var buff = Buff(selected[next]);
                if (buff == null || buff.U("Type") == 1) return false;
                if (row["BuffReward"].U(buff.U("Quality").ToString()) > 0) next++;
            }
        }
        return next == selected.Length;
    }

    // LoadInfinityPoint assigns tbData[id] in row order. IDs 370–375 in battle 4
    // replace earlier rows from battle 3, including the generic boss and normal templates.
    private static readonly Lazy<Dictionary<uint, JsonObject>> ScorePoints = new(() =>
        Rows(Root + "infinityPoint").Where(r => r.U("TypeID") == 2 && r.U("ID") != 0)
            .GroupBy(r => r.U("ID")).ToDictionary(g => g.Key, g => g.Last()));

    private static bool Point(uint key, uint battle, out uint points, out uint monster)
    {
        var row = ScorePoints.Value.GetValueOrDefault(key);
        points = 0;
        monster = 0;
        if (row.U("LevelID") != battle || row?["Point"] is not JsonObject { Count: 1 } range) return false;
        points = range.First().Value.Num();
        if (row.U("MonsterId") != 0) monster = Config("monster_count", row.U("MonsterId"), "MonsterId").U("ID");
        return points > 0;
    }
}
