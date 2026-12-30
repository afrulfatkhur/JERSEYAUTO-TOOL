using JerseyAutoTool.Core;

namespace JerseyAutoTool.Application;

/// <summary>Menyusun rencana objek nama/nomor. Murni data sehingga pratinjau dan hasil CorelDRAW memakai rencana yang sama.</summary>
public static class NopungPlanner
{
    public static bool NeedsName(GeneratorMode m) => m is GeneratorMode.NameOnly or GeneratorMode.NameAndNumber or GeneratorMode.DoubleNameShadow or GeneratorMode.NameNumberGroup;
    public static bool NeedsNumber(GeneratorMode m) => m is GeneratorMode.NumberOnly or GeneratorMode.NameAndNumber or GeneratorMode.NameNumberGroup;

    public static List<GeneratedUnitPlan> Plan(IEnumerable<ProductionUnit> units, GeneratorSettings s, OperationReport? report = null)
    {
        var plans = new List<GeneratedUnitPlan>();
        foreach (var u in units)
        {
            string name = s.UpperCase ? u.Name.ToUpperInvariant() : u.Name;
            string second = s.SecondaryText.Trim().Length > 0 ? s.SecondaryText.Trim() : u.Group;
            if (s.UpperCase) second = second.ToUpperInvariant();
            var e = new List<TextElement>();
            switch (s.Mode)
            {
                case GeneratorMode.DoubleNameShadow:
                    if (name.Length > 0)
                    {
                        // Urutan tumpukan: bayangan paling belakang, lalu nama kedua, lalu nama utama.
                        var shadow = s.Name.Clone(); shadow.Fill = s.ShadowColor; shadow.OutlineWidthMm = 0;
                        e.Add(new(ElementKind.Shadow, name, shadow, s.ShadowOffsetX, s.ShadowOffsetY));
                        if (second.Length > 0) e.Add(new(ElementKind.SecondaryName, second, s.SecondaryName));
                        e.Add(new(ElementKind.Name, name, s.Name));
                    }
                    break;
                case GeneratorMode.ObjectOnly: break;
                default:
                    if (NeedsNumber(s.Mode) && u.Number.Length > 0) e.Add(new(ElementKind.Number, u.Number, s.Number));
                    if (NeedsName(s.Mode) && name.Length > 0) e.Add(new(ElementKind.Name, name, s.Name));
                    break;
            }
            if (e.Count == 0 && s.Mode != GeneratorMode.ObjectOnly)
            {
                report?.Warnings.Add($"Baris {u.SourceRow}: tidak ada data yang dibutuhkan mode ini, dilewati");
                continue;
            }
            bool grouped = s.Mode is GeneratorMode.NameNumberGroup or GeneratorMode.DoubleNameShadow;
            plans.Add(new(plans.Count + 1, JatNames.Nopung(plans.Count + 1, "GROUP"), u, e, grouped));
        }
        return plans;
    }

    public static string PartName(ElementKind k) => k switch
    {
        ElementKind.Name => "NAME", ElementKind.SecondaryName => "NAME2", ElementKind.Shadow => "SHADOW", _ => "NUMBER",
    };

    /// <summary>Pusat objek teks dari posisi jangkar dan perataan.</summary>
    public static Pt CenterFor(TextElement e, double width)
    {
        double dx = e.Style.Align switch { HAlign.Left => width / 2, HAlign.Right => -width / 2, _ => 0 };
        return new(e.Style.X + dx + e.OffsetX, e.Style.Y + e.OffsetY);
    }

    public static (double W, double H) SizeFor(TextStyle s, double w, double h) =>
        TextFit.Apply(w * s.Scale, h * s.Scale, s.Fit, s.MaxWidthMm, s.MaxHeightMm);

