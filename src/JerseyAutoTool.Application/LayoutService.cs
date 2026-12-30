using JerseyAutoTool.Core;
using JerseyAutoTool.Nesting;
using Serilog;

namespace JerseyAutoTool.Application;

public enum LayoutSource { Jersey, Nopung, PowerClip, Selection }

public sealed class LayoutJob
{
    public required LayoutSource Source { get; init; }
    public required List<NestItem> Items { get; init; }
    /// <summary>Id objek CorelDRAW untuk tiap NestItem.</summary>
    public required Dictionary<int, List<int>> ShapeIds { get; init; }
    /// <summary>Kotak objek saat konturnya dibaca, untuk mendeteksi objek yang digeser sebelum diterapkan.</summary>
    public Dictionary<int, Box> Bounds { get; } = [];
    public List<string> Warnings { get; } = [];
}

/// <summary>Menghubungkan objek CorelDRAW dengan mesin nesting, lalu menerapkan dan memeriksa hasilnya.</summary>
public sealed class LayoutService(GeneratedRegistry registry)
{
    private sealed record Moved(int Id, double Angle, Pt Pivot, double Dx, double Dy);
    private readonly List<Moved> _moved = [];
    private readonly List<int> _frames = [];
    private readonly List<int> _copies = [];
    public bool CanRollback => _moved.Count > 0 || _copies.Count > 0;

    public LayoutJob Collect(ICorelDraw corel, LayoutSource source, LayoutSettings s, IProgress<WorkProgress>? progress, CancellationToken ct)
    {
        var items = new List<NestItem>(); var ids = new Dictionary<int, List<int>>(); var warnings = new List<string>();
        var cache = new Dictionary<string, (Outline Outline, Box Box)>();

        Outline Read(int id, string? key)
        {
            var info = corel.Peek(id) ?? throw new CorelException("Objek hasil generate sudah tidak ada di dokumen aktif. Generate ulang.");
            if (key != null && cache.TryGetValue(key, out var hit) && Math.Abs(hit.Box.Width - info.Bounds.Width) < 0.05 && Math.Abs(hit.Box.Height - info.Bounds.Height) < 0.05)
                return hit.Outline.Translate(info.Bounds.Left - hit.Box.Left, info.Bounds.Bottom - hit.Box.Bottom);
            var o = corel.ReadOutline(id);
            if (o.Parts.Count == 0) { warnings.Add($"{info.Caption}: kontur tidak terbaca, memakai kotak objek"); o = Outline.FromBox(info.Bounds); }
            // Teks/artwork di dalam pola digabung ke kontur luarnya; bila tidak, luasnya terhitung ganda.
            else if (o.Parts.Count > 1) o = PolygonOps.Union([o]);
            if (key != null) cache[key] = (o, info.Bounds);
            return o;
        }
        void Add(string label, List<int> shapeIds, Outline o, bool locked)
        {
            int n = items.Count + 1;
            items.Add(new(n, label, o, locked)); ids[n] = shapeIds;
        }

        if (source == LayoutSource.Selection)
        {
            var sel = corel.ReadSelection().Where(x => !x.Name.StartsWith(JatNames.Prefix + "SHEET")).ToList();
            if (sel.Count == 0) throw new CorelException("Tidak ada objek terpilih di CorelDRAW.");
            for (int i = 0; i < sel.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report(new("Membaca kontur", i, sel.Count));
                Add(sel[i].Caption, [sel[i].Id], Read(sel[i].Id, null), false);
            }
        }
        else
        {
            var kind = source switch { LayoutSource.Jersey => GeneratedKind.Jersey, LayoutSource.Nopung => GeneratedKind.Nopung, _ => GeneratedKind.Clip };
            var gen = registry.Items(kind);
            if (gen.Count == 0) throw new CorelException("Belum ada hasil generate untuk sumber ini.");
            if (s.Level == NestingLevel.IndividualObject && kind == GeneratedKind.Nopung && gen.Any(g => g.IsGroup))
            {
                // Dipilih sadar oleh pengguna (UI meminta konfirmasi): Group nama+nomor dibongkar.
                var split = new List<GeneratedItem>();
                corel.Batch("JAT Bongkar Group", () =>
                {
                    foreach (var g in gen)
                    {
                        if (!g.IsGroup) { split.Add(g); continue; }
                        foreach (int root in g.Ids)
                            foreach (int id in corel.UngroupGenerated(root))
                                split.Add(new() { Kind = kind, Unit = g.Unit, Ids = [id], LockRotation = g.LockRotation, Label = $"{g.Label} · {corel.Peek(id)?.Text}" });
                    }
                });
                registry.Replace(kind, split);
                gen = split;
            }
            var groups = s.Level == NestingLevel.LogicalGroup && kind != GeneratedKind.Clip
                ? gen.GroupBy(g => g.Unit).Select(g => g.ToList()).ToList() : gen.Select(g => new List<GeneratedItem> { g }).ToList();
            for (int i = 0; i < groups.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report(new("Membaca kontur", i, groups.Count));
                var g = groups[i];
                var parts = g.SelectMany(x => x.Ids.Select(id => Read(id, x.GeometryKey))).ToList();
                Add(g.Count == 1 ? g[0].Label : g[0].Label.Split(" · ")[0], g.SelectMany(x => x.Ids).ToList(),
                    parts.Count == 1 ? parts[0] : PolygonOps.Union(parts), g.Any(x => x.LockRotation));
            }
        }
        var job = new LayoutJob { Source = source, Items = items, ShapeIds = ids };
        foreach (int id in ids.Values.SelectMany(x => x)) job.Bounds[id] = corel.Peek(id)!.Bounds;
        job.Warnings.AddRange(warnings.Distinct());
        return job;
    }

