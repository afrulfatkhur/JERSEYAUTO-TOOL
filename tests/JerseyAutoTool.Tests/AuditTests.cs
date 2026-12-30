using JerseyAutoTool.Application;
using JerseyAutoTool.Core;
using JerseyAutoTool.CorelDraw;
using JerseyAutoTool.Nesting;

namespace JerseyAutoTool.Tests;

/// <summary>Regresi untuk cacat yang ditemukan saat audit.</summary>
public class AuditTests
{
    private static (SimulatedCorelDraw C, GeneratedRegistry R, List<SizeTemplate> T) Jersey(params ProductionUnit[] units)
    {
        var c = SimulatedCorelDraw.CreateDemo(); c.Connect(""); var reg = new GeneratedRegistry();
        var t = TemplateScanner.Scan(c.ReadSelection().Where(s => s.Name.StartsWith("POLA")).ToList(), "", "doc").Templates;
        new JerseyGenerator(reg).Run(c, units, t, new(), true, null, default);
        return (c, reg, t);
    }
    private static ProductionUnit U(int i, string size = "M") => new(i, "N" + i, "0" + i, size, "", "", i);
    private static MachineProfile M(double h = 1500) => new() { WidthMm = 1780, MaxHeightMm = h };

    private static void NoOverlap(SimulatedCorelDraw c, IEnumerable<int> ids, double gap)
    {
        var o = ids.Select(c.ReadOutline).ToList();
        for (int i = 0; i < o.Count; i++) for (int j = i + 1; j < o.Count; j++) Assert.False(PolygonOps.Collides(o[i], o[j], gap, 0.05), $"{i} menabrak {j}");
    }

    [Fact] public void Recomputing_after_rotation_uses_the_real_contour()
    {
        var (c, reg, _) = Jersey(U(1), U(2), U(3), U(4), U(5)); var svc = new LayoutService(reg); var set = new LayoutSettings(); var m = M();
        for (int round = 0; round < 3; round++)
        {
            var job = svc.Collect(c, LayoutSource.Jersey, set, null, default);
            var r = new FreeSpaceNestingEngine().Nest(job.Items, m, set);
            svc.Apply(c, job, r, set, null);
            NoOverlap(c, reg.Items().SelectMany(i => i.Ids), m.GapMm);
            set.Strategy = round == 0 ? PlacementStrategy.BestFit : PlacementStrategy.BottomLeft;
        }
    }

    [Fact] public void Turning_rotation_off_restores_original_direction()
    {
        var (c, reg, _) = Jersey(U(1), U(2)); var svc = new LayoutService(reg); var set = new LayoutSettings(); var m = M();
        var size = reg.Items().ToDictionary(i => i.Ids[0], i => c.Bounds(i.Ids[0])!.Value);
        void Run() { var job = svc.Collect(c, LayoutSource.Jersey, set, null, default); svc.Apply(c, job, new FreeSpaceNestingEngine().Nest(job.Items, m, set), set, null); }
        Run();
        Assert.Contains(size, s => Math.Abs(c.Bounds(s.Key)!.Value.Width - s.Value.Width) > 1);
        // Aplikasi ditutup dan dibuka lagi: arah asli tetap dikenali.
        reg = new GeneratedRegistry(); reg.Recover(c); svc = new LayoutService(reg);
        set.Rotation.Enabled = false; Run();
        Assert.All(size, s => { var b = c.Bounds(s.Key)!.Value; Assert.Equal(s.Value.Width, b.Width, 3); Assert.Equal(s.Value.Height, b.Height, 3); });
        NoOverlap(c, size.Keys, m.GapMm);
    }

    [Fact] public void Unnamed_template_with_same_id_in_other_document_is_rejected()
    {
        var c = new SimulatedCorelDraw(); c.Connect(""); 
        int body = c.Add(ShapeKind.Curve, "", NestingTests.Rect(500, 700)); c.Selection = [c.Group([body, c.AddText("M", 20, 20, 10), c.AddText("NAMAB", 100, 400, 40)], "")];
        var t = TemplateScanner.Scan(c.ReadSelection(), "", "A.cdr").Templates;
        var other = new SimulatedCorelDraw(); other.Connect("");
        int x = other.Add(ShapeKind.Curve, "", NestingTests.Rect(90, 90)); 
        while (x < c.Selection[0]) x = other.Add(ShapeKind.Curve, "", NestingTests.Rect(90, 90));
        Assert.NotNull(other.Peek(c.Selection[0]));
        Assert.Empty(TemplateResolver.Validate(t, [U(1)], c));
        Assert.NotEmpty(TemplateResolver.Validate(t, [U(1)], other));
    }

