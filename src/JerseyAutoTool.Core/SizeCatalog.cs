using System.Text.RegularExpressions;

namespace JerseyAutoTool.Core;

/// <summary>Satu identitas ukuran. Ukuran anak dan dewasa selalu merupakan identitas yang berbeda.</summary>
public sealed record SizeDef(string Id, string Display, bool IsChild, int Order);

/// <summary>Katalog 15 ukuran yang dipakai bersama oleh semua modul.</summary>
public static partial class SizeCatalog
{
    public static IReadOnlyList<SizeDef> All { get; } = Build();
    private static readonly Dictionary<string, SizeDef> ById = All.ToDictionary(s => s.Id);

    private static List<SizeDef> Build()
    {
        var list = new List<SizeDef>();
        foreach (var s in new[] { "S", "M", "L", "XL" }) list.Add(new($"KID_{s}", $"{s} Anak", true, list.Count));
        foreach (var s in new[] { "S", "M", "L", "XL", "2XL", "3XL", "4XL", "5XL", "6XL", "7XL", "8XL" })
            list.Add(new(s, s, false, list.Count));
        return list;
    }

    public static SizeDef? Find(string? id) => id != null && ById.TryGetValue(id, out var s) ? s : null;
    public static string DisplayOf(string id) => Find(id)?.Display ?? id;
    public static int OrderOf(string id) => Find(id)?.Order ?? int.MaxValue;

    /// <summary>Bentuk baku sebuah tulisan ukuran, mis. "xxl"→"2XL", "anak m"→"M ANAK".</summary>
    public static string NormalizeText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var parts = raw.Trim().Trim('<', '>').ToUpperInvariant()
            .Split([' ', '\t', '-', '_', '(', ')', '\u00A0'], StringSplitOptions.RemoveEmptyEntries);
        bool child = false;
        var rest = new List<string>();
        foreach (var p in parts)
        {
            if (p is "ANAK" or "KID" or "KIDS") child = true;
            else if (p is "DEWASA" or "ADULT" or "SIZE" or "UKURAN") continue;
            else rest.Add(p);
        }
        var body = string.Concat(rest);
        var m = MultiX().Match(body);
        if (m.Success) body = m.Groups[1].Length + "XL";
        if (body == "1XL") body = "XL";
        return child ? $"{body} ANAK".Trim() : body;
    }

    /// <summary>
    /// Mengubah teks menjadi ukuran katalog. Mengembalikan null bila tidak dikenal;
    /// ukuran tidak pernah ditebak (mis. "XXL Anak" tidak ada di katalog dan harus dipetakan pengguna lewat alias).
    /// </summary>
    public static SizeDef? Parse(string? raw, IReadOnlyDictionary<string, string>? aliases = null)
    {
        var key = NormalizeText(raw);
        if (key.Length == 0) return null;
        if (aliases != null && aliases.TryGetValue(key, out var target) && Find(target) is { } viaAlias) return viaAlias;
        return key.EndsWith(" ANAK") ? Find("KID_" + key[..^5]) : Find(key);
    }

    [GeneratedRegex("^(X{2,})L$")] private static partial Regex MultiX();
}
