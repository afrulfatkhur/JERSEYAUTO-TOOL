using JerseyAutoTool.Core;
using Serilog;

namespace JerseyAutoTool.Application;

public sealed record ClipOutput(ClipMapping Mapping, int OutputId, int ContainerId);
public sealed record ClipFit(double Width, double Height, Pt Center);

/// <summary>
/// PowerClip otomatis. Pola dan artwork asli tidak pernah diubah: hasil dibuat dari salinan pola,
/// diperiksa setelah jadi, dan salinan yang gagal dibersihkan.
/// </summary>
public sealed class PowerClipService(GeneratedRegistry registry)
{
    private List<ClipOutput> _last = [];
    public IReadOnlyList<ClipOutput> LastOutputs => _last;

    /// <summary>Kontur tertutup terbesar di dalam objek pola; itulah wadah PowerClip.</summary>
    public static ShapeInfo? FindContainer(ShapeInfo s) => s.SelfAndDescendants()
        .Where(x => x.HasClosedCurve && x.Kind is ShapeKind.Curve or ShapeKind.Rectangle or ShapeKind.Ellipse or ShapeKind.Polygon && x.HasClosedCurve)
        .OrderByDescending(x => x.Bounds.Area).FirstOrDefault();

    /// <summary>Ukuran dan posisi artwork. Perbandingan sisi artwork selalu dipertahankan.</summary>
    public static ClipFit Fit(double artWidth, double artHeight, Box pattern, ClipMapping m)
    {
        if (artWidth <= 0 || artHeight <= 0) throw new ArgumentException("Ukuran artwork tidak valid.");
        double sx = pattern.Width / artWidth, sy = pattern.Height / artHeight;
        double s = m.Policy switch
        {
            FitPolicy.Cover => Math.Max(sx, sy), FitPolicy.Contain => Math.Min(sx, sy),
            FitPolicy.FitWidth => sx, FitPolicy.FitHeight => sy, _ => 1,
        } * m.Scale;
        var c = pattern.Center;
        return new(artWidth * s, artHeight * s, new(c.X + m.OffsetX, c.Y + m.OffsetY));
    }

    public static List<string> Validate(ICorelDraw corel, IReadOnlyList<ClipMapping> mappings)
    {
        var errors = new List<string>();
        var active = mappings.Where(m => m.Enabled).ToList();
        if (active.Count == 0) errors.Add("Tidak ada pemetaan yang aktif.");
        foreach (var g in active.GroupBy(m => m.PatternId).Where(g => g.Count() > 1)) errors.Add($"Pola #{g.Key} dipetakan lebih dari sekali.");
        foreach (var m in active)
        {
            string who = Name(m);
            var p = corel.Read(m.PatternId);
            if (p == null) { errors.Add($"{who}: pola tidak ditemukan di dokumen aktif."); continue; }
            var c = FindContainer(p);
            if (c == null) errors.Add($"{who}: pola tidak memiliki kontur tertutup.");
            else if (c.IsPowerClip) errors.Add($"{who}: pola sudah berisi PowerClip. Pakai pola yang masih kosong.");
            if (m.ArtworkIds.Count == 0) errors.Add($"{who}: artwork belum dipilih.");
            foreach (int a in m.ArtworkIds)
                if (corel.Peek(a) == null) errors.Add($"{who}: artwork #{a} tidak ditemukan.");
                else if (a == m.PatternId) errors.Add($"{who}: artwork dan pola adalah objek yang sama.");
            if (!(m.Scale > 0)) errors.Add($"{who}: skala harus lebih dari 0.");
        }
        return errors;
    }

    public static string Name(ClipMapping m) => PieceRoles.Display(m.Role) + (m.SizeId == null ? "" : $" {SizeCatalog.DisplayOf(m.SizeId)}");