    [Fact] public void Row_index_column_is_not_used_as_jersey_number()
    {
        List<string[]> index = [["No", "Nama", "Size"], ["1", "Alexa", "L"], ["2", "Vicko", "M"], ["3", "Rara", "S"]];
        var m = OrderImport.Detect(index);
        Assert.Equal(-1, m[OrderField.Number]); Assert.True(m.IndexColumnSkipped);
        List<string[]> real = [["No", "Nama", "Size"], ["11", "Alexa", "L"], ["08", "Vicko", "M"]];
        Assert.Equal(0, OrderImport.Detect(real)[OrderField.Number]);
    }

    [Fact] public void Frames_of_other_layouts_stay_and_own_frames_never_pile_up()
    {
        var (c, reg, _) = Jersey(U(1)); var svc = new LayoutService(reg); var set = new LayoutSettings(); var m = M();
        new NopungGenerator(reg).Run(c, [U(1), U(2)], new(), 0, null, default);
        void Run(LayoutService s, LayoutSource src) { var job = s.Collect(c, src, set, null, default); s.Apply(c, job, new FreeSpaceNestingEngine().Nest(job.Items, m, set), set, null); }
        int Frames() => c.ReadPage().Count(x => x.Name.StartsWith("JAT|SHEET"));
        Run(svc, LayoutSource.Jersey); Assert.Equal(1, Frames());
        Run(svc, LayoutSource.Nopung); Assert.Equal(2, Frames());
        reg.Recover(c); Run(new LayoutService(reg), LayoutSource.Jersey); Assert.Equal(2, Frames());
        reg.DeleteExisting(c, GeneratedKind.Jersey); Assert.Equal(1, Frames());
    }

    [Fact] public void Failure_while_removing_old_results_keeps_the_new_ones()
    {
        var (c, reg, t) = Jersey(U(1)); int n = c.ReadPage().Count; c.FailDeleteOnce = true;
        var rep = new JerseyGenerator(reg).Run(c, [U(1)], t, new(), true, null, default);
        Assert.Contains(rep.Warnings, w => w.Contains("tidak bisa dihapus"));
        Assert.Equal(4, reg.Items(GeneratedKind.Jersey).Count(i => c.Peek(i.Ids[0]) != null)); Assert.Equal(n + 1, c.ReadPage().Count);
    }

    [Fact] public void Unit_layout_after_piece_layout_asks_to_undo_first()
    {
        var (c, reg, _) = Jersey(U(1), U(2)); var svc = new LayoutService(reg); var set = new LayoutSettings();
        var job = svc.Collect(c, LayoutSource.Jersey, set, null, default); svc.Apply(c, job, new FreeSpaceNestingEngine().Nest(job.Items, M(), set), set, null);
        set.Level = NestingLevel.LogicalGroup;
        Assert.Contains("Batalkan layout", Assert.Throws<CorelException>(() => svc.Collect(c, LayoutSource.Jersey, set, null, default)).Message);
        svc.Rollback(c);
        Assert.Equal(2, svc.Collect(c, LayoutSource.Jersey, set, null, default).Items.Count);
    }

    [Fact] public void Orders_survive_restart()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".db");
        var a = new Infrastructure.SqliteAppStore(path);
        a.SaveOrders(new() { Mode = InputMode.Excel, ExcelFile = "x.xlsx", Excel = [new() { Name = "V", Number = "08", SizeText = "M" }], Manual = [new() { SizeText = "S Anak", QuantityText = "4" }] });
        var s = new Infrastructure.SqliteAppStore(path).LoadOrders();
        Assert.Equal((InputMode.Excel, "08", "4"), (s.Mode, s.Excel[0].Number, s.Manual[0].QuantityText));
        File.Delete(path);
    }
}
