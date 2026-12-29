using JerseyAutoTool.Core;

namespace JerseyAutoTool.Application;

public sealed class PatternCandidate
{
    public required ShapeInfo Shape { get; init; }
    public bool IsArtwork { get; init; }
    public string? SizeId { get; init; }
    public Dictionary<PieceRole, double> Scores { get; } = PieceRoles.All.ToDictionary(r => r, _ => 0d);
    public List<string> Evidence { get; } = [];
    /// <summary>Hanya terisi bila buktinya cukup kuat dan unggul jelas; bila tidak, pengguna yang memilih.</summary>
    public PieceRole? Role { get; set; }
    public IEnumerable<PieceRole> Likely => Scores.Where(s => s.Value >= 0.2).OrderByDescending(s => s.Value).Select(s => s.Key);
}

public sealed record DetectionResult(List<PatternCandidate> Patterns, List<PatternCandidate> Artworks, List<ClipMapping> Mappings, List<string> Issues);

/// <summary>
/// Mengenali potongan pola dari gabungan bukti: nama objek, nama anak, teks, layer, Group induk, kontur tertutup dan ukuran.
/// Hasil yang meragukan dilaporkan beserta kandidatnya, tidak pernah ditebak.
/// </summary>
public static class PatternDetector
{
    private const double Accept = 0.5, Lead = 0.15;
    private static readonly Dictionary<string, string> Words = new()
    {
        ["FRONT"] = "FRONT", ["DEPAN"] = "FRONT", ["BACK"] = "BACK", ["BELAKANG"] = "BACK",
        ["SLEEVE"] = "SLEEVE", ["LENGAN"] = "SLEEVE", ["TANGAN"] = "SLEEVE", ["LEFT"] = "LEFT", ["KIRI"] = "LEFT", ["RIGHT"] = "RIGHT", ["KANAN"] = "RIGHT",
        ["COLLAR"] = "COLLAR", ["KERAH"] = "COLLAR",
    };
    private static readonly HashSet<string> ArtworkWords = ["ARTWORK", "ART", "DESAIN", "DESIGN", "MOTIF", "GAMBAR", "IMAGE"];
    private static readonly HashSet<string> PatternWords = ["POLA", "PATTERN", "PATRUN", "CUT", "POTONG"];

    public static DetectionResult Detect(IReadOnlyList<ShapeInfo> selection, IReadOnlyDictionary<string, string>? sizeAliases = null, IReadOnlyDictionary<string, string>? roleAliases = null)
    {
        // Satu Group pembungkus seluruh pola: periksa isinya.
        while (selection.Count == 1 && selection[0].Kind == ShapeKind.Group && selection[0].Children.Count(c => c.Kind != ShapeKind.Text) > 1
               && !Tokens(selection[0].Name).Any(t => Words.ContainsKey(t)) && selection[0].Children.Any(c => c.Kind == ShapeKind.Group || Tokens(c.Name).Any(t => Words.ContainsKey(t))))
            selection = selection[0].Children;

        var patterns = new List<PatternCandidate>(); var artworks = new List<PatternCandidate>(); var issues = new List<string>();
        foreach (var s in selection)
        {
            if (s.Kind == ShapeKind.Text) continue;
            var own = Tokens(s.Name); var layer = Tokens(s.Layer);
            bool saysArt = own.Any(ArtworkWords.Contains) || layer.Any(ArtworkWords.Contains) && !own.Any(PatternWords.Contains);
            bool saysPattern = own.Any(PatternWords.Contains) || layer.Any(PatternWords.Contains);
            var container = PowerClipService.FindContainer(s);
            bool art = saysArt || !saysPattern && (container == null || s.Kind == ShapeKind.Bitmap || s.SelfAndDescendants().Any(x => x.Kind == ShapeKind.Bitmap));
            if (!art && container == null) { issues.Add($"{s.Caption}: bernama pola tetapi tidak memiliki kontur tertutup"); continue; }
            bool sleeve = own.Concat(layer).Any(t => Meaning(t) == "SLEEVE");
            var c = new PatternCandidate { Shape = s, IsArtwork = art, SizeId = art ? null : FindSize(s, own, sleeve, sizeAliases) };
            Score(c, own, 0.6, "nama objek");
            Score(c, s.Children.SelectMany(x => x.SelfAndDescendants()).SelectMany(x => Tokens(x.Name).Concat(Tokens(x.Text))).ToList(), 0.5, "isi Group");
            Score(c, layer, 0.35, "layer");
            (art ? artworks : patterns).Add(c);
        }
        foreach (var g in patterns.GroupBy(p => p.SizeId)) ScoreGeometry(g.ToList());
        foreach (var c in patterns.Concat(artworks)) Decide(c);

        foreach (var g in patterns.Where(p => p.Role != null).GroupBy(p => (p.Role, p.SizeId)).Where(g => g.Count() > 1).ToList())
        {
            issues.Add($"Ada {g.Count()} pola {PieceRoles.Display(g.Key.Role!.Value)}{SizeSuffix(g.Key.SizeId)}: {string.Join(", ", g.Select(x => x.Shape.Caption))}. Pilih salah satu.");
            foreach (var c in g) c.Role = null;
        }
        foreach (var c in patterns.Where(p => p.Role == null))
            issues.Add($"Pola {c.Shape.Caption}{SizeSuffix(c.SizeId)} belum pasti" + (c.Likely.Any() ? $"; kandidat: {string.Join(" / ", c.Likely.Select(PieceRoles.Display))}" : "; tentukan manual"));

        var mappings = new List<ClipMapping>();
        foreach (var p in patterns.Where(p => p.Role != null).OrderBy(p => SizeCatalog.OrderOf(p.SizeId ?? "")).ThenBy(p => p.Role))
        {
            var role = p.Role!.Value;
            var arts = artworks.Where(a => a.Role == role).ToList();
            bool shared = false;
            if (arts.Count == 0 && PieceRoles.IsSleeve(role))
            {
                // Artwork "LENGAN" tanpa sisi = satu desain untuk kedua lengan. Tidak dicerminkan.
                arts = artworks.Where(a => a.Role == null && a.Scores[PieceRole.LeftSleeve] >= 0.35 && a.Scores[PieceRole.LeftSleeve] == a.Scores[PieceRole.RightSleeve]).ToList();
                shared = arts.Count > 0;
            }
            var m = new ClipMapping { Role = role, SizeId = p.SizeId, PatternId = p.Shape.Id, PatternName = p.Shape.Name };
            if (arts.Count == 1) { m.ArtworkIds = [arts[0].Shape.Id]; m.ArtworkNames = [arts[0].Shape.Name]; }
            else
            {
                m.Enabled = false;
                issues.Add(arts.Count == 0 ? $"Artwork untuk {PieceRoles.Display(role)}{SizeSuffix(p.SizeId)} tidak ditemukan"
                    : $"Ada {arts.Count} artwork {(shared ? "lengan" : PieceRoles.Display(role))}: {string.Join(", ", arts.Select(a => a.Shape.Caption))}. Pilih manual.");
            }
            mappings.Add(m);
        }
        return new(patterns, artworks, mappings, issues.Distinct().ToList());

        string? Meaning(string token)
        {
            if (Words.TryGetValue(token, out var w)) return w;
            return roleAliases != null && roleAliases.TryGetValue(token, out var r) ? r.ToUpperInvariant() : null;
        }

        void Score(PatternCandidate c, List<string> tokens, double weight, string source)
        {
            var m = tokens.Select(Meaning).Where(x => x != null).ToHashSet();
            if (m.Count == 0) return;
            void Add(PieceRole r, double v) { c.Scores[r] += v; }
            bool sleeve = m.Contains("SLEEVE"), left = m.Contains("LEFT") || sleeve && tokens.Contains("KR"), right = m.Contains("RIGHT") || sleeve && tokens.Contains("KN");
            if (m.Contains("LEFT_SLEEVE")) Add(PieceRole.LeftSleeve, weight);
            if (m.Contains("RIGHT_SLEEVE")) Add(PieceRole.RightSleeve, weight);
            if (m.Contains("FRONT") && !sleeve) Add(PieceRole.Front, weight);
            if (m.Contains("BACK") && !sleeve) Add(PieceRole.Back, weight);
            if (m.Contains("COLLAR")) Add(PieceRole.Collar, weight);
            if (sleeve)
            {
                if (left == right) { Add(PieceRole.LeftSleeve, weight * 0.6); Add(PieceRole.RightSleeve, weight * 0.6); }
                else Add(left ? PieceRole.LeftSleeve : PieceRole.RightSleeve, weight);
            }
            c.Evidence.Add($"{source}: {string.Join("+", m)}");
        }
    }

