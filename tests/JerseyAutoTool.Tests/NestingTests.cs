using JerseyAutoTool.Core;
using JerseyAutoTool.Nesting;

namespace JerseyAutoTool.Tests;

public class NestingTests
{
    internal static Outline Rect(double w, double h, double x = 0, double y = 0) => Outline.FromBox(new(x, y, x + w, y + h));
    internal static Outline Poly(params double[] v) => new([Enumerable.Range(0, v.Length / 2).Select(i => new Pt(v[2 * i], v[2 * i + 1])).ToArray()]);
    /// <summary>Huruf U: lekukan 60×80 terbuka ke atas di dalam kotak 100×100.</summary>
    internal static Outline U() => Poly(0, 0, 100, 0, 100, 100, 80, 100, 80, 20, 20, 20, 20, 100, 0, 100);
    internal static MachineProfile Machine(double w, double h, double margin = 0, double gap = 0) => new() { WidthMm = w, MaxHeightMm = h, MarginMm = margin, GapMm = gap };
    internal static LayoutSettings Settings(bool rot = false, PlacementStrategy s = PlacementStrategy.Auto) => new() { Rotation = new() { Enabled = rot }, Strategy = s, ClosingMm = 0 };
    private static readonly FreeSpaceNestingEngine Engine = new();

    internal static List<Outline> Garment(double k = 1) =>
    [
        Poly(0, 0, 500 * k, 0, 500 * k, 420 * k, 440 * k, 470 * k, 470 * k, 640 * k, 330 * k, 700 * k, 250 * k, 640 * k, 170 * k, 700 * k, 30 * k, 640 * k, 60 * k, 470 * k, 0, 420 * k),
        Poly(0, 0, 500 * k, 0, 500 * k, 420 * k, 440 * k, 470 * k, 470 * k, 660 * k, 330 * k, 720 * k, 250 * k, 700 * k, 170 * k, 720 * k, 30 * k, 660 * k, 60 * k, 470 * k, 0, 420 * k),
        Poly(0, 0, 380 * k, 0, 380 * k, 60 * k, 300 * k, 170 * k, 190 * k, 210 * k, 80 * k, 170 * k, 0, 60 * k),
        Poly(0, 0, 380 * k, 0, 380 * k, 60 * k, 300 * k, 170 * k, 190 * k, 210 * k, 80 * k, 170 * k, 0, 60 * k),
    ];

    [Fact] public void Collision_uses_contour_not_bounding_box()
    {
        var inside = Rect(40, 60, 30, 30);
        Assert.False(PolygonOps.Collides(U(), inside));
        Assert.True(PolygonOps.Collides(U(), Rect(70, 60, 15, 30)));
        Assert.True(PolygonOps.Collides(U(), inside, gapMm: 11));
        Assert.False(PolygonOps.Collides(U(), inside, gapMm: 10));
    }

    [Fact] public void Collision_detects_full_containment() => Assert.True(PolygonOps.Collides(Rect(100, 100), Rect(10, 10, 40, 40)));

    [Fact] public void Places_small_part_inside_concave_free_space()
    {
        // Lembar hanya sebesar huruf U: kotak kecil hanya mungkin masuk ke dalam lekukannya.
        var r = Engine.Nest([new(1, "U", U()), new(2, "kecil", Rect(40, 60))], Machine(100, 100), Settings());
        Assert.Empty(r.Unplaced);
        Assert.Equal(1, r.SheetCount);
        Assert.Empty(LayoutValidator.Check(r.Machine, r.Placements));
    }

    [Fact] public void Fills_gap_left_between_earlier_objects()
    {
        // Dua objek besar meninggalkan celah; objek kecil harus kembali mengisi celah itu.
        var items = new List<NestItem> { new(1, "A", Rect(200, 100)), new(2, "B", Rect(60, 95)), new(3, "C", Rect(100, 90)), new(4, "D", Rect(35, 35)) };
        var r = Engine.Nest(items, Machine(300, 200), Settings());
        Assert.Equal(1, r.SheetCount);
        Assert.True(r.TotalUsedHeightMm <= 190.1);
    }

    [Theory] [InlineData(0, 0)] [InlineData(10, 5)] [InlineData(7.5, 12.25)]
    public void Garments_respect_margin_gap_and_never_overlap(double margin, double gap)
    {
        var items = new List<NestItem>();
        foreach (var k in new[] { 1.0, 0.85, 0.7 }) foreach (var o in Garment(k)) items.Add(new(items.Count, $"P{items.Count}", o));
        var m = Machine(1780, 1500, margin, gap);
        var r = Engine.Nest(items, m, Settings(rot: true));
        Assert.Empty(r.Unplaced);
        Assert.Equal(items.Count, r.Placements.Count);
        Assert.Empty(LayoutValidator.Check(m, r.Placements));
    }

    [Fact] public void Exact_fit_is_accepted()
    {
        var items = Enumerable.Range(0, 6).Select(i => new NestItem(i, "k", Rect(100, 50))).ToList();
        var r = Engine.Nest(items, Machine(330, 125, 10, 5), Settings()); // 3×100+2×5+2×10 = 330
        Assert.Equal(1, r.SheetCount);
        Assert.Empty(LayoutValidator.Check(r.Machine, r.Placements));
    }

    [Fact] public void Creates_more_sheets_and_reports_oversize()
    {
        var items = Enumerable.Range(0, 5).Select(i => new NestItem(i, "k", Rect(90, 90))).Append(new(9, "besar", Rect(500, 20))).ToList();
        var r = Engine.Nest(items, Machine(200, 100), Settings());
        Assert.Equal(3, r.SheetCount);
        Assert.Equal("besar", Assert.Single(r.Unplaced).Item.Label);
    }

