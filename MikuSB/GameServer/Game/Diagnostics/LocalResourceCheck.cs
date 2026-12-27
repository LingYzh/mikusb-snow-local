using System.Buffers;
using System.Collections.Frozen;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MikuSB.GameServer.Game.Activity;

namespace MikuSB.GameServer.Game.Diagnostics;

/// <summary>Local converted tables, never original client checksums.</summary>
internal static class LocalResourceCheck
{
    private const string Manifest = "checks.json";
    private static readonly FrozenDictionary<string, string> Baseline = LocalResourceBaseline.Rows
        .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .ToFrozenDictionary(line => line[65..], line => line[..64], StringComparer.OrdinalIgnoreCase);
    private static readonly object Gate = new();
    private static Task<string>? current;
    private static string activeRoot = "";
    private static long started;

    // The game does not wait for a reply. Deduplicate checks from concurrent logins.
    internal static Task<string> Run(bool refresh = false)
    {
        var root = OfflineActivityState.ResourceRoot;
        lock (Gate)
        {
            if (current != null && activeRoot == root &&
                (!current.IsCompleted || !refresh && Environment.TickCount64 - started < 60_000))
                return current;
            activeRoot = root;
            started = Environment.TickCount64;
            return current = Task.Run(() => Inspect(root));
        }
    }

    internal static string Inspect(string root)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var invalid = 0;
        bool manifestChanged, manifestHasObjects = true;
        try
        {
            var bytes = File.ReadAllBytes(Path.Combine(root, Manifest));
            using var manifest = Parse(bytes);
            if (manifest.RootElement.ValueKind != JsonValueKind.Array) return "本地资源清单格式错误。";
            manifestChanged = Fingerprint(bytes) != Baseline[Manifest];
            foreach (var entry in manifest.RootElement.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object) { invalid++; manifestHasObjects = false; continue; }
                foreach (var value in entry.EnumerateObject())
                {
                    var source = value.Value.ValueKind == JsonValueKind.String ? value.Value.GetString() : null;
                    var relative = source?.Replace('\\', '/');
                    if (string.IsNullOrWhiteSpace(relative) || !relative.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ||
                        relative.Split('/').Any(part => part is "" or "." or ".." || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
                    {
                        invalid++;
                        continue;
                    }
                    names.Add(Path.ChangeExtension(relative, ".json"));
                }
            }
        }
        catch (JsonException)
        {
            return "本地资源清单格式错误，无法读取。";
        }
        catch (Exception ex) when (IsReadError(ex))
        {
            return "本地资源清单缺失或无法读取。";
        }
        if (names.Count == 0) return "本地资源清单没有可用条目。";

        int optional = 0, ok = 0, untracked = 0;
        var missing = new List<string>();
        var malformed = new List<string>();
        var changed = new List<string>();
        foreach (var name in names.Order(StringComparer.OrdinalIgnoreCase))
        {
            // checks.txt lists itself. Reuse the exact bytes and row shape inspected above.
            if (Manifest.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                if (manifestHasObjects) ok++;
                else malformed.Add(name);
                continue;
            }
            var path = Path.Combine(root, name);
            // ClientFileCheck.lua checks the two test shop tables only if they exist.
            if (IsOptional(name) && !File.Exists(path))
            {
                optional++;
                continue;
            }
            try
            {
                var fingerprint = ReadTable(path);
                if (fingerprint == null)
                {
                    malformed.Add(name);
                    continue;
                }
                ok++;
                if (!Baseline.TryGetValue(name, out var expected)) untracked++;
                else if (fingerprint != expected) changed.Add(name);
            }
            catch (JsonException) { malformed.Add(name); }
            catch (Exception ex) when (IsReadError(ex)) { missing.Add(name); }
        }
        var total = names.Count - optional;
        var title = manifestChanged || changed.Count > 0 || untracked > 0 ? "本地资源表格式" : "本地资源表";
        var summary = $"{title} {ok}/{total} 通过，跳过 {optional} 份可选测试表。";
        if (invalid > 0) summary += $"清单有 {invalid} 个无效条目。";
        if (manifestChanged)
        {
            summary += "\nchecks.json 与离线基线不同，按当前清单检查。";
            summary += Describe("基线中未列入当前清单的表", Baseline.Keys.Where(k => !names.Contains(k))
                .Order(StringComparer.OrdinalIgnoreCase).ToList());
        }
        summary += Describe("缺失或无法读取的表", missing);
        summary += Describe("格式错误的表", malformed);
        summary += Describe("格式通过但内容与离线基线不同的表", changed);
        if (untracked > 0) summary += $"\n另有 {untracked} 份表没有离线基线，仅检查格式。";
        return summary;
    }

    private static string Describe(string label, List<string> names) =>
        names.Count == 0 ? "" : $"\n{label}共 {names.Count} 份，包括 {string.Join("、", names.Take(3))}。";

    private static bool IsOptional(string name) =>
        name.Equals("shop/test_goods.json", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("shop/test_shop_tab.json", StringComparison.OrdinalIgnoreCase);

    // Read once. The parser and hash use the same bytes, with no separate full-size file copy.
    private static string? ReadTable(string path)
    {
        using var file = File.OpenRead(path);
        var length = file.Length;
        if (length > Array.MaxLength) return null;
        using var buffer = MemoryPool<byte>.Shared.Rent((int)length);
        var bytes = buffer.Memory[..(int)length];
        file.ReadExactly(bytes.Span);
        using var doc = Parse(bytes);
        if (doc.RootElement.ValueKind != JsonValueKind.Array ||
            doc.RootElement.EnumerateArray().Any(row => row.ValueKind != JsonValueKind.Object))
            return null;
        return Fingerprint(bytes.Span);
    }

    // The fingerprint covers any BOM even though the JSON parser skips it.
    private static JsonDocument Parse(ReadOnlyMemory<byte> bytes) =>
        JsonDocument.Parse(bytes.Span.StartsWith(Encoding.UTF8.Preamble) ? bytes[3..] : bytes);

    private static string Fingerprint(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static bool IsReadError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException;
}
