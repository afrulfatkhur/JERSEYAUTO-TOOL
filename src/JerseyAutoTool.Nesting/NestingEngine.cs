using System.Collections.Concurrent;
using Clipper2Lib;
using JerseyAutoTool.Core;

namespace JerseyAutoTool.Nesting;

public interface INestingEngine
{
    NestResult Nest(IReadOnlyList<NestItem> items, MachineProfile machine, LayoutSettings settings,
        IProgress<NestProgress>? progress = null, CancellationToken ct = default);
}

/// <summary>
/// Nesting ruang bebas berbasis No-Fit Polygon.
/// Untuk tiap objek dan tiap sudut, daerah posisi yang sah dihitung sebagai
///   (area mesin dikurangi margin) − gabungan NFP semua objek yang sudah terpasang,
/// sehingga celah di antara objek, termasuk lekukan pola, otomatis ikut dicoba.
/// Hasil deterministik: masukan yang sama selalu menghasilkan layout yang sama.
/// </summary>
public sealed class FreeSpaceNestingEngine : INestingEngine
{
    // Kelonggaran 3 mikron agar susunan yang pas persis tidak gagal karena pembulatan.
    private const double Slack = 3;
    private const int MaxParts = 12;

    private sealed class Geo
    {
        public required int Key;
        public required List<Path64> Convex; // bentuk disederhanakan ke arah luar, dipecah menjadi bagian cembung, pusat di (0,0)
    // Shape + gap
        public required Outline Centered;   // kontur asli, pusat di (0,0)
        public readonly ConcurrentDictionary<double, (Paths64 Convex, Rect64 Bounds)> Rotated = new();

        public (Paths64 Convex, Rect64 Bounds) At(double angle) => Rotated.GetOrAdd(angle, a =>
        {
            var b = Centered.Rotate(a, default).Bounds;
            return (PolygonOps.Rotate(new Paths64(Convex), a), new Rect64(
                (long)Math.Round(b.Left * PolygonOps.Unit), (long)Math.Round(b.Bottom * PolygonOps.Unit),
                (long)Math.Round(b.Right * PolygonOps.Unit), (long)Math.Round(b.Top * PolygonOps.Unit)));
        });
    }

    private sealed class Region { public Paths64 Free = []; public int Applied; }

    private sealed class Sheet
    {
        public readonly List<(Geo Geo, double Angle, long X, long Y)> Placed = [];
        public readonly ConcurrentDictionary<(int, double), Region> Regions = new();
        public Rect64 Used = new(long.MaxValue, long.MaxValue, long.MinValue, long.MinValue);
    }

    private readonly record struct Candidate(int Sheet, double Angle, long X, long Y, double S1, double S2, double S3, double S4) : IComparable<Candidate>
    {
        public int CompareTo(Candidate o)
        {
            int c;
            if ((c = Sheet.CompareTo(o.Sheet)) != 0) return c;
            if ((c = S1.CompareTo(o.S1)) != 0) return c;
            if ((c = S2.CompareTo(o.S2)) != 0) return c;
            if ((c = S3.CompareTo(o.S3)) != 0) return c;
            if ((c = S4.CompareTo(o.S4)) != 0) return c;
            if ((c = Angle.CompareTo(o.Angle)) != 0) return c;
            if ((c = X.CompareTo(o.X)) != 0) return c;
            return Y.CompareTo(o.Y);
        }
    }

    public NestResult Nest(IReadOnlyList<NestItem> items, MachineProfile machine, LayoutSettings settings,
        IProgress<NestProgress>? progress = null, CancellationToken ct = default)
    {
        if (machine.Validate() is { } err) throw new ArgumentException(err);
        foreach (var it in items)
            if (it.Outline.Parts.Count == 0 || it.Outline.Area <= 0) throw new ArgumentException($"{it.Label}: kontur kosong.");

        progress?.Report(new("Membaca kontur", 0, items.Count));
        var geos = BuildGeometry(items, settings.ClosingMm, ct);
        var nfp = new ConcurrentDictionary<(int, int, double), Paths64>();

        var passes = Passes(settings.Strategy, geos.Select(g => g.Key).Distinct().Count(), items.Count);
        NestResult? best = null;
        for (int p = 0; p < passes.Count; p++)
        {
            var (strategy, order) = passes[p];
            var stage = passes.Count == 1 ? "Menyusun" : $"Menyusun, percobaan {p + 1}/{passes.Count}";
            var r = Run(items, geos, nfp, machine, settings, strategy, order, stage, progress, ct);
            if (best == null || Better(r, best)) best = r;
        }
        return best!;
    }