    [Fact] public void Rotation_is_used_when_it_is_the_only_fit()
    {
        var item = new NestItem(1, "panjang", Rect(150, 40));
        Assert.Single(Engine.Nest([item], Machine(100, 200), Settings(rot: false)).Unplaced);
        var r = Engine.Nest([item], Machine(100, 200), Settings(rot: true));
        Assert.Contains(Assert.Single(r.Placements).AngleDegrees, new double[] { 90, 270 });
    }

    [Fact] public void Rotation_reduces_material()
    {
        // Dua segitiga siku-siku membentuk persegi hanya bila salah satunya diputar 180°.
        var tri = Poly(0, 0, 100, 0, 0, 100);
        List<NestItem> items = [new(1, "a", tri), new(2, "b", tri)];
        Assert.Equal(2, Engine.Nest(items, Machine(100, 100), Settings(rot: false)).SheetCount);
        var on = Engine.Nest(items, Machine(100, 100), Settings(rot: true));
        Assert.Equal(1, on.SheetCount);
        Assert.Empty(LayoutValidator.Check(on.Machine, on.Placements));
    }

    [Fact] public void Locked_items_never_rotate_and_grain_allows_only_180()
    {
        var items = new List<NestItem>();
        for (int i = 0; i < 12; i++) items.Add(new(i, "x", Poly(0, 0, 90, 0, 60, 40, 0, 30), RotationLocked: i % 3 == 0, GrainLocked: i % 3 == 1));
        var r = Engine.Nest(items, Machine(250, 400, 5, 3), Settings(rot: true));
        Assert.All(r.Placements.Where(p => p.Item.RotationLocked), p => Assert.Equal(0, p.AngleDegrees));
        Assert.All(r.Placements.Where(p => p.Item.GrainLocked), p => Assert.Equal(0, p.AngleDegrees % 180));
    }

    [Fact] public void Custom_angles_stay_valid()
    {
        var s = Settings(rot: true); s.Rotation.CustomStepDegrees = 15;
        var items = Garment(0.3).Concat(Garment(0.25)).Select((o, i) => new NestItem(i, $"P{i}", o)).ToList();
        var r = Engine.Nest(items, Machine(400, 600, 5, 4), s);
        Assert.Empty(LayoutValidator.Check(r.Machine, r.Placements));
    }

    [Fact] public void Is_deterministic()
    {
        var items = Garment().Concat(Garment(0.8)).Select((o, i) => new NestItem(i, $"P{i}", o)).ToList();
        var a = Engine.Nest(items, Machine(1500, 1500, 10, 5), Settings(rot: true));
        var b = new FreeSpaceNestingEngine().Nest(items, Machine(1500, 1500, 10, 5), Settings(rot: true));
        Assert.Equal(a.Placements.Select(p => (p.Item.Id, p.Sheet, p.AngleDegrees, p.Dx, p.Dy)), b.Placements.Select(p => (p.Item.Id, p.Sheet, p.AngleDegrees, p.Dx, p.Dy)));
    }

    [Fact] public void Multi_part_group_moves_as_one_unit()
    {
        var group = new Outline(Rect(80, 20, 500, 540).Parts.Concat(Rect(40, 30, 520, 500).Parts));
        var r = Engine.Nest([new(1, "grup", group), new(2, "lain", Rect(80, 20))], Machine(100, 100, 2, 2), Settings());
        Assert.Empty(r.Unplaced);
        var w = r.Placements.First(p => p.Item.Id == 1).World;
        Assert.Equal(60, w.Parts[0][0].Y - w.Parts[1][0].Y + 20, 6);
        Assert.Empty(LayoutValidator.Check(r.Machine, r.Placements));
    }

    [Fact] public void Random_irregular_shapes_never_violate_constraints()
    {
        var rnd = new Random(7);
        for (int round = 0; round < 8; round++)
        {
            var items = Enumerable.Range(0, 18).Select(i =>
            {
                int n = rnd.Next(3, 14);
                var pts = Enumerable.Range(0, n).Select(k => { double a = 2 * Math.PI * k / n, d = 15 + 50 * rnd.NextDouble(); return new Pt(300 + d * Math.Cos(a), -90 + d * Math.Sin(a)); }).ToArray();
                return new NestItem(i, $"R{i}", new Outline([pts]));
            }).ToList();
            var s = Settings(rot: true); s.ClosingMm = round % 2 == 0 ? 0 : 3; s.FillFromTop = round % 3 == 0;
            var m = Machine(400, 300, 6, 4);
            var r = Engine.Nest(items, m, s);
            Assert.Empty(r.Unplaced);
            Assert.Empty(LayoutValidator.Check(m, r.Placements));
        }
    }

    [Fact] public void Cancellation_stops_work()
    {
        using var cts = new CancellationTokenSource(); cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => Engine.Nest([new(1, "a", Rect(10, 10))], Machine(100, 100), Settings(), null, cts.Token));
    }

    [Fact] public void Offset_grows_polygon()
    {
        var o = PolygonOps.Offset(Rect(100, 50), 5);
        Assert.Equal(110, o.Bounds.Width, 2);
        Assert.Equal(60, o.Bounds.Height, 2);
    }

    [Fact] public void Closed_manual_position_is_validated()
    {
        var a = new Placement(new(1, "a", Rect(50, 50)), 0, 0, 0, 0);
        var b = new Placement(new(2, "b", Rect(50, 50)), 0, 0, 52, 0);
        Assert.Empty(LayoutValidator.Check(Machine(200, 200, 0, 2), [a, b]));
        Assert.Single(LayoutValidator.Check(Machine(200, 200, 0, 3), [a, b]));
        Assert.Single(LayoutValidator.Check(Machine(100, 200, 0, 2), [a, b]));
    }
}
