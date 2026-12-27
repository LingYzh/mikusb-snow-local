using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Festival;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using System.Text.Json.Nodes;
using static MikuSB.GameServer.Game.Festival.FestivalData;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Tower;

[CallGSApi("TowerEventChapter_LevelSettlement")]
public class TowerEventChapter_LevelSettlement : ICallGSHandler
{
    public async Task Handle(Connection connection, string param, ushort seqNo)
    {
        var (response, sync) = await HandleSettlement(connection.Player!, ScriptRequest.Parse(param));
        await CallGSRouter.SendScript(connection, "TowerEventChapter_LevelSettlement", response.ToJsonString(), sync);
    }

    public static async Task<(JsonNode Response, NtfSyncPlayer Sync)> HandleSettlement(PlayerInstance player, JsonNode? tbParam)
    {
        var sync = new NtfSyncPlayer();
        var p = new FestivalPlayer(player, sync);
        var id = tbParam.U("nID");
        var chapter = tbParam.U("nChapterID");
        var seed = tbParam.U("nSeed");
        if (tbParam is not JsonObject req || Row("challenge/tower_event/level", id) is not { } level ||
            Row("challenge/tower_event/chapter", chapter)?["Level"].Ids().Contains(id) != true ||
            req.ContainsKey("nSeed") && seed == 0 && ScriptRequest.Text(req["nSeed"]) != "0" && req["nSeed"]?.ToJsonString() != "0")
            return (Error(), sync);

        var state = p.Get(21, id);
        var first = p.Get(22, id) == 0 && (state & 256) == 0;
        var run = OfflineState.Read<FestivalRun>(player, TowerActions.EventSlot);
        if (run.Id == 0)
        {
            // Only pre-seed requests may fall back to the Lua combat log. A positive
            // seed always belongs to the player who entered that specific fight.
            if (seed != 0) return (Error(), sync);
            if (!first) return (new JsonArray(), sync);
            if (req["tbLog"] is not (JsonObject or JsonArray) || req["nTime"] is not JsonValue time ||
                !time.TryGetValue<double>(out var elapsed) || !double.IsFinite(elapsed) || elapsed <= 0)
                return (Error(), sync);
            run = new FestivalRun { Id = id, Seed = seed };
        }
        if (run.Id != id || seed != 0 && run.Seed != seed) return (Error(), sync);
        if (run.Result != null) return (run.Result["items"]?.DeepClone() ?? new JsonArray(), sync);

        var items = first ? await p.Give(level["FirstDropID"].Ids().SelectMany(FestivalDrops.Items)) : new JsonArray();
        p.Set(21, id, state | 256 | 7);
        p.Inc(22, id);
        if (GameData.TowerEventLevelData.ContainsKey(id))
            OfflineActivityQuests.RecordTacticEvaluation(player, sync, chapter, id);
        run.Result = new JsonObject { ["items"] = items.DeepClone() };
        OfflineState.Write(player, TowerActions.EventSlot, run);
        return (items, sync);
    }
}