    private static bool Better(NestResult a, NestResult b)
    {
        if (a.Unplaced.Count != b.Unplaced.Count) return a.Unplaced.Count < b.Unplaced.Count;
        if (a.SheetCount != b.SheetCount) return a.SheetCount < b.SheetCount;
        return a.TotalUsedHeightMm < b.TotalUsedHeightMm - 1e-6;
    }

    // Jumlah percobaan bergantung pada ukuran masalah, bukan waktu, supaya tetap deterministik.
    private static List<(PlacementStrategy, int Order)> Passes(PlacementStrategy s, int distinct, int count)
    {
        if (s != PlacementStrategy.Auto) return [(s, 0)];
        List<(PlacementStrategy, int)> all =
        [
            (PlacementStrategy.BottomLeft, 0), (PlacementStrategy.BestFit, 0), (PlacementStrategy.BestArea, 0),
            (PlacementStrategy.BottomLeft, 1), (PlacementStrategy.BottomLeft, 2), (PlacementStrategy.BestFit, 1),
        ];
        int n = distinct > 120 || count > 400 ? 1 : distinct > 50 || count > 150 ? 3 : all.Count;
        return all.Take(n).ToList();
    }

    private static List<Geo> BuildGeometry(IReadOnlyList<NestItem> items, double closingMm, CancellationToken ct)
    {
        var byShape = new Dictionary<string, Geo>();
        var result = new List<Geo>(items.Count);
        var prepared = items.Select(it =>
        {
            ct.ThrowIfCancellationRequested();
            var c = it.Outline.Bounds.Center;
            var centered = it.Outline.Translate(-c.X, -c.Y);
            // Kunci dibulatkan 10 mikron agar duplikat yang identik berbagi NFP.
            return (centered, key: string.Join("/", centered.Parts.Select(p => string.Join(";", p.Select(q => $"{q.X:F2},{q.Y:F2}")))));
        }).ToList();
        bool manyShapes = prepared.Select(x => x.key).Distinct().Count() > 60;
        foreach (var (centered, key) in prepared)
        {
            if (!byShape.TryGetValue(key, out var geo))
            {
                // Kontur sangat rumit (rangkaian huruf) disederhanakan bertahap; pola garmen biasanya selesai di putaran pertama.
                List<Path64> convex = [];
                double closing = closingMm, factor = 1;
                for (int round = 0; round < 5; round++, closing = Math.Max(3, closing * 2), factor *= 1.5)
                {
                    ct.ThrowIfCancellationRequested();
                    var shape = Simplify(centered, closing, factor, manyShapes);
                    convex = [];
                    foreach (var part in shape)
                    {
                        var c = PolygonOps.ConvexParts(part);
                        convex.AddRange(c.Count > 0 ? c : [PolygonOps.ConvexHull([part])]);
                    }
                    if (convex.Count <= MaxParts) break;
                }
                byShape[key] = geo = new Geo { Key = byShape.Count, Centered = centered, Convex = convex };
            }
            result.Add(geo);
        }
        return result;
    }

