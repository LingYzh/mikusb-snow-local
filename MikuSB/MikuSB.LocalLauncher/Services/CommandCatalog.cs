using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;

namespace MikuSB.LocalLauncher.Services;

internal sealed record CatalogItem(string Name, uint Genre, uint Detail, uint Particular, uint Level,
    int MaxLevel, string Reference, uint Icon = 0)
{
    public ulong TemplateId => ((ulong)Level << 48) | ((ulong)Particular << 32) | ((ulong)Detail << 16) | Genre;
    public string Code => $"{Genre}/{Detail}/{Particular}/{Level}";
    public string Kind => Genre switch
    {
        9 => "头像", 10 => "头像框", 11 => "勋章", 12 => "封面", 13 => "名片",
        14 => "表情", 15 => "气泡", 16 => "分析员", _ => ""
    };
}

// Resolve local names on demand. Only templates and the matching language tables are read.
internal sealed class CommandCatalog(string resources)
{
    private readonly ConcurrentDictionary<string, CatalogItem[]> _items = new();
    private readonly ConcurrentDictionary<string, Dictionary<string, string>> _languages = new();

    public CatalogItem[] Get(string type) => _items.GetOrAdd(type, Load);

    private CatalogItem[] Load(string type)
    {
        var name = type switch
        {
            "girl" => "card", "weapon" => "weapon", "card" => "support_card", "weaponskin" => "weapon_skin",
            "profile" => "profile", "skinpart" => "card_skin_parts", "call" => "call_item",
            "weaponpart" => "weapon_parts", "skin" => "card_skin", "furniture" => "dorm_gift",
            _ => throw new ArgumentException("未知的资源类别。")
        };
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(resources, "item", "templates", name + ".json")));
        var result = new List<CatalogItem>();
        Dictionary<uint, string>? chatNames = null;
        var blockedParts = type == "weaponpart" ? ClosedWeaponAwards() : null;
        foreach (var row in document.RootElement.EnumerateArray())
        {
            uint Number(string key) => row.TryGetProperty(key, out var token) && uint.TryParse(token.ToString(), out var n) ? n : 0;
            if ((type is "weapon" or "weaponpart" or "card") && Number("Close") == 1) continue;
            var reference = row.TryGetProperty("I18n", out var text) ? text.ToString() : "";
            var genre = Number("Genre");
            var detail = Number("Detail");
            var particular = Number("Particular");
            var level = Number("Level");
            if (blockedParts?.Contains((genre, detail, particular, level)) == true) continue;
            var max = type == "card" ? Number("LevelLimitID") switch { 1009 => 16, 1008 => 13, _ => 10 } : 90;
            var icon = Number("Icon");
            var label = Resolve(reference, type == "girl");
            if (type == "profile" && label.Length == 0)
            {
                // Use the same order as ChatEmoji.GetAllEmoji. Equal indices can swap places.
                label = genre switch
                {
                    14 => (chatNames ??= ChatLabels()).GetValueOrDefault(icon, $"聊天表情 · 图标 {icon}（本地名）"),
                    9 when reference.StartsWith("profile.draw", StringComparison.Ordinal) =>
                        $"绘制头像 · {reference["profile.draw".Length..]} 号（本地名）",
                    13 => $"个人名片 · 第 {particular} 款（本地名）",
                    _ => ""
                };
            }
            if (string.IsNullOrWhiteSpace(label))
            {
                var kind = genre switch { 9 => "头像", 13 => "名片", 14 => "表情", _ => "物品" };
                label = $"未命名{kind} · {Number("Icon")}";
            }
            result.Add(new(label, genre, detail, particular, level, max, reference, icon));
        }
        return result.ToArray();
    }

    // The bag also blocks the part awarded by a disabled weapon, even when
    // the part row itself has no Close flag. Resolve once per picker cache.
    private HashSet<(uint, uint, uint, uint)> ClosedWeaponAwards()
    {
        HashSet<(uint, uint, uint, uint)> result = [];
        using var weapons = OpenOptionalTable(Path.Combine(resources, "item", "templates", "weapon.json"));
        if (weapons == null) return result;
        foreach (var row in weapons.RootElement.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("Close", out var close) || close.ToString() != "1" ||
                !row.TryGetProperty("WeaponPartsAward", out var part) || part.ValueKind != JsonValueKind.Array ||
                part.GetArrayLength() != 4) continue;
            if (uint.TryParse(part[0].ToString(), out var g) && uint.TryParse(part[1].ToString(), out var d) &&
                uint.TryParse(part[2].ToString(), out var p) && uint.TryParse(part[3].ToString(), out var l))
                result.Add((g, d, p, l));
        }
        return result;
    }

    private Dictionary<uint, string> ChatLabels()
    {
        var path = Path.Combine(resources, "chat", "emoji.json");
        using var table = OpenOptionalTable(path);
        if (table == null) return [];
        var groups = table.RootElement.EnumerateArray()
            .Where(row => row.ValueKind == JsonValueKind.Object && row.TryGetProperty("Type", out var type) && type.ToString() == "1")
            .GroupBy(row => row.TryGetProperty("Index", out var key) && int.TryParse(key.ToString(), out var n) ? n : 0)
            .OrderByDescending(group => group.Key);
        var names = new Dictionary<uint, string>();
        var first = 1;
        foreach (var group in groups)
        {
            var last = first + group.Count() - 1;
            var position = first == last ? first.ToString() : $"{first}–{last}";
            foreach (var row in group)
            {
                if (row.TryGetProperty("Icon", out var icon) && uint.TryParse(icon.ToString(), out var id))
                    names[id] = $"聊天表情 · 第 {position} 位（本地名）";
            }
            first = last + 1;
        }
        return names;
    }

    // A missing or incomplete translation table must not disable the underlying item picker.
    private static JsonDocument? OpenOptionalTable(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            using var input = File.OpenRead(path);
            var table = JsonDocument.Parse(input);
            if (table.RootElement.ValueKind == JsonValueKind.Array) return table;
            table.Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
        return null;
    }

    private string Resolve(string reference, bool role)
    {
        var dot = reference.IndexOf('.');
        if (dot <= 0) return "";
        var file = reference[..dot];
        if (file.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_')) return "";
        var names = _languages.GetOrAdd(file, ReadLanguage);
        var key = reference[(dot+1)..];
        if (role && names.TryGetValue(key + "_suits", out var outfit) && outfit.Length != 0) return outfit;
        var name = names.GetValueOrDefault(key, "");
        if (file == "support" && names.TryGetValue(key + "_des", out var squad) && squad.Length <= 28)
            return $"{name} · {squad}";
        return name;
    }

    private Dictionary<string, string> ReadLanguage(string file)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        Read(Path.Combine(resources, "language", file + ".json"));
        if (file == "profile") Read(Path.Combine(resources, "all_language", "ui", "profile.json"));

        void Read(string path)
        {
            using var table = OpenOptionalTable(path);
            if (table == null) return;
            foreach (var row in table.RootElement.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("Key", out var key) ||
                    !row.TryGetProperty("zh_CN", out var label) || label.ValueKind is not (JsonValueKind.String or JsonValueKind.Number)) continue;
                var value = label.ToString().Trim();
                if (value.Length is > 0 and < 130) names.TryAdd(key.ToString(), value);
            }
        }
        return names;
    }
}