    public OperationReport Apply(ICorelDraw corel, IReadOnlyList<ClipMapping> mappings, double outputDx, double outputDy, IProgress<WorkProgress>? progress, CancellationToken ct)
    {
        var errors = Validate(corel, mappings);
        if (errors.Count > 0) throw new CorelException(string.Join(Environment.NewLine, errors));
        var report = new OperationReport();
        var active = mappings.Where(m => m.Enabled).ToList();
        var outputs = new List<ClipOutput>();
        corel.Batch("JAT Auto PowerClip", () =>
        {
            var existing = corel.ListGenerated().ToLookup(g => JatNames.SplitAngle(g.Name).Name);
            for (int i = 0; i < active.Count; i++)
            {
                if (ct.IsCancellationRequested) { report.Warnings.Add("Dibatalkan pengguna; sisa pola tidak diproses"); break; }
                var m = active[i];
                progress?.Report(new($"PowerClip {Name(m)}", i, active.Count));
                try
                {
                    var o = ClipOne(corel, m, outputDx, outputDy, existing[ClipName(m)].Select(g => g.Id).ToList(), report);
                    outputs.Add(o);
                    report.Successes.Add($"{Name(m)}: artwork terpotong tepat pada kontur pola");
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "PowerClip {Piece} gagal", Name(m));
                    report.Failures.Add($"{Name(m)}: {ex.Message}");
                }
            }
        });
        // Coba ulang sebagian pola tidak menghilangkan catatan pola lain yang masih ada.
        var redone = outputs.Select(o => ClipName(o.Mapping)).ToHashSet();
        _last = _last.Where(o => !redone.Contains(ClipName(o.Mapping)) && corel.Peek(o.OutputId) != null).Concat(outputs).ToList();
        Publish();
        return report;
    }

    private static string ClipName(ClipMapping m) => JatNames.Clip(m.Role, m.SizeId, m.PatternId);

    private void Publish() => registry.Replace(GeneratedKind.Clip, _last.Select((o, i) => new GeneratedItem
    {
        Kind = GeneratedKind.Clip, Unit = i + 1, Label = Name(o.Mapping), Ids = [o.OutputId], IsGroup = o.OutputId != o.ContainerId,
    }));

    private static ClipOutput ClipOne(ICorelDraw corel, ClipMapping m, double dx, double dy, List<int> previous, OperationReport report)
    {
        var pattern = corel.Read(m.PatternId)!;
        var source = FindContainer(pattern)!;
        double sourceArea = corel.ReadOutline(source.Id).Area;
        var path = ShapePath.Walk(pattern).First(x => x.Shape.Id == source.Id).Path;
        var before = m.ArtworkIds.Append(m.PatternId).ToDictionary(id => id, id => corel.Bounds(id)!.Value);
        string name = ClipName(m);
        var temp = new List<int>();
        try
        {
            int output = corel.Duplicate(m.PatternId);
            temp.Add(output);
            corel.Rename(output, JatNames.Temp);
            if (dx != 0 || dy != 0) corel.Move(output, dx, dy);
            var container = corel.Peek(corel.Descend(output, path))!;

            var staged = new List<int>();
            foreach (int a in m.ArtworkIds)
            {
                int id = corel.Duplicate(a);
                corel.Rename(id, JatNames.Temp);
                staged.Add(id); temp.Add(id);
            }
            int art = staged[0];
            if (staged.Count > 1) { art = corel.Group(staged, JatNames.Temp); temp.Add(art); }
            if (m.Mirror) corel.MirrorHorizontal(art);
            if (m.RotationDegrees != 0) corel.Rotate(art, m.RotationDegrees, corel.Bounds(art)!.Value.Center);
            var ab = corel.Bounds(art)!.Value;
            var fit = Fit(ab.Width, ab.Height, container.Bounds, m);
            corel.Resize(art, fit.Width, fit.Height, fit.Center);
            corel.PowerClip(art, container.Id);

            // Pemeriksaan hasil; sukses hanya dilaporkan bila semuanya benar.
            var after = corel.Peek(container.Id) ?? throw new CorelException("wadah hilang setelah PowerClip");
            if (corel.PowerClipContentCount(container.Id) < 1) throw new CorelException("CorelDRAW tidak memasukkan artwork ke dalam pola");
            if (!after.Bounds.Near(source.Bounds.Offset(dx, dy), 0.2)) throw new CorelException("ukuran atau posisi pola berubah setelah PowerClip");
            double area = corel.ReadOutline(container.Id).Area;
            if (Math.Abs(area - sourceArea) > Math.Max(1, sourceArea * 0.001)) throw new CorelException("kontur pola berubah setelah PowerClip");
            foreach (var (id, box) in before)
                if (corel.Peek(id) is not { } s || !s.Bounds.Near(box, 0.05)) throw new CorelException($"objek asli #{id} berubah");

            // Hasil lama pola yang sama diganti, jadi menjalankan ulang tidak menumpuk duplikat.
            corel.Rename(output, name);
            foreach (int id in previous)
            {
                try { corel.DeleteGenerated(id); }
                catch (Exception ex) { Log.Warning(ex, "Hasil PowerClip lama #{Id} tidak bisa dihapus", id); report.Warnings.Add($"{Name(m)}: hasil lama tidak bisa dihapus, hapus manual"); }
            }
            return new(m, output, container.Id);
        }
        catch
        {
            Cleanup.Delete(corel, temp);
            throw;
        }
    }

    /// <summary>Menghapus hasil PowerClip; pola dan artwork asli tetap seperti semula.</summary>
    public int Rollback(ICorelDraw corel)
    {
        int n = 0;
        corel.Batch("JAT Rollback PowerClip", () =>
        {
            foreach (var o in _last)
                if (corel.Peek(o.OutputId) is { } s && JatNames.IsGenerated(s.Name)) { corel.DeleteGenerated(o.OutputId); n++; }
        });
        _last = [];
        Publish();
        return n;
    }

    /// <summary>
    /// Memastikan artwork asli masih ada. Bila artwork asli terhapus pengguna, isinya dikeluarkan dari salinan hasil PowerClip.
    /// </summary>
    public OperationReport RestoreArtwork(ICorelDraw corel)
    {
        var r = new OperationReport();
        if (_last.Count == 0) { r.Warnings.Add("Belum ada hasil PowerClip pada sesi ini."); return r; }
        var done = new HashSet<string>();
        corel.Batch("JAT Pulihkan Artwork", () =>
        {
            foreach (var o in _last)
            {
                var missing = o.Mapping.ArtworkIds.Where(id => corel.Peek(id) == null).ToList();
                if (!done.Add(string.Join(",", o.Mapping.ArtworkIds))) continue;
                if (missing.Count == 0) { r.Successes.Add($"{Name(o.Mapping)}: artwork asli masih utuh"); continue; }
                if (corel.Peek(o.ContainerId) == null) { r.Failures.Add($"{Name(o.Mapping)}: hasil PowerClip juga sudah tidak ada"); continue; }
                int copy = corel.Duplicate(o.ContainerId);
                corel.Rename(copy, JatNames.Temp);
                var ids = corel.ExtractPowerClip(copy);
                foreach (int id in ids) corel.Rename(id, $"ARTWORK {PieceRoles.Code(o.Mapping.Role)} (dipulihkan)");
                corel.DeleteGenerated(copy);
                r.Successes.Add($"{Name(o.Mapping)}: {ids.Count} artwork dikeluarkan kembali dari PowerClip");
            }
        });
        return r;
    }

    /// <summary>Mencocokkan preset dengan objek dokumen aktif berdasarkan nama. Nama ganda atau hilang tidak ditebak.</summary>
    public static (List<ClipMapping> Mappings, List<string> Issues) ApplyPreset(MappingPreset preset, IReadOnlyList<ShapeInfo> shapes)
    {
        var all = shapes.SelectMany(s => s.SelfAndDescendants()).Where(s => s.Name.Length > 0 && !JatNames.IsGenerated(s.Name)).ToLookup(s => s.Name, StringComparer.OrdinalIgnoreCase);
        var issues = new List<string>(); var result = new List<ClipMapping>();
        foreach (var p in preset.Mappings)
        {
            var m = p.Clone(); m.PatternId = 0; m.ArtworkIds = [];
            int Find(string n)
            {
                var hit = n.Length == 0 ? [] : all[n].ToList();
                if (hit.Count == 1) return hit[0].Id;
                issues.Add(n.Length == 0 ? $"{Name(m)}: objek pada preset tidak bernama, pilih manual" : hit.Count == 0 ? $"{Name(m)}: \"{n}\" tidak ada di dokumen" : $"{Name(m)}: ada {hit.Count} objek bernama \"{n}\"");
                return 0;
            }
            m.PatternId = Find(m.PatternName);
            m.ArtworkIds = m.ArtworkNames.Select(Find).Where(i => i != 0).ToList();
            if (m.PatternId == 0 || m.ArtworkIds.Count < m.ArtworkNames.Count) m.Enabled = false;
            result.Add(m);
        }
        return (result, issues);
    }
}
