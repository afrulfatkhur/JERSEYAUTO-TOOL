using JerseyAutoTool.Core;

namespace JerseyAutoTool.Nesting;

/// <summary>Objek yang akan ditempatkan. Outline memakai koordinat asli dokumen (mm).</summary>
public sealed record NestItem(int Id, string Label, Outline Outline, bool RotationLocked = false, bool GrainLocked = false);

/// <summary>Hasil penempatan: putar AngleDegrees terhadap Pivot (pusat kotak asli), lalu geser (Dx, Dy).</summary>
public sealed record Placement(NestItem Item, int Sheet, double AngleDegrees, double Dx, double Dy)
{
    public Pt Pivot => Item.Outline.Bounds.Center;
    private Outline? _world;
    /// <summary>Kontur pada koordinat lembar (0,0 = kiri bawah).</summary>
    public Outline World => _world ??= Item.Outline.Rotate(AngleDegrees, Pivot).Translate(Dx, Dy);
    public Placement MoveBy(double dx, double dy) => new(Item, Sheet, AngleDegrees, Dx + dx, Dy + dy);
    public Placement WithAngle(double angle) => new(Item, Sheet, ((angle % 360) + 360) % 360, Dx, Dy);
    public Placement OnSheet(int sheet) => new(Item, sheet, AngleDegrees, Dx, Dy);
}

public sealed record Unplaced(NestItem Item, string Reason);
public sealed record NestProgress(string Stage, int Done, int Total);

public sealed record SheetStats(int Sheet, int Count, double UsedHeightMm, double UsedAreaMm2, double FreeAreaMm2, double UtilizationPercent, double FullSheetPercent);

public sealed class NestResult(MachineProfile machine, IReadOnlyList<Placement> placements, IReadOnlyList<Unplaced> unplaced, bool fillFromTop, string strategy)
{
    public MachineProfile Machine { get; } = machine;
    public IReadOnlyList<Placement> Placements { get; } = placements;
    public IReadOnlyList<Unplaced> Unplaced { get; } = unplaced;
    public bool FillFromTop { get; } = fillFromTop;
    public string Strategy { get; } = strategy;
    public int SheetCount => Placements.Count == 0 ? 0 : Placements.Max(p => p.Sheet) + 1;
    public double TotalUsedHeightMm => Stats.Sum(s => s.UsedHeightMm);
    private List<SheetStats>? _stats;

    public IReadOnlyList<SheetStats> Stats => _stats ??= Enumerable.Range(0, SheetCount).Select(n =>
    {
        var on = Placements.Where(p => p.Sheet == n).ToList();
        double area = on.Sum(p => p.Item.Outline.Area);
        double used = on.Count == 0 ? 0 : FillFromTop
            ? Machine.MaxHeightMm - on.Min(p => p.World.Bounds.Bottom) + Machine.MarginMm
            : on.Max(p => p.World.Bounds.Top) + Machine.MarginMm;
        used = Math.Min(used, Machine.MaxHeightMm);
        double full = Machine.WidthMm * Machine.MaxHeightMm;
        return new SheetStats(n, on.Count, used, area, full - area, used <= 0 ? 0 : 100 * area / (Machine.WidthMm * used), 100 * area / full);
    }).ToList();

    /// <summary>Pemakaian bahan total: luas objek / (lebar mesin × tinggi terpakai).</summary>
    public double UtilizationPercent => TotalUsedHeightMm <= 0 ? 0 : 100 * Stats.Sum(s => s.UsedAreaMm2) / (Machine.WidthMm * TotalUsedHeightMm);

    public NestResult Replace(IReadOnlyList<Placement> placements) => new(Machine, placements, Unplaced, FillFromTop, Strategy + " + manual");
}

/// <summary>Pemeriksaan akhir memakai kontur asli, terpisah dari mesin penempatan.</summary>
public static class LayoutValidator
{
    public sealed record Violation(int ItemA, int? ItemB, string Message);

    public static List<Violation> Check(MachineProfile m, IReadOnlyList<Placement> placements, double toleranceMm = 0.03)
    {
        var list = new List<Violation>();
        for (int i = 0; i < placements.Count; i++)
        {
            var a = placements[i];
            var b = a.World.Bounds;
            double lim = m.MarginMm - toleranceMm;
            if (b.Left < lim || b.Bottom < lim || b.Right > m.WidthMm - lim || b.Top > m.MaxHeightMm - lim)
                list.Add(new(a.Item.Id, null, $"{a.Item.Label}: keluar dari batas mesin/margin"));
            for (int j = i + 1; j < placements.Count; j++)
                if (placements[j].Sheet == a.Sheet && PolygonOps.Collides(a.World, placements[j].World, m.GapMm, toleranceMm))
                    list.Add(new(a.Item.Id, placements[j].Item.Id, $"{a.Item.Label} ↔ {placements[j].Item.Label}: bertabrakan atau jarak kurang dari gap"));
        }
        return list;
    }
}
