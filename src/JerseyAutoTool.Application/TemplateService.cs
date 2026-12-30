using JerseyAutoTool.Core;
using JerseyAutoTool.Nesting;

namespace JerseyAutoTool.Application;

public sealed record TemplateScan(List<SizeTemplate> Templates, List<string> Problems, List<string> Warnings);

/// <summary>Membaca template jersey per ukuran dari seleksi CorelDRAW berdasarkan teks label (S, M, XL, S Anak, NAMAD, NAMAB, 00D, 00B).</summary>
public static class TemplateScanner
{
    public static readonly string[] LabelRoles = ["NAMAD", "NAMAB", "00D", "00B"];

    private sealed class Item
    {
        public required ShapeInfo Shape;
        public List<string> Sizes = [];
        public List<TemplateLabel> Labels = [];
        public bool LabelOnly;
        public int Parent = -1;
    }

    public static TemplateScan Scan(IReadOnlyList<ShapeInfo> selection, string design, string document, IReadOnlyDictionary<string, string>? aliases = null)
    {
        var problems = new List<string>(); var warnings = new List<string>();
        var items = new List<Item>();
        foreach (var s in selection)
        {
            var it = new Item { Shape = s };
            foreach (var (path, x) in ShapePath.Walk(s).Where(w => w.Shape.Kind == ShapeKind.Text))
            {
                var t = x.Text.Trim().ToUpperInvariant();
                if (LabelRoles.Contains(t)) it.Labels.Add(new() { Role = t, Path = path });
                else if (SizeCatalog.Parse(x.Text, aliases) is { } size) it.Sizes.Add(size.Id);
            }
            it.LabelOnly = s.Kind == ShapeKind.Text;
            items.Add(it);
        }

        // Objek lepas ditempelkan ke potongan terkecil yang memuat titik tengahnya.
        for (int a = 0; a < items.Count; a++)
        {
            var c = items[a];
            if (!c.LabelOnly && c.Sizes.Count > 0) continue;
            double best = double.MaxValue;
            for (int b = 0; b < items.Count; b++)
            {
                var p = items[b];
                if (a == b || p.LabelOnly || p.Shape.Bounds.Area <= c.Shape.Bounds.Area || !p.Shape.Bounds.Contains(c.Shape.Bounds.Center)) continue;
                if (c.Sizes.Count > 0 && p.Sizes.Count > 0 && !p.Sizes.Contains(c.Sizes[0])) continue;
                if (p.Shape.Bounds.Area < best) { best = p.Shape.Bounds.Area; c.Parent = b; }
            }
        }

        var clusters = items.Select((it, i) => (i, root: Root(i))).GroupBy(x => x.root).ToList();
        var templates = new Dictionary<string, SizeTemplate>();
        int noSize = 0;
        foreach (var g in clusters)
        {
            var members = g.Select(x => x.i).OrderByDescending(i => i == g.Key).ThenBy(i => i).Select(i => items[i]).ToList();
            var root = members[0];
            if (members.All(m => m.LabelOnly)) { warnings.Add($"Label {root.Shape.Caption} berada di luar semua potongan, diabaikan"); continue; }
            var sizes = members.SelectMany(m => m.Sizes).Distinct().ToList();
            if (sizes.Count == 0) { noSize++; continue; }
            if (sizes.Count > 1) { problems.Add($"{root.Shape.Caption} memuat lebih dari satu ukuran: {string.Join(", ", sizes.Select(SizeCatalog.DisplayOf))}"); continue; }
            if (!templates.TryGetValue(sizes[0], out var t)) templates[sizes[0]] = t = new() { SizeId = sizes[0], Design = design.Trim(), Document = document };
            t.Pieces.Add(new()
            {
                Name = root.Shape.Name, WidthMm = root.Shape.Bounds.Width, HeightMm = root.Shape.Bounds.Height,
                Members = members.Select(m => new TemplateMember { ShapeId = m.Shape.Id, Name = m.Shape.Name, Labels = m.Labels }).ToList(),
            });
        }
        if (noSize > 0) warnings.Add($"{noSize} objek tanpa label ukuran diabaikan");
        if (templates.Count == 0 && problems.Count == 0) problems.Add("Tidak ada label ukuran yang ditemukan. Setiap potongan harus memuat teks ukuran seperti M, XL atau S Anak.");
        return new(templates.Values.OrderBy(t => SizeCatalog.OrderOf(t.SizeId)).ToList(), problems, warnings);

        int Root(int i) { int guard = 0; while (items[i].Parent >= 0 && guard++ < items.Count) i = items[i].Parent; return i; }
    }
}

public sealed record ResolvedTemplate(SizeTemplate Template, double ScaleX, double ScaleY);

