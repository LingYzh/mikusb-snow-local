using MikuSB.GameServer.Game.Festival;
using MikuSB.GameServer.Game.Player;
using static MikuSB.GameServer.Game.Festival.FestivalData;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Festival;

[CallGSApi("TargetShoot_C2SMsg")]
[CallGSApi("FunTimed_EnterLevel")]
[CallGSApi("FunTimed_LevelExit")]
[CallGSApi("FunTimed_LevelSettlement", Settlement = true)]
[CallGSApi("GirlRush_EnterLevel")]
[CallGSApi("GirlRush_LevelFail")]
[CallGSApi("GirlRush_LevelSettlement", Settlement = true)]
[CallGSApi("GirlRush_SaveData")]
[CallGSApi("GirlRush_GetAward")]
internal sealed class ArcadeActions : FestivalAction
{
    internal override async Task<JsonNode> Apply(FestivalPlayer p, string api, JsonObject req, JsonArray? list)
    {
        if (api == "TargetShoot_C2SMsg")
        {
            var function = ScriptRequest.Text(req["FuncName"]);
            if (function == "RecordFirstEnter") p.Set(106, 0, 1);
            else if (function == "RecordHighestScore" && req["Score"] is JsonValue score && score.TryGetValue<uint>(out var points))
                p.Set(106, 1, Math.Max(points, p.Get(106, 1)));
            else return Error();
            return new JsonObject { ["FuncName"] = function, ["Score"] = p.Get(106, 1) };
        }
        if (api == "GirlRush_GetAward") return await GirlAwards(p, req);
        var girl = api.StartsWith("GirlRush_", StringComparison.Ordinal);
        var slot = girl ? 306u : 307u;
        var id = req.U(api == "GirlRush_SaveData" ? "nLeveId" : "nID");
        var level = Row(girl ? "girlrush/girlrushlevel" : "fun_timed/level", id);
        if (level == null) return Error();
        if (api == "GirlRush_SaveData")
        {
            var role = req.U("nRoleId");
            var weapon = req.U("nWeaponIdx");
            var skill = req.U("nSkillIdx");
            var fire = req.U("nFireModel");
            if (Row("girlrush/girlrushstatus", role, "Id") == null || weapon is not (1 or 2) ||
                skill is not (1 or 2) || fire > 1 || req.ContainsKey("nFireModel") &&
                (req["nFireModel"] is not JsonValue mode || !mode.TryGetValue<uint>(out _))) return Error();
            p.Set(158, id, (p.Get(158, id) & 0xfc00_0000) | role | (weapon << 14) | (skill << 18) | (fire << 22));
            return new JsonObject();
        }
        if (api.EndsWith("_EnterLevel", StringComparison.Ordinal))
        {
            var session = req.U("nSession");
            if (!girl && (req.U("nTeamID") is 0 or > int.MaxValue ||
                Row("fun_timed/fun_timed", session, "Session")?["Levels"].Ids().Contains(id) != true)) return Error();
            return new JsonObject { ["nSeed"] = p.Begin(slot, id, session) };
        }
        var abort = api is "FunTimed_LevelExit" or "GirlRush_LevelFail";
        var run = p.Run(slot, id, req.U("nSeed"), !abort || req.ContainsKey("nSeed"));
        if (run == null || !girl && req.ContainsKey("nSession") && req.U("nSession") != run.Mode) return Error();
        if (abort)
        {
            if (run.Result != null) return Error();
            OfflineState.Clear(p.Player, slot);
            return new JsonObject();
        }
        if (run.Result != null) return run.Result;
        if (girl)
        {
            var rank = req.U("nScoreLevel");
            if (rank is 0 or > 10) return Error();
            var prev = (p.Get(158, id) >> 26) & 31;
            var best = prev == 0 ? rank : Math.Min(prev, rank);
            p.Set(158, id, (p.Get(158, id) & 0x83ff_ffff) | (best << 26));
            p.Inc(22, id);
            run.Result = new JsonObject { ["nScoreLevel"] = rank };
        }
        else
        {
            if (req["nStar"] is not JsonValue stars || !stars.TryGetValue<uint>(out var count) || count > 3 ||
                req["nScore"] is not JsonValue score || !score.TryGetValue<uint>(out var value)) return Error();
            var old = p.Get(21, id);
            var next = old | ((1u << (int)count) - 1);
            var items = new List<uint[]>();
            if (level["StarAwards"] is JsonArray awards)
                for (var i = 0; i < count && i < awards.Count; i++)
                    if ((old & (1u << i)) == 0) items.AddRange(awards[i].Awards());
            p.Set(21, id, next);
            p.Set(22, id, Math.Max(value, p.Get(22, id)));
            run.Result = new JsonObject { ["tbAwards"] = await p.Give(items) };
        }
        OfflineState.Write(p.Player, slot, run);
        return run.Result;
    }

    private static async Task<JsonObject> GirlAwards(FestivalPlayer p, JsonObject req)
    {
        if (req["nIndex"] is not JsonValue number || !number.TryGetValue<int>(out var index) || index < -1 || index == 0) return Error();
        var ranks = p.Values(158);
        var passes = p.Values(22);
        bool Met(JsonArray row)
        {
            var level = row.At(1);
            var rank = (ranks.GetValueOrDefault(level) >> 26) & 31;
            return row.At(0) switch {
                1 => passes.GetValueOrDefault(level) >= row.At(2),
                2 => passes.GetValueOrDefault(level) > 0 && rank > 0 && rank <= row.At(2),
                _ => false
            };
        }
        var items = new List<uint[]>();
        foreach (var row in Rows("girlrush/girlrushaward"))
        {
            var id = row.U("Index");
            if (index != -1 && id != index || p.Get(160, id) != 0 || row["Condition"] is not JsonArray { Count: > 0 } conditions ||
                !conditions.All(c => c is JsonArray condition && Met(condition)) || row["Award"].Awards() is not { Length: > 0 } award) continue;
            p.Set(160, id, 1);
            items.AddRange(award);
        }
        return new JsonObject { ["tbAward"] = await p.Give(items) };
    }
}