    private static string SizeSuffix(string? size) => size == null ? "" : $" ({SizeCatalog.DisplayOf(size)})";

    internal static List<string> Tokens(string text) =>
        new string(text.ToUpperInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();

    private static string? FindSize(ShapeInfo s, List<string> tokens, bool sleeve, IReadOnlyDictionary<string, string>? aliases)
    {
        var fromText = s.SelfAndDescendants().Where(x => x.Kind == ShapeKind.Text).Select(x => SizeCatalog.Parse(x.Text, aliases)?.Id).Where(x => x != null).Distinct().ToList();
        if (fromText.Count == 1) return fromText[0];
        bool child = tokens.Any(t => t is "ANAK" or "KID" or "KIDS");
        // "L" pada lengan bisa berarti Left, jadi tidak dianggap ukuran.
        var hits = tokens.Where(t => !(sleeve && t == "L")).Select(t => SizeCatalog.Parse(child ? t + " ANAK" : t, aliases)?.Id).Where(x => x != null).Distinct().ToList();
        return hits.Count == 1 ? hits[0] : null;
    }

    private static void ScoreGeometry(List<PatternCandidate> set)
    {
        if (set.Count < 2) return;
        var bySize = set.OrderByDescending(c => c.Shape.Bounds.Area).ToList();
        double max = bySize[0].Shape.Bounds.Area;
        if (max <= 0) return;
        foreach (var c in set)
        {
            double r = c.Shape.Bounds.Area / max;
            if (r >= 0.7) { Add(c, PieceRole.Front, 0.2); Add(c, PieceRole.Back, 0.2); c.Evidence.Add("ukuran: badan"); }
            else if (r >= 0.12) { Add(c, PieceRole.LeftSleeve, 0.2); Add(c, PieceRole.RightSleeve, 0.2); c.Evidence.Add("ukuran: lengan"); }
            else { Add(c, PieceRole.Collar, 0.2); c.Evidence.Add("ukuran: kecil"); }
            // Nama bertentangan dengan ukuran: kurangi keyakinan supaya pengguna diminta memeriksa.
            if (r < 0.25) { Add(c, PieceRole.Front, -0.2); Add(c, PieceRole.Back, -0.2); }
        }
        static void Add(PatternCandidate c, PieceRole r, double v) => c.Scores[r] += v;
    }

    private static void Decide(PatternCandidate c)
    {
        var top = c.Scores.OrderByDescending(s => s.Value).Take(2).ToArray();
        double need = c.IsArtwork ? 0.35 : Accept;
        if (top[0].Value >= need - 1e-9 && top[0].Value - top[1].Value >= Lead) c.Role = top[0].Key;
    }
}
