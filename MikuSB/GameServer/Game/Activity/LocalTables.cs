using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using MikuSB.GameServer.Server.CallGS;

namespace MikuSB.GameServer.Game.Activity;

// Only module-owned literal resource names are used here. Treat the cached rows as immutable.
internal static class LocalTables
{
    private static readonly ConcurrentDictionary<(string Root, string Name), JsonObject[]> Cached = new();

    internal static JsonObject[] Rows(string name) => Cached.GetOrAdd((OfflineActivityState.ResourceRoot, name), static key =>
    {
        var path = Path.Combine(key.Root, key.Name + ".json");
        if (!File.Exists(path)) return [];
        using var input = File.OpenRead(path);
        return JsonNode.Parse(input) is JsonArray rows ? rows.OfType<JsonObject>().ToArray() : [];
    });

    internal static uint[] Numbers(JsonNode? source) =>
        source is JsonArray rows ? rows.Select(ScriptRequest.UInt).ToArray() : [];

    internal static uint Value(JsonNode? node, string name) =>
        node is JsonObject row ? ScriptRequest.UInt(row[name]) : 0;

    internal static JsonObject Error(string message = "error.BadParam") =>
        new() { ["sErr"] = message, ["sError"] = message };
}