    public static string? Validate(GeneratorSettings s)
    {
        foreach (var t in new[] { s.Name, s.SecondaryName, s.Number })
        {
            if (t.Font.Trim().Length == 0) return "Font wajib dipilih.";
            if (!(t.HeightMm > 0) || !(t.Scale > 0)) return "Tinggi huruf dan skala harus lebih dari 0.";
            if (t.MaxHeightMm < 0 || t.MaxWidthMm < 0 || t.OutlineWidthMm < 0) return "Batas ukuran dan tebal outline tidak boleh negatif.";
        }
        return null;
    }
}

public sealed class NopungGenerator(GeneratedRegistry registry)
{
    private const double RowGap = 40;

    public OperationReport Run(ICorelDraw corel, IReadOnlyList<ProductionUnit> units, GeneratorSettings s, int objectCopies,
        IProgress<WorkProgress>? progress, CancellationToken ct)
    {
        var report = new OperationReport();
        if (NopungPlanner.Validate(s) is { } err) throw new ArgumentException(err);

        var templates = new List<ShapeInfo>();
        if (s.Mode == GeneratorMode.ObjectOnly || s.UseCorelTemplate)
        {
            templates = corel.ReadSelection().Where(x => !JatNames.IsGenerated(x.Name)).ToList();
            if (templates.Count == 0) throw new CorelException("Pilih objek/Group template di CorelDRAW terlebih dahulu.");
        }

        var plans = s.Mode == GeneratorMode.ObjectOnly ? [] : NopungPlanner.Plan(units, s, report);
        if (s.Mode != GeneratorMode.ObjectOnly && plans.Count == 0) throw new ArgumentException("Tidak ada data yang bisa digenerate. Isi order terlebih dahulu.");
        if (s.Mode == GeneratorMode.ObjectOnly && objectCopies is < 1 or > 5000) throw new ArgumentException("Jumlah salinan harus 1–5000.");
        TemplateTexts? template = s is { UseCorelTemplate: true, Mode: not GeneratorMode.ObjectOnly } ? TemplateTexts.Find(templates, s.Mode) : null;

        var created = new List<int>();
        var items = new List<GeneratedItem>();
        corel.Batch("JAT Nopung Generator", () =>
        {
            try
            {
                var start = Origin(corel, registry, s.ReplacePrevious);
                var cursor = new Cursor(start);
                int total = s.Mode == GeneratorMode.ObjectOnly ? objectCopies : plans.Count;
                for (int i = 0; i < total; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    progress?.Report(new("Generate objek", i, total));
                    if (s.Mode == GeneratorMode.ObjectOnly) items.Add(CopyObjects(corel, templates, i + 1, cursor, created));
                    else if (template != null) items.Add(FromTemplate(corel, template, plans[i], s, cursor, created, report));
                    else items.AddRange(FromStyles(corel, plans[i], s, cursor, created));
                }
                // Hasil lama baru dihapus setelah hasil baru lengkap, sehingga kegagalan tidak menghilangkan apa pun.
                if (s.ReplacePrevious)
                {
                    int removed = registry.DeleteExisting(corel, GeneratedKind.Nopung);
                    if (removed > 0) report.Warnings.Add($"{removed} objek hasil generate sebelumnya diganti");
                }
            }
            catch
            {
                Cleanup.Delete(corel, created);
                throw;
            }
        });
        registry.Replace(GeneratedKind.Nopung, items, keepOld: !s.ReplacePrevious);
        report.Successes.Add($"{(s.Mode == GeneratorMode.ObjectOnly ? objectCopies : plans.Count)} unit dibuat ({items.Count} objek siap di-layout)");
        return report;
    }

    /// <summary>Area kosong di kanan semua objek dokumen.</summary>
    internal static Pt Origin(ICorelDraw corel, GeneratedRegistry reg, bool ignoreOld)
    {
        var old = ignoreOld ? reg.Items(GeneratedKind.Nopung).SelectMany(i => i.Ids).ToHashSet() : [];
        var boxes = corel.ReadPage().Where(x => !old.Contains(x.Id)).Select(x => x.Bounds).ToList();
        return boxes.Count == 0 ? new(0, 0) : new(Box.Of(boxes).Right + 100, Box.Of(boxes).Top);
    }