    public OperationReport Apply(ICorelDraw corel, LayoutJob job, NestResult result, LayoutSettings s, IProgress<WorkProgress>? progress)
    {
        var bad = LayoutValidator.Check(result.Machine, result.Placements);
        if (bad.Count > 0) throw new CorelException("Layout belum valid:" + Environment.NewLine + string.Join(Environment.NewLine, bad.Take(10).Select(v => v.Message)));

        var report = new OperationReport();
        report.Warnings.AddRange(result.Unplaced.Select(u => $"{u.Item.Label}: tidak ditempatkan. {u.Reason}"));
        bool copies = job.Source == LayoutSource.Selection && s.WorkOnCopies;
        var used = result.Placements.SelectMany(p => job.ShapeIds[p.Item.Id]).ToHashSet();
        foreach (int id in used) if (corel.Peek(id) == null) throw new CorelException("Sebagian objek sudah tidak ada. Hitung ulang layout.");
        // Objek yang sudah digeser sejak dihitung akan salah posisi, jadi ditolak.
        foreach (var p in result.Placements)
            foreach (int id in job.ShapeIds[p.Item.Id])
                if (!corel.Peek(id)!.Bounds.Near(job.Bounds[id], 0.05))
                    throw new CorelException($"{p.Item.Label} sudah berubah sejak layout dihitung. Hitung ulang layout.");

        var m = result.Machine;
        var moved = new List<Moved>(); var frames = new List<int>(); var newCopies = new List<int>();
        corel.Batch("JAT Auto Layout", () =>
        {
            try
            {
                var others = corel.ReadPage().Where(x => (copies || !used.Contains(x.Id)) && !_frames.Contains(x.Id)).Select(x => x.Bounds).ToList();
                double ox = others.Count == 0 ? 0 : Box.Of(others).Right + s.SheetSpacingMm;
                if (s.DrawSheetFrame)
                    for (int n = 0; n < result.SheetCount; n++)
                    {
                        double x = ox + n * (m.WidthMm + s.SheetSpacingMm);
                        frames.Add(corel.CreateFrame(new(x, 0, x + m.WidthMm, m.MaxHeightMm), JatNames.Sheet(n + 1)));
                    }
                int done = 0;
                foreach (var p in result.Placements)
                {
                    progress?.Report(new("Menerapkan ke CorelDRAW", done++, result.Placements.Count));
                    double dx = p.Dx + ox + p.Sheet * (m.WidthMm + s.SheetSpacingMm);
                    foreach (int source in job.ShapeIds[p.Item.Id])
                    {
                        int id = source;
                        if (copies) { id = corel.Duplicate(source); newCopies.Add(id); corel.Rename(id, JatNames.Copy(p.Item.Id, p.Item.Label)); }
                        var before = corel.Peek(id)!.Bounds;
                        // Dicatat sebelum digerakkan supaya kegagalan di tengah jalan tetap bisa dikembalikan.
                        if (p.AngleDegrees != 0) corel.Rotate(id, p.AngleDegrees, p.Pivot);
                        moved.Add(new(id, p.AngleDegrees, p.Pivot, 0, 0));
                        corel.Move(id, dx, p.Dy);
                        moved[^1] = new(id, p.AngleDegrees, p.Pivot, dx, p.Dy);
                        if (p.AngleDegrees % 90 == 0)
                        {
                            var expect = Outline.FromBox(before).Rotate(p.AngleDegrees, p.Pivot).Translate(dx, p.Dy).Bounds;
                            if (!corel.Peek(id)!.Bounds.Near(expect, 0.5)) throw new CorelException($"{p.Item.Label}: posisi di CorelDRAW tidak sesuai perhitungan");
                        }
                    }
                }
            }
            catch
            {
                Undo(corel, copies ? [] : moved);
                Cleanup.Delete(corel, frames.Concat(newCopies));
                throw;
            }
        });
        Cleanup.Delete(corel, _frames);
        _frames.Clear(); _frames.AddRange(frames);
        _moved.Clear(); _copies.Clear();
        if (copies) _copies.AddRange(newCopies); else _moved.AddRange(moved);
        Log.Information("Layout diterapkan: {Count} objek, {Sheets} layout, pemakaian {Util:F1}%", result.Placements.Count, result.SheetCount, result.UtilizationPercent);
        report.Successes.Add($"{result.Placements.Count} objek ditempatkan pada {result.SheetCount} layout, pemakaian bahan {result.UtilizationPercent:0.0}%");
        report.Successes.Add($"{result.Placements.Count(p => p.AngleDegrees != 0)} objek diputar");
        return report;
    }

    private static void Undo(ICorelDraw corel, List<Moved> moved)
    {
        foreach (var x in Enumerable.Reverse(moved))
        {
            if (corel.Peek(x.Id) == null) continue;
            if (x.Dx != 0 || x.Dy != 0) corel.Move(x.Id, -x.Dx, -x.Dy);
            if (x.Angle != 0) corel.Rotate(x.Id, -x.Angle, x.Pivot);
        }
    }

    /// <summary>Mengembalikan objek ke posisi sebelum layout terakhir.</summary>
    public int Rollback(ICorelDraw corel)
    {
        int n = _moved.Count + _copies.Count;
        corel.Batch("JAT Batalkan Layout", () =>
        {
            Undo(corel, _moved);
            Cleanup.Delete(corel, _copies.Concat(_frames));
        });
        _moved.Clear(); _copies.Clear(); _frames.Clear();
        return n;
    }

    /// <summary>Bingkai lama dan catatan mutasi tidak berlaku lagi di dokumen lain.</summary>
    public void Forget() { _moved.Clear(); _copies.Clear(); _frames.Clear(); }
}
