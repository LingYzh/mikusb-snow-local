using System.Globalization;
using System.Text;

namespace MikuSB.GameServer.Server.CallGS;

// Misc/S2C.lua passes the original Arg to Misc/Json.lua. Its string reader
// understands Lua short escapes, but not JSON's \uXXXX or escaped solidus.
internal static class ClientScriptJson
{
    public static string ForLua(string json)
    {
        if (!json.Contains("\\u", StringComparison.Ordinal) && !json.Contains("\\/", StringComparison.Ordinal))
            return json;

        StringBuilder? output = null;
        int start = 0;
        for (int i = 0; i + 1 < json.Length; i++)
        {
            if (json[i] != '\\') continue;
            int slash = i++;
            char ch = json[i];
            if (ch == 'u')
            {
                if (!ReadHex(json, i + 1, out ch)) continue;
                i += 4;
                if (char.IsHighSurrogate(ch) && json.AsSpan(i + 1).StartsWith("\\u") &&
                    ReadHex(json, i + 3, out var low) && char.IsLowSurrogate(low))
                {
                    (output ??= new StringBuilder(json.Length)).Append(json, start, slash - start).Append(ch).Append(low);
                    i += 6;
                    start = i + 1;
                    continue;
                }
                if (char.IsSurrogate(ch)) continue;
            }
            else if (ch != '/') continue; // Includes literal \\u sequences.

            string? escape = ch switch
            {
                '"' => "\\\"", '\\' => "\\\\", '\b' => "\\b", '\f' => "\\f",
                '\n' => "\\n", '\r' => "\\r", '\t' => "\\t", _ => null
            };
            if (escape is null && ch < ' ') continue; // No JSON short form. Keep the original escape.
            (output ??= new StringBuilder(json.Length)).Append(json, start, slash - start);
            if (escape is null) output.Append(ch);
            else output.Append(escape);
            start = i + 1;
        }
        return output is null ? json : output.Append(json, start, json.Length - start).ToString();
    }

    private static bool ReadHex(string text, int start, out char ch)
    {
        ch = default;
        if (text.Length - start < 4 || !ushort.TryParse(text.AsSpan(start, 4),
                NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code))
            return false;
        ch = (char)code;
        return true;
    }
}
