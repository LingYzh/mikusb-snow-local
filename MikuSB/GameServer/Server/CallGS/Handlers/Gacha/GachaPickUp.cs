using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Gacha;

[CallGSApi("Gacha_PickUp")]
[CallGSApi("Gacha_TogglePickUp")]
internal sealed class GachaPickUp : OfflineActionHandler
{
    private const uint Group = 42;
    private static readonly Lazy<Dictionary<uint, Choice>> Choices = new(() =>
        LocalTables.Rows("gacha/gacha").Where(r => r["PickUp"] is JsonObject)
            .ToDictionary(r => LocalTables.Value(r, "ID"), r => new Choice(
                LocalTables.Value(r, "Type") == 6,
                r["PickUp"]!.AsObject().Select(pair => uint.TryParse(pair.Key, out var key) ? key : 0u)
                    .Where(id => id != 0).ToHashSet())));

    // The active pool occupies bits 0..10. Types 3/4 also store a different reserve in 11..20.
    private sealed record Choice(bool Single, HashSet<uint> Pools)
    {
        internal bool Valid(uint encoded)
        {
            var active = encoded & 2047;
            var reserve = encoded >> 11;
            if (!Pools.Contains(active) || !CanDraw(active)) return false;
            return Single ? reserve == 0 :
                reserve <= 1023 && active <= 1023 && reserve != active && Pools.Contains(reserve) && CanDraw(reserve);
        }

        private static bool CanDraw(uint id) => GameData.GachaData.TryGetValue(id, out var cfg) &&
            cfg.Pool?.Any(pool => GameData.GachaPoolData.TryGetValue(pool, out var data) && data.Count > 0) == true &&
            GameData.GachaProbabilityData.ContainsKey(cfg.Probability);
    }

    private static JsonArray? State(PlayerInstance player, uint id)
    {
        var raw = player.Data.StrAttrs.FirstOrDefault(a => a.Gid == Group && a.Sid == id)?.Val;
        return string.IsNullOrWhiteSpace(raw) ? new JsonArray() : ScriptRequest.ParseNode(raw) as JsonArray;
    }

    internal static bool Matches(PlayerInstance player, uint id, uint pool)
    {
        if (!Choices.Value.TryGetValue(id, out var choice) || State(player, id) is not { Count: >= 3 } state)
            return false;
        var value = ScriptRequest.UInt(state[2]);
        return pool != 0 && choice.Valid(value) && ((value & 2047) == pool || (value >> 11) == pool);
    }

    internal static GachaExcel? Selected(PlayerInstance player, uint id)
    {
        if (!Choices.Value.TryGetValue(id, out var choice) || State(player, id) is not { Count: >= 3 } state)
            return null;
        var value = ScriptRequest.UInt(state[2]);
        return choice.Valid(value) ? GameData.GachaData[value & 2047] : null;
    }

    internal override Task<(JsonNode Payload, NtfSyncPlayer? Sync)> Execute(PlayerInstance player, string api, JsonNode? args)
    {
        var id = LocalTables.Value(args, "nId");
        var state = State(player, id);
        var value = LocalTables.Value(args, "nPickUp");
        if (state == null || !Choices.Value.TryGetValue(id, out var choice))
            return Task.FromResult<(JsonNode, NtfSyncPlayer?)>((LocalTables.Error(), null));
        var previous = state.Count > 2 ? ScriptRequest.UInt(state[2]) : 0;
        if (args is JsonObject request && request.ContainsKey("nLocalGacha"))
        {
            var entry = OfflineGachaCatalog.Find(id);
            if (LocalTables.Value(request, "nLocalGacha") != OfflineGachaCatalog.Version || entry == null ||
                request["nExpectedPick"] is not JsonValue before || !before.TryGetValue<uint>(out var expected) ||
                expected != previous || api == "Gacha_PickUp" && entry.Type is 4 or 6 &&
                previous != 0 && previous != value)
                return Task.FromResult<(JsonNode, NtfSyncPlayer?)>((LocalTables.Error(), null));
        }
        if (api == "Gacha_TogglePickUp")
        {
            value = !choice.Single && choice.Valid(previous) ? (previous >> 11) | ((previous & 2047) << 11) : 0;
        }
        if (!choice.Valid(value))
            return Task.FromResult<(JsonNode, NtfSyncPlayer?)>((LocalTables.Error(), null));

        while (state.Count < 3) state.Add(null);
        state[2] = value;
        var text = state.ToJsonString();
        player.SetStrAttr(Group, id, text);
        var sync = new NtfSyncPlayer();
        sync.CustomStr[player.ToShiftedAttrKey(Group, id)] = text;
        return Task.FromResult<(JsonNode, NtfSyncPlayer?)>((new JsonObject { ["nId"] = id, ["nPickUp"] = value }, sync));
    }
}
