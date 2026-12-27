using System.Text.Json;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS;

internal static class ScriptRequest
{
    public static JsonObject? Parse(string param) => ParseNode(param) as JsonObject;

    public static JsonNode? ParseNode(string param)
    {
        try
        {
            return JsonNode.Parse(param, documentOptions: new JsonDocumentOptions
            {
                AllowDuplicateProperties = false
            });
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string? Text(JsonNode? node)
    {
        try
        {
            return node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
        }
        catch (InvalidOperationException)
        {
            // A broken surrogate escape is only detected when decoding the JSON string.
            return null;
        }
    }

    public static uint UInt(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<uint>(out var number) ? number : 0;
}
