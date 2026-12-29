using Clipper2Lib;
using JerseyAutoTool.Core;

namespace JerseyAutoTool.Nesting;

/// <summary>Operasi poligon presisi pada bilangan bulat mikrometer (1 mm = 1000 unit) memakai Clipper2.</summary>
public static class PolygonOps
{
    public const double Unit = 1000;

    public static Path64 ToPath(IEnumerable<Pt> pts) => new(pts.Select(p => new Point64(Math.Round(p.X * Unit), Math.Round(p.Y * Unit))));
    public static Paths64 ToPaths(Outline o) => new(o.Parts.Select(ToPath));
    public static Outline ToOutline(Paths64 paths) => new(paths.Select(p => p.Select(q => new Pt(q.X / Unit, q.Y / Unit)).ToArray()));

    /// <summary>Gabungan bagian luar; lubang di dalam objek dianggap terisi (bahan tidak bisa dipakai ulang di dalam objek).</summary>
    public static Paths64 OuterUnion(Paths64 paths)
    {
        var u = Clipper.Union(paths, FillRule.NonZero);
        return new Paths64(u.Where(p => Clipper.Area(p) > 0));
    }

    /// <summary>Satukan arah putar semua bagian agar gabungan NonZero tidak saling menghapus.</summary>
    public static Paths64 Orient(Paths64 paths) => new(paths.Where(p => p.Count >= 3).Select(p => Clipper.Area(p) >= 0 ? p : Clipper.ReversePath(p)));

    public static Outline Union(IEnumerable<Outline> outlines) =>
        ToOutline(OuterUnion(Orient(new Paths64(outlines.SelectMany(ToPaths)))));

    /// <summary>Offset poligon; positif = membesar.</summary>
    public static Outline Offset(Outline o, double mm) =>
        ToOutline(Clipper.InflatePaths(OuterUnion(Orient(ToPaths(o))), mm * Unit, JoinType.Round, EndType.Polygon, 2, 10));

    public static double IntersectionAreaMm2(Outline a, Outline b)
    {
        var r = Clipper.Intersect(Orient(ToPaths(a)), Orient(ToPaths(b)), FillRule.NonZero);
        return Math.Abs(Clipper.Area(r)) / (Unit * Unit);
    }

    /// <summary>Tabrakan nyata antar poligon. Kotak pembatas hanya dipakai sebagai saringan awal.</summary>
    public static bool Collides(Outline a, Outline b, double gapMm = 0, double toleranceMm = 0.02)
    {
        Box x = a.Bounds, y = b.Bounds;
        if (x.Left - gapMm >= y.Right || y.Left - gapMm >= x.Right || x.Bottom - gapMm >= y.Top || y.Bottom - gapMm >= x.Top) return false;
        double delta = gapMm - toleranceMm;
        var grown = Math.Abs(delta) < 1e-9 ? a : Offset(a, delta);
        return IntersectionAreaMm2(grown, b) > 1e-6;
    }

