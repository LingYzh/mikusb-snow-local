using System.Buffers;
using System.Collections.Concurrent;
using System.Text;
using MikuSB.GameServer.Game.Activity;

namespace MikuSB.GameServer.Game.Community;

// The file is optional and is compiled once per resource root. No input is retained.
internal static class LocalWordFilter
{
    private static readonly SearchValues<string> Empty = SearchValues.Create(Array.Empty<string>(), StringComparison.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, SearchValues<string>> Lists = new();

    internal static bool Allows(string input)
    {
        var words = Lists.GetOrAdd(OfflineActivityState.ResourceRoot, Load);
        if (ReferenceEquals(words, Empty)) return true;
        try { return !input.Normalize(NormalizationForm.FormKC).AsSpan().ContainsAny(words); }
        catch (ArgumentException) { return false; }
    }

    private static SearchValues<string> Load(string root)
    {
        var file = new FileInfo(Path.Combine(root, "_Mod", "Local", "word-filter.txt"));
        try
        {
            if (file.Exists && file.Length <= 512 * 1024)
            {
                var words = File.ReadLines(file.FullName, new UTF8Encoding(false, true))
                    .Select(line => line.Trim())
                    .Where(line => line.Length > 0 && !line.StartsWith('#'))
                    .Select(line => line.Normalize(NormalizationForm.FormKC))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if (words.Length > 0) return SearchValues.Create(words, StringComparison.OrdinalIgnoreCase);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // A malformed local list must not disable normal input or expose its contents.
        }
        return Empty;
    }
}