    /// <summary>Menyederhanakan kontur tanpa pernah memotong bagian asli: hasil selalu memuat kontur asli.</summary>
    private static Paths64 Simplify(Outline centered, double closingMm, double factor, bool manyShapes)
    {
        var src = PolygonOps.OuterUnion(PolygonOps.Orient(PolygonOps.ToPaths(centered)));
        if (closingMm > 0 && src.Sum(p => p.Count) > 8)
        {
            double r = closingMm * PolygonOps.Unit;
            var closed = Clipper.InflatePaths(Clipper.InflatePaths(src, r, JoinType.Round, EndType.Polygon, 2, 20), -r, JoinType.Round, EndType.Polygon, 2, 20);
            var merged = new Paths64(src); merged.AddRange(closed);
            src = PolygonOps.OuterUnion(merged);
        }
        var b = centered.Bounds;
        double tol = Math.Clamp(Math.Min(b.Width, b.Height) * 0.01, 0.1, 2) * factor * PolygonOps.Unit;
        var simple = PolygonOps.OuterUnion(new Paths64(src.Select(p => PolygonOps.SimplifyOutward(p, tol))));
        if (manyShapes)
        {
            // Untuk ratusan bentuk unik (nama), bentuk yang hampir cembung memakai selubung cembungnya: aman dan jauh lebih cepat.
            var hull = PolygonOps.ConvexHull(simple);
            if (Clipper.Area(hull) <= 1.15 * simple.Sum(Clipper.Area)) return [hull];
        }
        return simple;
    }

    private static int[] Order(IReadOnlyList<NestItem> items, int order)
    {
        double Key(NestItem i)
        {
            var b = i.Outline.Bounds;
            return order switch { 1 => Math.Max(b.Width, b.Height), 2 => b.Height, _ => i.Outline.Area };
        }
        return Enumerable.Range(0, items.Count).OrderByDescending(i => Math.Round(Key(items[i]), 2)).ThenBy(i => i).ToArray();
    }

    private static NestResult Run(IReadOnlyList<NestItem> items, List<Geo> geos, ConcurrentDictionary<(int, int, double), Paths64> nfp,
        MachineProfile m, LayoutSettings s, PlacementStrategy strategy, int order, string stage, IProgress<NestProgress>? progress, CancellationToken ct)
    {
        var sheets = new List<Sheet>();
        var placed = new List<Placement>();
        var unplaced = new List<Unplaced>();
        var lockedRot = new RotationSettings { Enabled = false };
        int done = 0;

        foreach (int idx in Order(items, order))
        {
            ct.ThrowIfCancellationRequested();
            var item = items[idx];
            var geo = geos[idx];
            var rot = item.GrainLocked && !s.Rotation.GrainLocked
                ? s.Rotation.Angles(item.RotationLocked).Where(a => a % 180 == 0).ToList()
                : s.Rotation.Angles(item.RotationLocked);
            var angles = rot.Where(a => Inner(geo.At(a).Bounds, m) != null).ToList();
            if (angles.Count == 0)
            {
                var b = item.Outline.Bounds;
                unplaced.Add(new(item, $"Ukuran {b.Width:0.#} × {b.Height:0.#} mm tidak muat di area mesin pada sudut yang diizinkan"));
                progress?.Report(new(stage, ++done, items.Count));
                continue;
            }

            Candidate? best = null;
            for (int n = 0; n <= sheets.Count && best == null; n++)
            {
                if (n == sheets.Count) sheets.Add(new Sheet());
                var sheet = sheets[n];
                var found = new Candidate?[angles.Count];
                int sheetNo = n;
                Parallel.For(0, angles.Count, new ParallelOptions { CancellationToken = ct }, k =>
                    found[k] = BestOnSheet(sheet, sheetNo, geo, angles[k], nfp, m, s.FillFromTop, strategy));
                foreach (var c in found) if (c is { } v && (best == null || v.CompareTo(best.Value) < 0)) best = v;
            }

            var pick = best!.Value;
            var target = sheets[pick.Sheet];
            target.Placed.Add((geo, pick.Angle, pick.X, pick.Y));
            var gb = geo.At(pick.Angle).Bounds;
            target.Used = new Rect64(Math.Min(target.Used.left, gb.left + pick.X), Math.Min(target.Used.top, gb.top + pick.Y),
                Math.Max(target.Used.right, gb.right + pick.X), Math.Max(target.Used.bottom, gb.bottom + pick.Y));
            var pivot = item.Outline.Bounds.Center;
            placed.Add(new(item, pick.Sheet, pick.Angle, pick.X / PolygonOps.Unit - pivot.X, pick.Y / PolygonOps.Unit - pivot.Y));
            progress?.Report(new(stage, ++done, items.Count));
        }
        return new(m, placed, unplaced, s.FillFromTop, strategy.ToString());
    }

