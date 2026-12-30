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
    /// <summary>Hasil generate di balik tiap NestItem (kosong untuk objek terpilih).</summary>
    public Dictionary<int, List<GeneratedItem>> Sources { get; } = [];
    /// <summary>
    /// Sudut objek saat ini terhadap arah aslinya dan titik putarnya. Kontur NestItem sudah dikembalikan ke arah asli,
    /// sehingga kunci rotasi dan arah serat selalu mengacu ke template, bukan ke hasil layout sebelumnya.
    /// </summary>
    public Dictionary<int, (double Angle, Pt Pivot)> Base { get; } = [];
    /// <summary>Kotak objek saat konturnya dibaca, untuk mendeteksi objek yang digeser sebelum diterapkan.</summary>
    public Dictionary<int, Box> Bounds { get; } = [];
    public List<string> Warnings { get; } = [];
}

/// <summary>Menghubungkan objek CorelDRAW dengan mesin nesting, lalu menerapkan dan memeriksa hasilnya.</summary>
public sealed class LayoutService(GeneratedRegistry registry)
{
    private sealed record Moved(int Id, double Angle, Pt Pivot, double Dx, double Dy);
    private sealed record Remembered(GeneratedItem Item, double Angle, Box? KnownBox, bool Scattered);
    private readonly List<Remembered> _before = [];
    private readonly List<Moved> _moved = [];
    private readonly List<int> _frames = [];
    private readonly List<int> _copies = [];
    public bool CanRollback => _moved.Count > 0 || _copies.Count > 0;