    /// <summary>Mengurangi titik poligon (berlawanan jarum jam) hanya ke arah luar, sehingga hasilnya selalu memuat bentuk asli.</summary>
    internal static Path64 SimplifyOutward(Path64 path, double tol)
    {
        var p = path.Select(q => new Pt(q.X, q.Y)).ToList();
        static double Cross(Pt a, Pt b, Pt c) => (b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X);
        static double Dist(Pt a, Pt b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
        for (double t = tol / 8; t <= tol * 1.0001; t *= 2)
        {
            bool changed = true;
            while (changed && p.Count > 4)
            {
                changed = false;
                for (int i = 0; i < p.Count && p.Count > 4; i++)
                {
                    int n = p.Count;
                    Pt a = p[(i + n - 1) % n], b = p[i], c = p[(i + 1) % n], d = p[(i + 2) % n];
                    double cb = Cross(a, b, c), cc = Cross(b, c, d);
                    // Titik cekung atau segaris: menghapusnya hanya menambah luas.
                    if (cb <= 0 && Math.Abs(cb) / Math.Max(1, Dist(a, c)) <= t) { p.RemoveAt(i); changed = true; i--; continue; }
                    // Sisi pendek di antara dua sudut cembung: perpanjang kedua sisi tetangganya sampai bertemu.
                    if (cb > 0 && cc > 0)
                    {
                        double ux = b.X - a.X, uy = b.Y - a.Y, vx = d.X - c.X, vy = d.Y - c.Y, den = ux * vy - uy * vx;
                        if (den <= 1e-9) continue;
                        double k = ((c.X - a.X) * vy - (c.Y - a.Y) * vx) / den;
                        var x = new Pt(a.X + k * ux, a.Y + k * uy);
                        double h = Math.Abs(Cross(b, x, c)) / Math.Max(1, Dist(b, c));
                        if (h > t) continue;
                        p[i] = x; p.RemoveAt((i + 1) % n); changed = true;
                    }
                }
            }
        }
        var simple = new Path64(p.Select(q => new Point64(Math.Round(q.X), Math.Round(q.Y))));
        // Pengaman: bila pembulatan membuat sebagian bentuk asli terpotong, pakai bentuk asli.
        double lost = Math.Abs(Clipper.Area(Clipper.Difference([path], [simple], FillRule.NonZero)));
        return lost > Math.Max(100, 3 * p.Count * Math.Sqrt(Math.Abs(Clipper.Area(path)))) ? path : simple;
    }

    internal static Path64 ConvexHull(Paths64 paths)
    {
        var pts = paths.SelectMany(p => p).Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
        static double Cross(Point64 o, Point64 a, Point64 b) => (double)(a.X - o.X) * (b.Y - o.Y) - (double)(a.Y - o.Y) * (b.X - o.X);
        var h = new List<Point64>();
        for (int pass = 0; pass < 2; pass++)
        {
            int start = h.Count;
            foreach (var p in pts)
            {
                while (h.Count >= start + 2 && Cross(h[^2], h[^1], p) <= 0) h.RemoveAt(h.Count - 1);
                h.Add(p);
            }
            h.RemoveAt(h.Count - 1);
            pts.Reverse();
        }
        return new Path64(h);
    }

    internal static bool IsConvex(Path64 p)
    {
        int n = p.Count, sign = 0;
        double turn = 0;
        for (int i = 0; i < n; i++)
        {
            var a = p[i]; var b = p[(i + 1) % n]; var c = p[(i + 2) % n];
            double ux = b.X - a.X, uy = b.Y - a.Y, vx = c.X - b.X, vy = c.Y - b.Y;
            double cross = ux * vy - uy * vx;
            if (cross != 0) { int s = Math.Sign(cross); if (sign == 0) sign = s; else if (s != sign) return false; }
            turn += Math.Atan2(cross, ux * vx + uy * vy);
        }
        return sign != 0 && Math.Abs(Math.Abs(turn) - 2 * Math.PI) < 0.01;
    }

    /// <summary>
    /// No-Fit Polygon: semua posisi (P_b - P_a) yang membuat jarak b ke a kurang dari gap.
    /// Dihitung sebagai gabungan jumlah Minkowski antar bagian cembung, lalu dibesarkan sebesar gap.
    /// </summary>
    internal static Paths64 NoFit(IReadOnlyList<Path64> convexA, IReadOnlyList<Path64> convexB, double grow)
    {
        var acc = new Paths64();
        foreach (var b in convexB)
        {
            var neg = new Path64(b.Select(q => new Point64(-q.X, -q.Y)));
            foreach (var a in convexA) acc.Add(ConvexSum(a, neg));
        }
        var sum = acc.Count == 1 ? acc : Clipper.Union(acc, FillRule.NonZero);
        return Math.Abs(grow) < 0.5 ? sum : Clipper.InflatePaths(sum, grow, JoinType.Round, EndType.Polygon, 2, 8);
    }

    /// <summary>Memecah poligon menjadi bagian cembung (ear clipping lalu penggabungan). Gabungan bagian = poligon asli.</summary>
    internal static List<Path64> ConvexParts(Path64 polygon)
    {
        var p = Clipper.Area(polygon) < 0 ? Clipper.ReversePath(polygon) : polygon;
        if (IsConvex(p)) return [p];
        static double Cross(Point64 a, Point64 b, Point64 c) => (double)(b.X - a.X) * (c.Y - a.Y) - (double)(b.Y - a.Y) * (c.X - a.X);
        var idx = Enumerable.Range(0, p.Count).ToList();
        var parts = new List<List<int>>();
        while (idx.Count > 3)
        {
            int best = -1; double bestLen = double.MaxValue;
            for (int i = 0; i < idx.Count; i++)
            {
                var a = p[idx[(i + idx.Count - 1) % idx.Count]]; var b = p[idx[i]]; var c = p[idx[(i + 1) % idx.Count]];
                double cr = Cross(a, b, c);
                if (cr < 0) continue;
                double len = Math.Pow(a.X - c.X, 2) + Math.Pow(a.Y - c.Y, 2);
                if (len >= bestLen) continue;
                bool ear = true;
                if (cr > 0)
                    foreach (int k in idx)
                    {
                        var q = p[k];
                        if (q == a || q == b || q == c) continue;
                        if (Cross(a, b, q) >= 0 && Cross(b, c, q) >= 0 && Cross(c, a, q) >= 0) { ear = false; break; }
                    }
                if (ear) { best = i; bestLen = len; }
            }
            if (best < 0) return []; // bentuk rusak: pemanggil memakai selubung cembung
            int n = idx.Count, ia = idx[(best + n - 1) % n], ib = idx[best], ic = idx[(best + 1) % n];
            if (Cross(p[ia], p[ib], p[ic]) > 0) parts.Add([ia, ib, ic]);
            idx.RemoveAt(best);
        }
        if (Cross(p[idx[0]], p[idx[1]], p[idx[2]]) > 0) parts.Add(idx);

        for (bool merged = true; merged;)
        {
            merged = false;
            for (int i = 0; i < parts.Count && !merged; i++)
                for (int j = i + 1; j < parts.Count && !merged; j++)
                    if (TryMerge(parts[i], parts[j]) is { } m) { parts[i] = m; parts.RemoveAt(j); merged = true; }
        }
        return parts.Select(x => new Path64(x.Select(i => p[i]))).ToList();

        List<int>? TryMerge(List<int> a, List<int> b)
        {
            for (int i = 0; i < a.Count; i++)
            {
                int u = a[i], v = a[(i + 1) % a.Count];
                for (int j = 0; j < b.Count; j++)
                {
                    if (b[j] != v || b[(j + 1) % b.Count] != u) continue;
                    var r = new List<int>();
                    for (int k = 1; k <= a.Count; k++) r.Add(a[(i + k) % a.Count]);      // v … u
                    for (int k = 2; k < b.Count; k++) r.Add(b[(j + k) % b.Count]);        // setelah u … sebelum v
                    for (int k = 0; k < r.Count; k++)
                        if (Cross(p[r[k]], p[r[(k + 1) % r.Count]], p[r[(k + 2) % r.Count]]) < 0) return null;
                    return r;
                }
            }
            return null;
        }
    }

    private static Path64 ConvexSum(Path64 a, Path64 b)
    {
        static Path64 Start(Path64 p)
        {
            if (Clipper.Area(p) < 0) p = Clipper.ReversePath(p);
            int k = 0;
            for (int i = 1; i < p.Count; i++) if (p[i].Y < p[k].Y || (p[i].Y == p[k].Y && p[i].X < p[k].X)) k = i;
            return new Path64(p.Skip(k).Concat(p.Take(k)));
        }
        a = Start(a); b = Start(b);
        int i1 = 0, i2 = 0;
        var r = new Path64();
        while (i1 < a.Count || i2 < b.Count)
        {
            Point64 p = a[i1 % a.Count], q = b[i2 % b.Count];
            r.Add(new Point64(p.X + q.X, p.Y + q.Y));
            if (i1 >= a.Count) { i2++; continue; }
            if (i2 >= b.Count) { i1++; continue; }
            var pn = a[(i1 + 1) % a.Count]; var qn = b[(i2 + 1) % b.Count];
            double cross = (double)(pn.X - p.X) * (qn.Y - q.Y) - (double)(pn.Y - p.Y) * (qn.X - q.X);
            if (cross >= 0) i1++;
            if (cross <= 0) i2++;
        }
        return r;
    }

    internal static Paths64 Rotate(Paths64 paths, double degrees)
    {
        var (sin, cos) = Outline.SinCos(degrees);
        if (sin == 0 && cos == 1) return paths;
        return new Paths64(paths.Select(p => new Path64(p.Select(q => new Point64(Math.Round(q.X * cos - q.Y * sin), Math.Round(q.X * sin + q.Y * cos))))));
    }
}