    private sealed class Cursor(Pt start)
    {
        private double _x = start.X, _y = start.Y, _row;
        /// <summary>Menata hasil sementara dalam baris selebar 2 meter agar tidak bertumpuk sebelum di-layout.</summary>
        public Pt Next(double w, double h)
        {
            if (_x > start.X && _x + w > start.X + 2000) { _x = start.X; _y -= _row + RowGap; _row = 0; }
            var p = new Pt(_x, _y);
            _x += w + RowGap; _row = Math.Max(_row, h);
            return p;
        }
    }

    private static void PlaceAt(ICorelDraw corel, IReadOnlyList<int> ids, Cursor cursor)
    {
        var b = Box.Of(ids.Select(id => corel.Bounds(id)!.Value));
        var p = cursor.Next(b.Width, b.Height);
        foreach (int id in ids) corel.Move(id, p.X - b.Left, p.Y - b.Top);
    }

    private static List<GeneratedItem> FromStyles(ICorelDraw corel, GeneratedUnitPlan plan, GeneratorSettings s, Cursor cursor, List<int> created)
    {
        var ids = new List<int>();
        foreach (var e in plan.Elements)
        {
            int id = corel.CreateText(e.Text, e.Style, JatNames.Nopung(plan.Index, NopungPlanner.PartName(e.Kind)));
            created.Add(id); ids.Add(id);
            var b = corel.Bounds(id)!.Value;
            var (w, h) = NopungPlanner.SizeFor(e.Style, b.Width, b.Height);
            corel.Resize(id, w, h, NopungPlanner.CenterFor(e, w));
        }
        PlaceAt(corel, ids, cursor);
        if (plan.Grouped && ids.Count > 1)
        {
            int g = corel.Group(ids, plan.GroupName);
            created.Add(g);
            return [new() { Kind = GeneratedKind.Nopung, Unit = plan.Index, Label = plan.Source.Label, Ids = [g], LockRotation = s.LockTextRotation, IsGroup = true }];
        }
        return ids.Select((id, i) => new GeneratedItem
        {
            Kind = GeneratedKind.Nopung, Unit = plan.Index, Ids = [id], LockRotation = s.LockTextRotation,
            Label = ids.Count == 1 ? plan.Source.Label : $"{plan.Source.Label} · {plan.Elements[i].Text}",
        }).ToList();
    }

    private static GeneratedItem CopyObjects(ICorelDraw corel, List<ShapeInfo> source, int index, Cursor cursor, List<int> created)
    {
        var ids = new List<int>();
        foreach (var t in source) { int id = corel.Duplicate(t.Id); corel.Rename(id, JatNames.Nopung(index, "OBJECT")); ids.Add(id); created.Add(id); }
        if (ids.Count > 1) { int g = corel.Group(ids, JatNames.Nopung(index, "OBJECT")); ids = [g]; created.Add(g); }
        PlaceAt(corel, ids, cursor);
        return new() { Kind = GeneratedKind.Nopung, Unit = index, Label = $"Objek {index}", Ids = ids, IsGroup = source.Count > 1 };
    }