    public LayoutJob Collect(ICorelDraw corel, LayoutSource source, LayoutSettings s, IProgress<WorkProgress>? progress, CancellationToken ct)
    {
        var items = new List<NestItem>(); var ids = new Dictionary<int, List<int>>(); var warnings = new List<string>();
        var sources = new Dictionary<int, List<GeneratedItem>>(); var bases = new Dictionary<int, (double, Pt)>();
        var cache = new Dictionary<string, (Outline Outline, Box Box)>();

        Outline Read(int id, GeneratedItem? item)
        {
            var info = corel.Peek(id) ?? throw new CorelException("Objek hasil generate sudah tidak ada di dokumen aktif. Generate ulang.");
            // Kontur bersama hanya dipakai bila objek persis seperti yang ditinggalkan aplikasi, dan sudut putarnya sama.
            string? key = item is { GeometryKey: { } g, KnownBox: { } known } && known.Near(info.Bounds, 0.05) ? $"{g}@{item.Angle}" : null;
            if (key != null && cache.TryGetValue(key, out var hit) && Math.Abs(hit.Box.Width - info.Bounds.Width) < 0.05 && Math.Abs(hit.Box.Height - info.Bounds.Height) < 0.05)
                return hit.Outline.Translate(info.Bounds.Left - hit.Box.Left, info.Bounds.Bottom - hit.Box.Bottom);
            var o = corel.ReadOutline(id);
            if (o.Parts.Count == 0) { warnings.Add($"{info.Caption}: kontur tidak terbaca, memakai kotak objek"); o = Outline.FromBox(info.Bounds); }
            // Teks/artwork di dalam pola digabung ke kontur luarnya; bila tidak, luasnya terhitung ganda.
            else if (o.Parts.Count > 1) o = PolygonOps.Union([o]);
            if (key != null) cache[key] = (o, info.Bounds);
            return o;
        }
        void Add(string label, List<int> shapeIds, Outline o, bool locked, List<GeneratedItem> from)
        {
            int n = items.Count + 1;
            double angle = from.Count > 0 ? from[0].Angle : 0;
            var pivot = o.Bounds.Center;
            bases[n] = (angle, pivot); sources[n] = from;
            if (angle != 0) o = o.Rotate(-angle, pivot);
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
                Add(sel[i].Caption, [sel[i].Id], Read(sel[i].Id, null), false, []);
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
                if (g.Count > 1 && g.Any(x => x.Scattered || x.Angle != g[0].Angle))
                    throw new CorelException("Potongan jersey sudah disebar oleh layout per potongan. Klik Batalkan layout terakhir atau generate ulang sebelum memakai layout per unit.");
                var parts = g.SelectMany(x => x.Ids.Select(id => Read(id, x))).ToList();
                Add(g.Count == 1 ? g[0].Label : g[0].Label.Split(" · ")[0], g.SelectMany(x => x.Ids).ToList(),
                    parts.Count == 1 ? parts[0] : PolygonOps.Union(parts), g.Any(x => x.LockRotation), g);
            }
        }
        var job = new LayoutJob { Source = source, Items = items, ShapeIds = ids };
        foreach (var (n, b) in bases) { job.Base[n] = b; job.Sources[n] = sources[n]; }
        foreach (int id in ids.Values.SelectMany(x => x)) job.Bounds[id] = corel.Bounds(id)!.Value;
        job.Warnings.AddRange(warnings.Distinct());
        return job;
    }

    public OperationReport Apply(ICorelDraw corel, LayoutJob job, NestResult result, LayoutSettings s, IProgress<WorkProgress>? progress, CancellationToken ct = default)
    {
        var bad = LayoutValidator.Check(result.Machine, result.Placements);
        if (bad.Count > 0) throw new CorelException("Layout belum valid:" + Environment.NewLine + string.Join(Environment.NewLine, bad.Take(10).Select(v => v.Message)));

        var report = new OperationReport();
        report.Warnings.AddRange(result.Unplaced.Select(u => $"{u.Item.Label}: tidak ditempatkan. {u.Reason}"));
        bool copies = job.Source == LayoutSource.Selection && s.WorkOnCopies;
        var used = result.Placements.SelectMany(p => job.ShapeIds[p.Item.Id]).ToHashSet();
        // Objek yang sudah digeser sejak dihitung akan salah posisi, jadi ditolak.
        foreach (var p in result.Placements)
            foreach (int id in job.ShapeIds[p.Item.Id])
                if (corel.Bounds(id) is not { } now) throw new CorelException("Sebagian objek sudah tidak ada. Hitung ulang layout.");
                else if (!now.Near(job.Bounds[id], 0.05))
                    throw new CorelException($"{p.Item.Label} sudah berubah sejak layout dihitung. Hitung ulang layout.");

        var m = result.Machine;
        string source = SourceName(job.Source);
        var moved = new List<Moved>(); var remember = new List<Remembered>(); var frames = new List<int>(); var newCopies = new List<int>();
        var old = copies ? [] : corel.ListGenerated().Where(g => JatNames.IsSheet(g.Name, source)).Select(g => g.Id).ToList();
        corel.Batch("JAT Auto Layout", () =>
        {
            try
            {
                // Bingkai layout sebelumnya dari sumber yang sama akan diganti; bingkai sumber lain dibiarkan.
                double ox = corel.PageBounds((copies ? [] : used.Concat(old)).ToHashSet()) is { } others ? others.Right + s.SheetSpacingMm : 0;
                if (s.DrawSheetFrame)
                    for (int n = 0; n < result.SheetCount; n++)
                    {
                        double x = ox + n * (m.WidthMm + s.SheetSpacingMm);
                        frames.Add(corel.CreateFrame(new(x, 0, x + m.WidthMm, m.MaxHeightMm), JatNames.Sheet(source, n + 1)));
                    }
                int done = 0;
                foreach (var p in result.Placements)
                {
                    ct.ThrowIfCancellationRequested();
                    progress?.Report(new("Menerapkan ke CorelDRAW", done++, result.Placements.Count));
                    // Gabungan "kembali ke arah asli" lalu "putar sesuai layout" menjadi satu putaran dan satu geseran.
                    var (angle0, pivot) = job.Base[p.Item.Id];
                    double turn = ((p.AngleDegrees - angle0) % 360 + 360) % 360;
                    var (sin, cos) = Outline.SinCos(p.AngleDegrees);
                    double vx = pivot.X - p.Pivot.X, vy = pivot.Y - p.Pivot.Y;
                    double dx = p.Pivot.X + vx * cos - vy * sin - pivot.X + p.Dx + ox + p.Sheet * (m.WidthMm + s.SheetSpacingMm);
                    double dy = p.Pivot.Y + vx * sin + vy * cos - pivot.Y + p.Dy;
                    foreach (int original in job.ShapeIds[p.Item.Id])
                    {
                        int id = original;
                        if (copies) { id = corel.Duplicate(original); newCopies.Add(id); corel.Rename(id, JatNames.Copy(p.Item.Id, p.Item.Label)); }
                        var before = job.Bounds[original];
                        // Dicatat sebelum digerakkan supaya kegagalan di tengah jalan tetap bisa dikembalikan.
                        if (turn != 0) corel.Rotate(id, turn, pivot);
                        moved.Add(new(id, turn, pivot, 0, 0));
                        corel.Move(id, dx, dy);
                        moved[^1] = new(id, turn, pivot, dx, dy);
                        if (turn % 90 == 0)
                        {
                            var expect = Outline.FromBox(before).Rotate(turn, pivot).Translate(dx, dy).Bounds;
                            if (!corel.Bounds(id)!.Value.Near(expect, 0.5)) throw new CorelException($"{p.Item.Label}: posisi di CorelDRAW tidak sesuai perhitungan");
                        }
                    }
                    foreach (var g in job.Sources[p.Item.Id])
                    {
                        remember.Add(new(g, g.Angle, g.KnownBox, g.Scattered));
                        if (g.Angle != p.AngleDegrees)
                            foreach (int id in g.Ids) corel.Rename(id, JatNames.WithAngle(corel.Peek(id)!.Name, p.AngleDegrees));
                        g.Angle = p.AngleDegrees;
                        g.KnownBox = g.Ids.Count == 1 && turn % 90 == 0 ? Outline.FromBox(job.Bounds[g.Ids[0]]).Rotate(turn, pivot).Translate(dx, dy).Bounds : null;
                        g.Scattered = s.Level != NestingLevel.LogicalGroup;
                    }
                }
            }
            catch
            {
                Undo(corel, copies ? [] : moved);
                Recall(corel, remember);
                Cleanup.Delete(corel, frames.Concat(newCopies));
                throw;
            }
        });
        // Bingkai lama dihapus setelah yang baru jadi. Untuk objek terpilih, salinan dari layout sebelumnya tetap ada, jadi bingkainya juga.
        if (!copies) Cleanup.Delete(corel, old);
        _frames.Clear(); _frames.AddRange(frames);
        _before.Clear(); _before.AddRange(remember);
        _moved.Clear(); _copies.Clear();
        if (copies) _copies.AddRange(newCopies); else _moved.AddRange(moved);
        Log.Information("Layout diterapkan: {Count} objek, {Sheets} layout, pemakaian {Util:F1}%", result.Placements.Count, result.SheetCount, result.UtilizationPercent);
        report.Successes.Add($"{result.Placements.Count} objek ditempatkan pada {result.SheetCount} layout, pemakaian bahan {result.UtilizationPercent:0.0}%");
        report.Successes.Add($"{result.Placements.Count(p => p.AngleDegrees != 0)} objek diputar");
        return report;
    }

    /// <summary>Nama sumber pada bingkai sama dengan GeneratedKind, supaya generate ulang ikut membersihkan bingkainya.</summary>
    private static string SourceName(LayoutSource s) => s == LayoutSource.PowerClip ? nameof(GeneratedKind.Clip) : s.ToString();

    private static void Undo(ICorelDraw corel, List<Moved> moved)
    {
        foreach (var x in Enumerable.Reverse(moved))
        {
            if (corel.Bounds(x.Id) == null) continue;
            if (x.Dx != 0 || x.Dy != 0) corel.Move(x.Id, -x.Dx, -x.Dy);
            if (x.Angle != 0) corel.Rotate(x.Id, -x.Angle, x.Pivot);
        }
    }

    /// <summary>Memulihkan catatan sudut dan posisi, termasuk yang tersimpan di nama objek.</summary>
    private static void Recall(ICorelDraw corel, List<Remembered> before)
    {
        foreach (var x in Enumerable.Reverse(before))
        {
            if (x.Item.Angle != x.Angle)
                foreach (int id in x.Item.Ids) if (corel.Peek(id) is { } s) corel.Rename(id, JatNames.WithAngle(s.Name, x.Angle));
            (x.Item.Angle, x.Item.KnownBox, x.Item.Scattered) = (x.Angle, x.KnownBox, x.Scattered);
        }
    }

    /// <summary>Mengembalikan objek ke posisi sebelum layout terakhir.</summary>
    public int Rollback(ICorelDraw corel)
    {
        int n = _moved.Count + _copies.Count;
        corel.Batch("JAT Batalkan Layout", () =>
        {
            Undo(corel, _moved);
            Recall(corel, _before);
            Cleanup.Delete(corel, _copies.Concat(_frames));
        });
        _moved.Clear(); _copies.Clear(); _frames.Clear(); _before.Clear();
        return n;
    }

    /// <summary>Bingkai lama dan catatan mutasi tidak berlaku lagi di dokumen lain.</summary>
    public void Forget() { _before.Clear(); _moved.Clear(); _copies.Clear(); _frames.Clear(); }
}