public static class TemplateResolver
{
    /// <summary>Template untuk ukuran + desain. Desain khusus didahulukan, lalu template umum. Null bila tidak ada; ukuran lain tidak pernah dipakai diam-diam.</summary>
    public static ResolvedTemplate? Resolve(IReadOnlyList<SizeTemplate> all, string sizeId, string design)
    {
        SizeTemplate? Find(string size, string d) => all.FirstOrDefault(t => t.SizeId == size && t.Design.Equals(d, StringComparison.OrdinalIgnoreCase));
        var t = (design.Length > 0 ? Find(sizeId, design) : null) ?? Find(sizeId, "");
        if (t == null) return null;
        if (t.ScaleFromSizeId == null) return t.Pieces.Count > 0 ? new(t, 1, 1) : null;
        var src = Find(t.ScaleFromSizeId, t.Design) ?? Find(t.ScaleFromSizeId, "");
        return src is { ScaleFromSizeId: null, Pieces.Count: > 0 } ? new(src, t.ScaleX, t.ScaleY) : null;
    }

    public static List<string> Validate(IReadOnlyList<SizeTemplate> all, IEnumerable<ProductionUnit> units, ICorelDraw? corel = null)
    {
        var errors = new List<string>();
        var checkedTemplates = new HashSet<SizeTemplate>();
        foreach (var g in units.GroupBy(u => (u.SizeId, u.Design)))
        {
            var label = $"{SizeCatalog.DisplayOf(g.Key.SizeId ?? "?")}{(g.Key.Design.Length > 0 ? $" desain {g.Key.Design}" : "")}";
            var r = g.Key.SizeId == null ? null : Resolve(all, g.Key.SizeId, g.Key.Design);
            if (r == null) { errors.Add($"Belum ada template untuk {label} ({g.Count()} jersey)"); continue; }
            if (corel == null || !checkedTemplates.Add(r.Template)) continue;
            if (r.Template.Pieces.FirstOrDefault(p => !Matches(corel, p)) is { } wrong)
                errors.Add($"Template {label}{(wrong.Name.Length > 0 ? $" ({wrong.Name})" : "")} tidak cocok dengan dokumen aktif (asal: {r.Template.Document}). Buka dokumennya, atau set ulang template bila polanya sudah diubah.");
        }
        return errors;
    }

    /// <summary>
    /// Id objek hanya unik di dalam satu dokumen dan pola sering tidak bernama,
    /// jadi ukuran potongan dan isi label ikut dicocokkan agar objek dokumen lain tidak dikira template.
    /// </summary>
    private static bool Matches(ICorelDraw corel, TemplatePiece piece)
    {
        for (int i = 0; i < piece.Members.Count; i++)
        {
            var m = piece.Members[i];
            if (corel.Peek(m.ShapeId) is not { } s || s.Name != m.Name) return false;
            if (i == 0 && (Math.Abs(s.Bounds.Width - piece.WidthMm) > 0.5 || Math.Abs(s.Bounds.Height - piece.HeightMm) > 0.5)) return false;
            foreach (var l in m.Labels)
            {
                try { if (corel.Peek(corel.Descend(m.ShapeId, l.Path))?.Text.Trim().ToUpperInvariant() != l.Role) return false; }
                catch (CorelException) { return false; }
            }
        }
        return true;
    }
}

/// <summary>Membuat jersey polos maupun bernama dari template tiap ukuran.</summary>
public sealed class JerseyGenerator(GeneratedRegistry registry)
{
    public OperationReport Run(ICorelDraw corel, IReadOnlyList<ProductionUnit> units, IReadOnlyList<SizeTemplate> templates, JerseyTextSettings text,
        bool upperCase, IProgress<WorkProgress>? progress, CancellationToken ct)
    {
        if (units.Count == 0) throw new ArgumentException("Tidak ada order yang valid.");
        var errors = TemplateResolver.Validate(templates, units, corel);
        if (errors.Count > 0) throw new CorelException(string.Join(Environment.NewLine, errors));

        var report = new OperationReport();
        var created = new List<int>();
        var items = new List<GeneratedItem>();
        var outlines = new Dictionary<string, (Outline Outline, Box Box)>();
        corel.Batch("JAT Generate Jersey", () =>
        {
            try
            {
                var old = registry.Items(GeneratedKind.Jersey).SelectMany(i => i.Ids)
                    .Concat(corel.ListGenerated().Where(g => JatNames.IsSheet(g.Name, nameof(GeneratedKind.Jersey))).Select(g => g.Id)).ToHashSet();
                var page = corel.PageBounds(old) ?? default;
                double x = page.Right + 200, y = page.Top;
                foreach (var u in units)
                {
                    ct.ThrowIfCancellationRequested();
                    progress?.Report(new("Generate jersey", u.Index - 1, units.Count));
                    var r = TemplateResolver.Resolve(templates, u.SizeId!, u.Design)!;
                    double rowH = 0, px = x;
                    for (int p = 0; p < r.Template.Pieces.Count; p++)
                    {
                        var item = BuildPiece(corel, u, r, p, text, upperCase, created, outlines, report);
                        var b = corel.Bounds(item.Ids[0]) ?? throw new CorelException($"{item.Label}: potongan hilang setelah teksnya diganti.");
                        corel.Move(item.Ids[0], px - b.Left, y - b.Top);
                        item.KnownBox = b.Offset(px - b.Left, y - b.Top);
                        px += b.Width + 30; rowH = Math.Max(rowH, b.Height);
                        items.Add(item);
                    }
                    y -= rowH + 30;
                }
            }
            catch
            {
                Cleanup.Delete(corel, created);
                throw;
            }
            // Hasil lama baru dihapus setelah semua hasil baru lengkap.
            int removed = registry.DeleteExisting(corel, GeneratedKind.Jersey, report);
            if (removed > 0) report.Warnings.Add($"{removed} potongan hasil generate sebelumnya diganti");
        });
        registry.Replace(GeneratedKind.Jersey, items);
        report.Successes.Add($"{units.Count} jersey dibuat ({items.Count} potongan)");
        report.Successes.AddRange(units.GroupBy(u => u.SizeId!).OrderBy(g => SizeCatalog.OrderOf(g.Key)).Select(g => $"{SizeCatalog.DisplayOf(g.Key)}: {g.Count()} pcs"));
        return report;
    }