    /// <summary>Kotak posisi pusat objek yang sah terhadap margin. Rect64.top = Y kecil.</summary>
    private static Rect64? Inner(Rect64 b, MachineProfile m)
    {
        double u = PolygonOps.Unit, mg = m.MarginMm * u;
        long l = (long)Math.Round(mg - b.left - Slack), r = (long)Math.Round(m.WidthMm * u - mg - b.right + Slack);
        long lo = (long)Math.Round(mg - b.top - Slack), hi = (long)Math.Round(m.MaxHeightMm * u - mg - b.bottom + Slack);
        return l >= r || lo >= hi ? null : new Rect64(l, lo, r, hi);
    }

    private static Candidate? BestOnSheet(Sheet sheet, int sheetNo, Geo geo, double angle, ConcurrentDictionary<(int, int, double), Paths64> nfp,
        MachineProfile m, bool fromTop, PlacementStrategy strategy)
    {
        var (_, b) = geo.At(angle);
        var region = sheet.Regions.GetOrAdd((geo.Key, angle), _ => new Region { Free = [Inner(b, m)!.Value.AsPath()] });
        if (region.Free.Count > 0 && region.Applied < sheet.Placed.Count)
        {
            var clips = new Paths64();
            for (int i = region.Applied; i < sheet.Placed.Count; i++)
            {
                var o = sheet.Placed[i];
                double rel = Math.Round(((angle - o.Angle) % 360 + 360) % 360, 6);
                // NFP cukup dihitung sekali per pasangan bentuk dan sudut relatif, lalu diputar dan digeser.
                var basis = nfp.GetOrAdd((o.Geo.Key, geo.Key, rel), _ => PolygonOps.NoFit(o.Geo.Convex, geo.At(rel).Convex, m.GapMm * PolygonOps.Unit - Slack));
                var moved = Clipper.TranslatePaths(PolygonOps.Rotate(basis, o.Angle), o.X, o.Y);
                // NFP berlubang dikurangkan sendiri: lubangnya tidak boleh menghapus NFP objek lain.
                if (moved.Exists(p => Clipper.Area(p) < 0)) region.Free = Clipper.Difference(region.Free, moved, FillRule.NonZero);
                else clips.AddRange(moved);
            }
            if (clips.Count > 0) region.Free = Clipper.Difference(region.Free, clips, FillRule.NonZero);
        }
        region.Applied = sheet.Placed.Count;
        if (region.Free.Count == 0) return null;

        long height = (long)Math.Round(m.MaxHeightMm * PolygonOps.Unit);
        bool empty = sheet.Placed.Count == 0;
        var used = sheet.Used;
        double usedLen = empty ? 0 : fromTop ? height - used.top : used.bottom;
        Candidate? best = null;
        foreach (var path in region.Free)
        {
            double area = Clipper.Area(path);
            double pocket = area > 0 ? area : double.MaxValue; // tepi lubang = daerah terbuka luas
            foreach (var p in path)
            {
                long lo = b.top + p.Y, hi = b.bottom + p.Y, left = b.left + p.X, right = b.right + p.X;
                double far = fromTop ? height - lo : hi;
                Candidate c;
                switch (strategy)
                {
                    case PlacementStrategy.BestFit:
                        c = new(sheetNo, angle, p.X, p.Y, Math.Max(0, far - usedLen), pocket, far, left);
                        break;
                    case PlacementStrategy.BestArea:
                        double w = empty ? right - left : Math.Max(used.right, right) - Math.Min(used.left, left);
                        c = new(sheetNo, angle, p.X, p.Y, w * Math.Max(usedLen, far), far, left, 0);
                        break;
                    default:
                        c = new(sheetNo, angle, p.X, p.Y, far, left, 0, 0);
                        break;
                }
                if (best == null || c.CompareTo(best.Value) < 0) best = c;
            }
        }
        return best;
    }
}
