namespace JerseyAutoTool.Core;

/// <summary>Titik dalam milimeter; sumbu Y ke atas seperti di CorelDRAW.</summary>
public readonly record struct Pt(double X, double Y)
{
    public static Pt operator +(Pt a, Pt b) => new(a.X + b.X, a.Y + b.Y);
    public static Pt operator -(Pt a, Pt b) => new(a.X - b.X, a.Y - b.Y);

}

public readonly record struct Box(double Left, double Bottom, double Right, double Top)
{
    public double Width => Right - Left;
    public double Height => Top - Bottom;
    public double Area => Width * Height;
    public Pt Center => new((Left + Right) / 2, (Bottom + Top) / 2);
    public Box Offset(double dx, double dy) => new(Left + dx, Bottom + dy, Right + dx, Top + dy);
    public Box Union(Box o) => new(Math.Min(Left, o.Left), Math.Min(Bottom, o.Bottom), Math.Max(Right, o.Right), Math.Max(Top, o.Top));
    public bool Contains(Pt p) => p.X >= Left && p.X <= Right && p.Y >= Bottom && p.Y <= Top;
    public bool Near(Box o, double tol) => Math.Abs(Left - o.Left) <= tol && Math.Abs(Right - o.Right) <= tol
        && Math.Abs(Top - o.Top) <= tol && Math.Abs(Bottom - o.Bottom) <= tol;
    public static Box Of(IEnumerable<Pt> pts)
    {
        double l = double.MaxValue, b = double.MaxValue, r = double.MinValue, t = double.MinValue;
        foreach (var p in pts) { l = Math.Min(l, p.X); r = Math.Max(r, p.X); b = Math.Min(b, p.Y); t = Math.Max(t, p.Y); }
        return l > r ? default : new(l, b, r, t);
    }
    public static Box Of(IEnumerable<Box> boxes) => boxes.Aggregate((a, b) => a.Union(b));
}

/// <summary>Geometri objek: satu atau beberapa poligon tertutup (boleh cekung).</summary>
public sealed class Outline(IEnumerable<Pt[]> parts)
{
    public IReadOnlyList<Pt[]> Parts { get; } = parts.Where(p => p.Length >= 3).ToList();
    public Box Bounds => _bounds ??= Box.Of(Parts.SelectMany(p => p));
    private Box? _bounds;

    public double Area => Parts.Sum(p => Math.Abs(SignedArea(p)));
    public Outline Translate(double dx, double dy) => new(Parts.Select(p => p.Select(q => new Pt(q.X + dx, q.Y + dy)).ToArray()));

    public Outline Rotate(double degrees, Pt pivot)
    {
        var (sin, cos) = SinCos(degrees);
        return new(Parts.Select(p => p.Select(q =>
        {
            double x = q.X - pivot.X, y = q.Y - pivot.Y;
            return new Pt(pivot.X + x * cos - y * sin, pivot.Y + x * sin + y * cos);
        }).ToArray()));
    }

    /// <summary>True bila kotak berada sepenuhnya di dalam salah satu bagian.</summary>
    public bool ContainsBox(Box b) => Parts.Any(p => PointInside(p, b.Center) && !p.Where((_, i) => EdgeTouches(p[i], p[(i + 1) % p.Length], b)).Any());

    private static bool PointInside(Pt[] p, Pt q)
    {
        bool inside = false;
        for (int i = 0, j = p.Length - 1; i < p.Length; j = i++)
            if (p[i].Y > q.Y != p[j].Y > q.Y && q.X < (p[j].X - p[i].X) * (q.Y - p[i].Y) / (p[j].Y - p[i].Y) + p[i].X) inside = !inside;
        return inside;
    }

    /// <summary>Uji ruas garis terhadap kotak (Liang–Barsky).</summary>
    private static bool EdgeTouches(Pt a, Pt b, Box r)
    {
        double t0 = 0, t1 = 1, dx = b.X - a.X, dy = b.Y - a.Y;
        foreach (var (p, q) in new[] { (-dx, a.X - r.Left), (dx, r.Right - a.X), (-dy, a.Y - r.Bottom), (dy, r.Top - a.Y) })
        {
            if (p == 0) { if (q < 0) return false; continue; }
            double t = q / p;
            if (p < 0) t0 = Math.Max(t0, t); else t1 = Math.Min(t1, t);
            if (t0 > t1) return false;
        }
        return true;
    }

    public static Outline FromBox(Box b) => new([[new(b.Left, b.Bottom), new(b.Right, b.Bottom), new(b.Right, b.Top), new(b.Left, b.Top)]]);

    /// <summary>sin/cos eksak untuk kelipatan 90° agar tidak muncul galat pembulatan.</summary>
    public static (double Sin, double Cos) SinCos(double degrees)
    {
        double d = ((degrees % 360) + 360) % 360;
        if (d == 0) return (0, 1);
        if (d == 90) return (1, 0);
        if (d == 180) return (0, -1);
        if (d == 270) return (-1, 0);
        return Math.SinCos(d * Math.PI / 180);
    }

    public static double SignedArea(IReadOnlyList<Pt> p)
    {
        double a = 0;
        for (int i = 0, j = p.Count - 1; i < p.Count; j = i++) a += p[j].X * p[i].Y - p[i].X * p[j].Y;
        return a / 2;
    }
}

/// <summary>Pendekatan kurva Bezier kubik menjadi garis dengan toleransi tetap.</summary>
public static class CurveFlattener
{
    public static void AppendBezier(List<Pt> output, Pt p0, Pt c1, Pt c2, Pt p3, double toleranceMm = 0.1)
    {
        // Jumlah segmen dari batas galat turunan kedua.
        double dx = Math.Max(Math.Abs(p0.X - 2 * c1.X + c2.X), Math.Abs(c1.X - 2 * c2.X + p3.X));
        double dy = Math.Max(Math.Abs(p0.Y - 2 * c1.Y + c2.Y), Math.Abs(c1.Y - 2 * c2.Y + p3.Y));
        int n = Math.Clamp((int)Math.Ceiling(Math.Sqrt(0.75 * Math.Sqrt(dx * dx + dy * dy) / toleranceMm)), 1, 96);
        for (int i = 1; i <= n; i++)
        {
            double t = (double)i / n, u = 1 - t;
            double a = u * u * u, b = 3 * u * u * t, c = 3 * u * t * t, d = t * t * t;
            output.Add(new(a * p0.X + b * c1.X + c * c2.X + d * p3.X, a * p0.Y + b * c1.Y + c * c2.Y + d * p3.Y));
        }
    }
}