    /// <summary>
    /// Alur Nopung Generator lama: Group berisi layer nama (huruf) dan layer nomor (angka), boleh dobel untuk bayangan.
    /// Isi teks diganti, sedangkan font, warna, outline dan efek tetap milik template.
    /// </summary>
    private static GeneratedItem FromTemplate(ICorelDraw corel, TemplateTexts t, GeneratedUnitPlan plan, GeneratorSettings s, Cursor cursor, List<int> created, OperationReport report)
    {
        int id = corel.Duplicate(t.Root.Id);
        created.Add(id);
        corel.Rename(id, plan.GroupName);
        string name = s.UpperCase ? plan.Source.Name.ToUpperInvariant() : plan.Source.Name;
        Fill(t.NamePaths, NopungPlanner.NeedsName(s.Mode) ? name : "", s.Name);
        Fill(t.NumberPaths, NopungPlanner.NeedsNumber(s.Mode) ? plan.Source.Number : "", s.Number);
        PlaceAt(corel, [id], cursor);
        return new() { Kind = GeneratedKind.Nopung, Unit = plan.Index, Label = plan.Source.Label, Ids = [id], LockRotation = s.LockTextRotation, IsGroup = t.Root.Kind == ShapeKind.Group };

        void Fill(List<List<int>> paths, string value, TextStyle style)
        {
            // Semua target dicari sebelum ada yang dihapus agar indeks anak tidak bergeser.
            var targets = paths.Select(p => corel.Peek(corel.Descend(id, p))!).ToList();
            foreach (var x in targets)
            {
                if (value.Length == 0)
                {
                    if (x.Id == id) throw new CorelException("Data teks kosong untuk template satu teks.");
                    corel.Rename(x.Id, JatNames.Temp); corel.DeleteGenerated(x.Id);
                }
                else corel.SetText(x.Id, value);
            }
            if (value.Length == 0) return;
            // Satu faktor skala untuk semua layer pasangan agar bayangan tetap menempel.
            var sizes = targets.Select(x => corel.Bounds(x.Id)!.Value).ToList();
            double w = sizes.Max(b => b.Width), h = sizes.Max(b => b.Height);
            var (nw, nh) = TextFit.Apply(w, h, style.Fit, style.MaxWidthMm, style.MaxHeightMm);
            for (int i = 0; i < targets.Count; i++)
                corel.Resize(targets[i].Id, sizes[i].Width * nw / w, sizes[i].Height * nh / h, targets[i].Bounds.Center);
        }
    }

    private sealed record TemplateTexts(ShapeInfo Root, List<List<int>> NamePaths, List<List<int>> NumberPaths)
    {
        public static TemplateTexts Find(List<ShapeInfo> selection, GeneratorMode mode)
        {
            if (selection.Count != 1) throw new CorelException("Template harus satu Group. Gabungkan dulu semua teks template (Ctrl+G) lalu pilih Group tersebut.");
            var root = selection[0];
            var names = new List<List<int>>(); var numbers = new List<List<int>>();
            foreach (var (path, shape) in ShapePath.Walk(root).Where(x => x.Shape.Kind == ShapeKind.Text && x.Shape.Text.Trim().Length > 0))
            {
                if (shape.Text.Trim().All(char.IsAsciiDigit)) numbers.Add(path);
                else if (shape.Text.Any(char.IsLetter)) names.Add(path);
            }
            if (NopungPlanner.NeedsName(mode) && names.Count == 0) throw new CorelException("Template tidak memuat teks nama (huruf), mis. NAMA.");
            if (NopungPlanner.NeedsNumber(mode) && numbers.Count == 0) throw new CorelException("Template tidak memuat teks nomor (angka), mis. 00.");
            return new(root, names, numbers);
        }
    }
}

internal static class ShapePath
{
    public static IEnumerable<(List<int> Path, ShapeInfo Shape)> Walk(ShapeInfo root, List<int>? path = null)
    {
        path ??= [];
        yield return (path, root);
        for (int i = 0; i < root.Children.Count; i++)
            foreach (var x in Walk(root.Children[i], [.. path, i + 1])) yield return x;
    }
}

internal static class Cleanup
{
    /// <summary>Menghapus objek sementara; urutan terbalik supaya Group dihapus sebelum anggotanya.</summary>
    public static void Delete(ICorelDraw corel, IEnumerable<int> ids)
    {
        foreach (int id in ids.Reverse())
        {
            try { if (corel.Peek(id) is { } s && JatNames.IsGenerated(s.Name)) corel.DeleteGenerated(id); }
            catch (Exception ex) { Serilog.Log.Warning(ex, "Objek sementara {Id} tidak bisa dihapus", id); }
        }
    }
}
