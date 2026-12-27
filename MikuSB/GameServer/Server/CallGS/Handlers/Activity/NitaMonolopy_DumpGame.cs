using System.Text.Json;
using MikuSB.Database;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Exploration;
using MikuSB.Proto;
using static MikuSB.GameServer.Game.Activity.NitaMonolopyState;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Activity;

[CallGSApi("NitaMonolopy_DumpGame")]
public sealed class NitaMonolopy_DumpGame : ICallGSHandler
{
    public Task Handle(Connection connection, string param, ushort seqNo)
    {
        const string api = "NitaMonolopy_DumpGame";
        var request = ActivityRequestParser.ReadRequest(param);
        var player = connection.Player!;
        var uniqueNum = ActivityRequestParser.ReadId(request, "nUniqueNum");
        Task Reject() => CallGSRouter.SendScript(connection, api,
            JsonSerializer.Serialize(new { nUniqueNum = uniqueNum, sErr = "error.BadParam" }));
        if (uniqueNum == 0 || !CurrentRound(player, request) || !request.TryGetProperty("sGameData", out var raw) ||
            raw.ValueKind != JsonValueKind.String || !request.TryGetProperty("tbCellData", out var cells)) return Reject();

        var game = raw.GetString()!;
        var state = ActivityRequestParser.ReadRequest(game);
        if (!Number(state, "CurMoney", out _) || !Number(state, "CurMap", out var map) ||
            !Number(state, "CurCellIndex", out var index) || !Number(state, "CurStatus", out var status) ||
            status is not (4 or 6) || ExplorationTables.Find("activity/nita_monopoly/cell_map", map, "Index") is not { } config ||
            index != 0 && !config.ContainsKey("Cell" + index)) return Reject();

        // The native callback sends a single cell, either as a numeric-key object
        // (including key 0) or as a 1-based array with possible leading nulls.
        JsonElement cell;
        if (cells.ValueKind == JsonValueKind.Object && cells.EnumerateObject().Count() == 1 &&
            cells.TryGetProperty(index.ToString(), out var entry)) cell = entry;
        else if (cells.ValueKind == JsonValueKind.Array && index > 0 && cells.GetArrayLength() == index &&
            cells.EnumerateArray().Take((int)index - 1).All(x => x.ValueKind == JsonValueKind.Null))
            cell = cells[(int)index - 1];
        else return Reject();
        if (cell.ValueKind != JsonValueKind.String || ActivityRequestParser.ReadRequest(cell.GetString()!).ValueKind
            is not (JsonValueKind.Array or JsonValueKind.Object)) return Reject();

        var before = player.Data.StrAttrs.FirstOrDefault(a => a.Gid == StrGroupId && a.Sid == 1)?.Val;
        if (!string.IsNullOrEmpty(before))
        {
            var old = ActivityRequestParser.ReadRequest(before);
            if (Number(old, "CurMap", out var oldMap) && oldMap != map ||
                Number(old, "CurCellIndex", out var oldIndex) && oldIndex > index) return Reject();
        }
        var sid = 10 + index;
        var value = cell.GetString()!;
        var priorCell = player.Data.StrAttrs.FirstOrDefault(a => a.Gid == StrGroupId && a.Sid == sid)?.Val;
        if (game != before || value != priorCell)
        {
            player.SetStrAttr(StrGroupId, 1, game);
            player.SetStrAttr(StrGroupId, sid, value);
            if (!DatabaseHelper.TrySaveDatabaseType(player.Data))
            {
                Restore(1, before);
                Restore(sid, priorCell);
                return Reject();
            }
        }
        var sync = new NtfSyncPlayer();
        sync.CustomStr[player.ToShiftedAttrKey(StrGroupId, 1)] = game;
        sync.CustomStr[player.ToShiftedAttrKey(StrGroupId, sid)] = value;
        return CallGSRouter.SendScript(connection, api, JsonSerializer.Serialize(new { nUniqueNum = uniqueNum }), sync);

        void Restore(uint key, string? previous)
        {
            if (previous != null) player.SetStrAttr(StrGroupId, key, previous);
            else player.Data.StrAttrs.RemoveAll(a => a.Gid == StrGroupId && a.Sid == key);
        }
    }
}