    private static GeneratedItem BuildPiece(ICorelDraw corel, ProductionUnit u, ResolvedTemplate r, int pieceIndex, JerseyTextSettings settings, bool upperCase,
        List<int> created, Dictionary<string, (Outline Outline, Box Box)> outlines, OperationReport report)
    {
        var piece = r.Template.Pieces[pieceIndex];
        string key = $"{r.Template.Design}|{r.Template.SizeId}|{pieceIndex}|{r.ScaleX}|{r.ScaleY}";
        var center = corel.Bounds(piece.Members[0].ShapeId)!.Value.Center;
        if (!outlines.TryGetValue(key, out var geo))
        {
            var o = corel.ReadOutline(piece.Members[0].ShapeId);
            geo = (new(o.Parts.Select(p => p.Select(q => new Pt((q.X - center.X) * r.ScaleX, (q.Y - center.Y) * r.ScaleY)).ToArray())), default);
            outlines[key] = geo;
        }

        var ids = new List<int>();
        var labels = new List<(ShapeInfo Shape, string Role, bool IsMember)>();
        foreach (var m in piece.Members)
        {
            var src = corel.Peek(m.ShapeId)!;
            int id = corel.Duplicate(m.ShapeId);
            created.Add(id); ids.Add(id);
            corel.Rename(id, JatNames.Jersey(u.Index, pieceIndex + 1, u.Label));
            if (r.ScaleX != 1 || r.ScaleY != 1)
                corel.Resize(id, src.Bounds.Width * r.ScaleX, src.Bounds.Height * r.ScaleY,
                    new(center.X + (src.Bounds.Center.X - center.X) * r.ScaleX, center.Y + (src.Bounds.Center.Y - center.Y) * r.ScaleY));
            labels.AddRange(m.Labels.Select(l => (corel.Peek(corel.Descend(id, l.Path))!, l.Role, l.Path.Count == 0)));
        }

        bool inside = true;
        foreach (var (shape, role, isMember) in labels)
        {
            if (!settings.Rules.TryGetValue(role, out var rule) || !rule.Enabled) continue;
            string value = role.StartsWith("NAMA") ? (upperCase ? u.Name.ToUpperInvariant() : u.Name) : u.Number;
            if (value.Length == 0)
            {
                // Data kosong: label dihapus agar tulisan contoh tidak ikut tercetak.
                corel.Rename(shape.Id, JatNames.Temp); corel.DeleteGenerated(shape.Id);
                if (isMember) ids.Remove(shape.Id);
                continue;
            }
            corel.SetText(shape.Id, value);
            var b = corel.Bounds(shape.Id)!.Value;
            var (w, h) = TextFit.Apply(b.Width, b.Height, rule.Fit, rule.MaxWidthMm, rule.MaxHeightMm);
            corel.Resize(shape.Id, w, h, shape.Bounds.Center);
            var c = shape.Bounds.Center;
            var box = Outline.FromBox(new(c.X - w / 2 - center.X, c.Y - h / 2 - center.Y, c.X + w / 2 - center.X, c.Y + h / 2 - center.Y));
            if (PolygonOps.IntersectionAreaMm2(box, geo.Outline) < box.Area - 0.5)
            {
                inside = false;
                report.Warnings.Add($"{u.Label}: teks {role} \"{value}\" melewati tepi pola");
            }
        }

        int root = ids[0];
        if (ids.Count > 1) { root = corel.Group(ids, JatNames.Jersey(u.Index, pieceIndex + 1, u.Label)); created.Add(root); }
        return new()
        {
            Kind = GeneratedKind.Jersey, Unit = u.Index, Ids = [root], IsGroup = ids.Count > 1, GeometryKey = inside ? key : null,
            Label = $"{u.Index:000} {u.Label} · {(piece.Name.Length > 0 ? piece.Name : $"potongan {pieceIndex + 1}")}",
        };
    }
}
