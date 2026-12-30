using JerseyAutoTool.Application;
using JerseyAutoTool.Core;
using JerseyAutoTool.CorelDraw;
using JerseyAutoTool.Nesting;

namespace JerseyAutoTool.Tests;

/// <summary>Test alur dengan CorelDRAW tiruan. Tidak membuktikan perilaku COM asli.</summary>
public class WorkflowTests
{
    private static SimulatedCorelDraw New() { var c = new SimulatedCorelDraw(); c.Connect(""); return c; }
    private static SimulatedCorelDraw Demo() { var c = SimulatedCorelDraw.CreateDemo(); c.Connect(""); return c; }
    private static ProductionUnit Unit(int i, string name, string no, string? size = "M", string group = "") => new(i, name, no, size, "", group, i);
    private static string Snapshot(SimulatedCorelDraw c, IEnumerable<int> ids) => string.Join("\n", ids.Select(id => { var s = c.Read(id)!; return $"{id}|{s.Name}|{s.Bounds}|{s.Text}|{s.SelfAndDescendants().Count()}|{c.ReadOutline(id).Area:F4}"; }));

    // ── Nopung Generator ──

    [Theory]
    [InlineData(GeneratorMode.NameOnly, "VICKO")] [InlineData(GeneratorMode.NumberOnly, "08")] [InlineData(GeneratorMode.NameAndNumber, "08,VICKO")]
    [InlineData(GeneratorMode.NameNumberGroup, "08,VICKO")] [InlineData(GeneratorMode.DoubleNameShadow, "VICKO,TIM A,VICKO")]
    public void Plan_contains_expected_elements(GeneratorMode mode, string texts)
    {
        var p = Assert.Single(NopungPlanner.Plan([Unit(1, "Vicko", "08", group: "Tim A")], new() { Mode = mode }));
        Assert.Equal(texts.Split(','), p.Elements.Select(e => e.Text));
    }

    [Fact] public void Shadow_is_behind_with_offset_and_colour()
    {
        var s = new GeneratorSettings { Mode = GeneratorMode.DoubleNameShadow, ShadowOffsetX = 4, ShadowOffsetY = -2, ShadowColor = "#112233" };
        var e = NopungPlanner.Plan([Unit(1, "A", "")], s)[0].Elements;
        Assert.Equal((ElementKind.Shadow, 4d, -2d, "#112233"), (e[0].Kind, e[0].OffsetX, e[0].OffsetY, e[0].Style.Fill));
        Assert.Equal(ElementKind.Name, e[^1].Kind);
        Assert.NotEqual("#112233", s.Name.Fill);
    }

    [Fact] public void Name_number_become_one_group_and_regenerate_without_duplicates()
    {
        var c = New(); var reg = new GeneratedRegistry(); var g = new NopungGenerator(reg);
        int mine = c.Add(ShapeKind.Curve, "MILIK USER", NestingTests.U());
        var units = new[] { Unit(1, "Alexa", "11"), Unit(2, "Vicko", "08") };
        g.Run(c, units, new(), 0, null, default);
        Assert.Equal(3, c.ReadPage().Count);
        Assert.All(reg.Items(GeneratedKind.Nopung), i => Assert.Equal(2, c.Read(i.Ids[0])!.Children.Count));
        g.Run(c, units, new(), 0, null, default);
        Assert.Equal(3, c.ReadPage().Count);
        Assert.NotNull(c.Peek(mine));
        Assert.Contains(c.ReadPage(true).SelectMany(x => x.SelfAndDescendants()), x => x.Text == "08");
    }

    [Fact] public void Object_only_copies_selection_without_touching_it()
    {
        var c = New(); int id = c.Add(ShapeKind.Curve, "LOGO", NestingTests.U()); c.Selection = [id];
        var before = Snapshot(c, [id]); var reg = new GeneratedRegistry();
        new NopungGenerator(reg).Run(c, [], new() { Mode = GeneratorMode.ObjectOnly }, 7, null, default);
        Assert.Equal(7, reg.Items().Count); Assert.Equal(before, Snapshot(c, [id]));
    }

    [Fact] public void Corel_template_double_layers_are_filled_and_scaled_together()
    {
        var c = New();
        int g = c.Group([c.AddText("NAMA", 3, -3, 50), c.AddText("NAMA", 0, 0, 50), c.AddText("00", 2, -200, 150), c.AddText("00", 0, -198, 150)], "TEMPLATE");
        c.Selection = [g]; var before = Snapshot(c, [g]); var reg = new GeneratedRegistry();
        var s = new GeneratorSettings { UseCorelTemplate = true }; s.Name.MaxWidthMm = 120;
        new NopungGenerator(reg).Run(c, [Unit(1, "Panjang Sekali", "07")], s, 0, null, default);
        var kids = c.Read(reg.Items()[0].Ids[0])!.Children;
        Assert.Equal(["PANJANG SEKALI", "PANJANG SEKALI", "07", "07"], kids.Select(k => k.Text));
        Assert.All(kids.Take(2), k => Assert.True(k.Bounds.Width <= 120.001));
        Assert.Equal(3, kids[0].Bounds.Center.X - kids[1].Bounds.Center.X, 3);
        Assert.Equal(before, Snapshot(c, [g]));
    }

    [Fact] public void Failed_generation_leaves_nothing_behind()
    {
        var c = New(); var reg = new GeneratedRegistry(); using var cts = new CancellationTokenSource();
        var p = new SyncProgress(x => { if (x.Done == 2) cts.Cancel(); });
        Assert.ThrowsAny<OperationCanceledException>(() => new NopungGenerator(reg).Run(c, Enumerable.Range(1, 5).Select(i => Unit(i, "N", "1")).ToList(), new(), 0, p, cts.Token));
        Assert.Empty(c.ReadPage());
    }

    private sealed class SyncProgress(Action<WorkProgress> a) : IProgress<WorkProgress> { public void Report(WorkProgress v) => a(v); }

    [Theory]
    [InlineData(FitMode.MaxWidth, 100, 50)] [InlineData(FitMode.MaxHeight, 200, 20)] [InlineData(FitMode.MaxWidthHeight, 80, 20)] [InlineData(FitMode.None, 200, 50)]
    public void Text_fit_only_shrinks(FitMode mode, double w, double h)
    {
        Assert.Equal((w, h), TextFit.Apply(200, 50, mode, 100, 20));
        Assert.Equal((50, 10), TextFit.Apply(50, 10, mode, 100, 20));
    }

    // ── Pemetaan pola ──

    [Fact] public void Detects_roles_sizes_and_shared_sleeve_without_mirror()
    {
        var c = Demo(); var d = PatternDetector.Detect(c.ReadSelection());
        Assert.Equal(60, d.Mappings.Count);
        Assert.All(d.Mappings, m => { Assert.True(m.Enabled); Assert.False(m.Mirror); Assert.NotNull(m.SizeId); });
        Assert.Equal(15, d.Mappings.Count(m => m.Role == PieceRole.LeftSleeve && m.ArtworkNames[0] == "ARTWORK LENGAN"));
        Assert.All(d.Mappings.Where(m => m.Role == PieceRole.Front), m => Assert.Equal("ARTWORK DEPAN", m.ArtworkNames[0]));
        Assert.Empty(d.Issues);
    }

    [Fact] public void Ambiguous_patterns_are_reported_not_guessed()
    {
        var c = New();
        c.Selection = [c.Add(ShapeKind.Curve, "POLA A", SimulatedCorelDraw.Body(500, 700, .8)), c.Add(ShapeKind.Curve, "POLA B", SimulatedCorelDraw.Body(500, 720, .9)),
            c.Add(ShapeKind.Curve, "POLA LENGAN", SimulatedCorelDraw.Sleeve(400, 200)), c.Add(ShapeKind.Curve, "POLA DEPAN KECIL", NestingTests.Rect(20, 20))];
        var d = PatternDetector.Detect(c.ReadSelection());
        Assert.Empty(d.Mappings); Assert.Equal(4, d.Issues.Count);
        Assert.Contains(d.Patterns[2].Likely, r => r == PieceRole.LeftSleeve); Assert.Contains(d.Patterns[2].Likely, r => r == PieceRole.RightSleeve);
    }

    [Fact] public void Two_patterns_with_same_role_are_ambiguous()
    {
        var c = New(); c.Selection = [c.Add(ShapeKind.Curve, "FRONT", NestingTests.Rect(50, 70)), c.Add(ShapeKind.Curve, "DEPAN", NestingTests.Rect(50, 70, 100))];
        Assert.Empty(PatternDetector.Detect(c.ReadSelection()).Mappings);
    }

    [Fact] public void Layer_plus_geometry_is_enough_without_object_names()
    {
        var c = New();
        c.Selection = [c.Add(ShapeKind.Curve, "", NestingTests.Rect(500, 700), layer: "DEPAN"), c.Add(ShapeKind.Curve, "", NestingTests.Rect(500, 720), layer: "BELAKANG")];
        Assert.Equal([PieceRole.Front, PieceRole.Back], PatternDetector.Detect(c.ReadSelection()).Mappings.Select(m => m.Role));
    }

    // ── PowerClip ──

    [Theory]
    [InlineData(FitPolicy.Cover, 1400, 700)] [InlineData(FitPolicy.Contain, 500, 250)] [InlineData(FitPolicy.FitWidth, 500, 250)] [InlineData(FitPolicy.FitHeight, 1400, 700)] [InlineData(FitPolicy.Manual, 200, 100)]
    public void Fit_policies_keep_aspect_ratio(FitPolicy p, double w, double h)
    {
        var f = PowerClipService.Fit(200, 100, new(0, 0, 500, 700), new() { Policy = p, OffsetX = 5 });
        Assert.Equal((w, h), (f.Width, f.Height)); Assert.Equal(new Pt(255, 350), f.Center);
    }

    private static (SimulatedCorelDraw C, PowerClipService S, List<ClipMapping> M, GeneratedRegistry R) Clip()
    {
        var c = Demo(); var r = new GeneratedRegistry();
        return (c, new(r), PatternDetector.Detect(c.ReadSelection()).Mappings.Where(m => m.SizeId is "M" or "KID_S").ToList(), r);
    }

    [Fact] public void Powerclip_keeps_originals_and_is_repeatable()
    {
        var (c, s, m, reg) = Clip(); var originals = c.Selection.ToList(); var before = Snapshot(c, originals); int count = c.ReadPage().Count;
        var rep = s.Apply(c, m, 3000, 0, null, default);
        Assert.True(rep.Ok, rep.ToString()); Assert.Equal(8, rep.Successes.Count); Assert.Equal(count + 8, c.ReadPage().Count);
        s.Apply(c, m, 3000, 0, null, default);
        Assert.Equal(count + 8, c.ReadPage().Count);
        Assert.Equal(before, Snapshot(c, originals));
        Assert.Equal(8, reg.Items(GeneratedKind.Clip).Count);
        Assert.Equal(8, s.Rollback(c));
        Assert.Equal(count, c.ReadPage().Count); Assert.Equal(before, Snapshot(c, originals));
    }

    [Fact] public void Powerclip_failure_is_reported_and_cleaned_while_others_continue()
    {
        var (c, s, m, _) = Clip(); int count = c.ReadPage().Count; c.FailPowerClipAt = 2;
        var rep = s.Apply(c, m, 0, 0, null, default);
        Assert.Single(rep.Failures); Assert.Equal(7, rep.Successes.Count); Assert.Equal(count + 7, c.ReadPage().Count);
        c.FailPowerClipAt = 0;
        Assert.True(s.Apply(c, m, 0, 0, null, default).Ok); Assert.Equal(count + 8, c.ReadPage().Count);
    }

    [Fact] public void Silent_powerclip_failure_is_never_reported_as_success()
    {
        var (c, s, m, _) = Clip(); c.SilentPowerClipFailure = true; int count = c.ReadPage().Count;
        var rep = s.Apply(c, m, 0, 0, null, default);
        Assert.Empty(rep.Successes); Assert.Equal(8, rep.Failures.Count); Assert.Equal(count, c.ReadPage().Count);
    }

    [Fact] public void Mirror_only_when_user_enables_it()
    {
        var c = New(); int pat = c.Add(ShapeKind.Curve, "POLA", NestingTests.Rect(100, 100)), art = c.Add(ShapeKind.Curve, "ART", NestingTests.Poly(0, 0, 100, 0, 0, 100));
        double Lean(bool mirror)
        {
            var s = new PowerClipService(new()); s.Apply(c, [new() { PatternId = pat, ArtworkIds = [art], Mirror = mirror }], 0, 0, null, default);
            return c.Page.First(n => n.Id == s.LastOutputs[0].ContainerId).Clip[0].Shape.Parts[0].MaxBy(p => p.Y).X;
        }
        Assert.Equal(0, Lean(false), 6); Assert.Equal(100, Lean(true), 6);
    }

    [Fact] public void Artwork_can_be_restored_from_clip_after_user_deletes_it()
    {
        var c = New(); int pat = c.Add(ShapeKind.Curve, "POLA", NestingTests.Rect(100, 100)), art = c.Add(ShapeKind.Bitmap, "ART", NestingTests.Rect(200, 100));
        var s = new PowerClipService(new()); s.Apply(c, [new() { PatternId = pat, ArtworkIds = [art] }], 0, 0, null, default);
        c.Rename(art, JatNames.Temp); c.DeleteGenerated(art);
        Assert.True(s.RestoreArtwork(c).Ok);
        Assert.Contains(c.ReadPage(), x => x.Name.StartsWith("ARTWORK") && x.Kind == ShapeKind.Bitmap);
        Assert.Equal(1, c.PowerClipContentCount(s.LastOutputs[0].ContainerId));
    }

    [Fact] public void Validation_rejects_bad_mappings()
    {
        var c = New(); int open = c.Add(ShapeKind.Bitmap, "x", NestingTests.Rect(10, 10));
        Assert.Contains("kontur tertutup", Assert.Throws<CorelException>(() => new PowerClipService(new()).Apply(c, [new() { PatternId = open, ArtworkIds = [open] }], 0, 0, null, default)).Message);
    }

    [Fact] public void Preset_matches_unique_names_only()
    {
        var (c, _, m, _) = Clip();
        var preset = new MappingPreset { Name = "p", Mappings = m };
        var (maps, issues) = PowerClipService.ApplyPreset(preset, c.ReadPage(true));
        Assert.Empty(issues); Assert.Equal(m.Select(x => x.PatternId), maps.Select(x => x.PatternId));
        c.Add(ShapeKind.Curve, m[0].PatternName, NestingTests.Rect(5, 5));
        (maps, issues) = PowerClipService.ApplyPreset(preset, c.ReadPage(true));
        Assert.Single(issues); Assert.False(maps[0].Enabled);
    }

    // ── Jersey + layout ──

    [Fact] public void Full_flow_generate_nest_apply_rollback()
    {
        var c = Demo(); var reg = new GeneratedRegistry();
        var scan = TemplateScanner.Scan(c.ReadSelection().Where(s => s.Name.StartsWith("POLA")).ToList(), "", "doc");
        Assert.Empty(scan.Problems); Assert.Equal(15, scan.Templates.Count); Assert.All(scan.Templates, t => Assert.Equal(4, t.Pieces.Count));
        var units = new[] { Unit(1, "Vicko", "08", "M"), Unit(2, "Rara", "17", "KID_S"), Unit(3, "", "", "8XL") };
        var before = Snapshot(c, c.Selection);
        var rep = new JerseyGenerator(reg).Run(c, units, scan.Templates, new(), true, null, default);
        Assert.Equal(12, reg.Items(GeneratedKind.Jersey).Count);
        var texts = reg.Items(GeneratedKind.Jersey).Where(i => i.Unit == 1).SelectMany(i => c.Read(i.Ids[0])!.SelfAndDescendants()).Select(x => x.Text).ToList();
        Assert.Contains("VICKO", texts); Assert.Equal(2, texts.Count(t => t == "08")); Assert.DoesNotContain("NAMAB", texts);
        Assert.DoesNotContain(reg.Items(GeneratedKind.Jersey).Where(i => i.Unit == 3).SelectMany(i => c.Read(i.Ids[0])!.SelfAndDescendants()), x => x.Text is "NAMAB" or "00B" or "00D");
        Assert.Equal(before, Snapshot(c, c.Selection));

        var svc = new LayoutService(reg); var set = new LayoutSettings();
        var job = svc.Collect(c, LayoutSource.Jersey, set, null, default);
        var m = new MachineProfile { WidthMm = 1780, MaxHeightMm = 3000 };
        var res = new FreeSpaceNestingEngine().Nest(job.Items, m, set);
        Assert.Empty(res.Unplaced); Assert.Empty(LayoutValidator.Check(m, res.Placements));
        // Luas tiap potongan = luas polanya saja; teks di dalam pola tidak dihitung ganda.
        var src = scan.Templates.First(t => t.SizeId == "M").Pieces[1].Members[0].ShapeId;
        Assert.Equal(c.ReadOutline(c.Descend(src, [1])).Area, job.Items.First(i => i.Label.Contains("Vicko") && i.Label.Contains("BELAKANG")).Outline.Area, 0);
        var ids = job.ShapeIds.Values.SelectMany(x => x).ToList(); var pos = Snapshot(c, ids); int count = c.ReadPage().Count;
        Assert.True(svc.Apply(c, job, res, set, null).Ok);
        // Bukti independen: baca ulang kontur dari dokumen dan periksa tabrakan serta batas mesin.
        var sheet = c.ReadPage().First(s => s.Name == JatNames.Sheet("Jersey", 1)).Bounds;
        var placed = ids.Select(c.ReadOutline).ToList();
        for (int i = 0; i < placed.Count; i++)
        {
            Assert.True(placed[i].Bounds.Left >= sheet.Left + m.MarginMm - .05);
            for (int j = i + 1; j < placed.Count; j++) Assert.False(PolygonOps.Collides(placed[i], placed[j], m.GapMm, 0.05));
        }
        Assert.Equal(before, Snapshot(c, c.Selection));
        svc.Rollback(c);
        Assert.Equal(count, c.ReadPage().Count);
        Assert.Equal(job.Bounds.OrderBy(b => b.Key).Select(b => (b.Key, Math.Round(b.Value.Left, 3), Math.Round(b.Value.Top, 3))), ids.Order().Select(i => { var b = c.Peek(i)!.Bounds; return (i, Math.Round(b.Left, 3), Math.Round(b.Top, 3)); }));
    }

    [Fact] public void Logical_group_moves_all_pieces_together_and_individual_splits_groups()
    {
        var c = New(); var reg = new GeneratedRegistry();
        new NopungGenerator(reg).Run(c, [Unit(1, "A", "1"), Unit(2, "B", "2")], new() { Mode = GeneratorMode.NameAndNumber }, 0, null, default);
        var svc = new LayoutService(reg);
        Assert.Equal(4, svc.Collect(c, LayoutSource.Nopung, new(), null, default).Items.Count);
        var job = svc.Collect(c, LayoutSource.Nopung, new() { Level = NestingLevel.LogicalGroup }, null, default);
        Assert.Equal(2, job.Items.Count); Assert.All(job.ShapeIds.Values, v => Assert.Equal(2, v.Count));
        new NopungGenerator(reg).Run(c, [Unit(1, "A", "1"), Unit(2, "B", "2")], new() { Mode = GeneratorMode.NameNumberGroup }, 0, null, default);
        Assert.Equal(2, svc.Collect(c, LayoutSource.Nopung, new(), null, default).Items.Count);
        Assert.Equal(4, svc.Collect(c, LayoutSource.Nopung, new() { Level = NestingLevel.IndividualObject }, null, default).Items.Count);
    }

    [Fact] public void Selection_layout_works_on_copies_and_moved_objects_are_rejected()
    {
        var c = New(); int a = c.Add(ShapeKind.Curve, "a", NestingTests.U()), b = c.Add(ShapeKind.Curve, "b", NestingTests.Rect(40, 60)); c.Selection = [a, b];
        var before = Snapshot(c, [a, b]); var svc = new LayoutService(new()); var set = new LayoutSettings(); var m = NestingTests.Machine(300, 300, 5, 3);
        var job = svc.Collect(c, LayoutSource.Selection, set, null, default); var r = new FreeSpaceNestingEngine().Nest(job.Items, m, set);
        svc.Apply(c, job, r, set, null);
        Assert.Equal(before, Snapshot(c, [a, b])); Assert.Equal(5, c.ReadPage().Count);
        svc.Rollback(c); Assert.Equal(2, c.ReadPage().Count);
        c.Move(a, 10, 0);
        Assert.Contains("berubah", Assert.Throws<CorelException>(() => svc.Apply(c, job, r, set, null)).Message);
    }

    [Fact] public void Apply_reads_each_object_only_twice_and_cancel_restores_positions()
    {
        var c = New(); var ids = Enumerable.Range(0, 30).Select(i => c.Add(ShapeKind.Curve, JatNames.Jersey(i + 1, 1, "x"), NestingTests.Rect(50, 40, i * 60))).ToList();
        var reg = new GeneratedRegistry(); reg.Recover(c); var svc = new LayoutService(reg); var set = new LayoutSettings(); var m = NestingTests.Machine(300, 300, 5, 3);
        var job = svc.Collect(c, LayoutSource.Jersey, set, null, default); var r = new FreeSpaceNestingEngine().Nest(job.Items, m, set);
        var before = Snapshot(c, ids);
        using var cts = new CancellationTokenSource();
        Assert.ThrowsAny<OperationCanceledException>(() => svc.Apply(c, job, r, set, new SyncProgress(x => { if (x.Done == 10) cts.Cancel(); }), cts.Token));
        Assert.Equal(30, c.ReadPage().Count);
        Assert.All(ids, id => Assert.True(c.Bounds(id)!.Value.Near(job.Bounds[id], 1e-6)));
        int start = c.ReadCount;
        svc.Apply(c, job, r, set, null);
        Assert.True(c.ReadCount - start <= 2 * ids.Count, $"{c.ReadCount - start} pembacaan");
    }

    [Fact] public void Missing_template_blocks_production_and_scale_rule_is_explicit()
    {
        var c = Demo(); var all = TemplateScanner.Scan(c.ReadSelection().Where(s => s.Name.StartsWith("POLA")).ToList(), "", "doc").Templates;
        var noM = all.Where(t => t.SizeId != "M").ToList();
        Assert.Contains("template untuk M", Assert.Throws<CorelException>(() => new JerseyGenerator(new()).Run(c, [Unit(1, "A", "1", "M")], noM, new(), true, null, default)).Message);
        noM.Add(new() { SizeId = "M", ScaleFromSizeId = "L", ScaleX = .95, ScaleY = .9 });
        var reg = new GeneratedRegistry(); new JerseyGenerator(reg).Run(c, [Unit(1, "A", "1", "M")], noM, new(), true, null, default);
        var src = all.First(t => t.SizeId == "L").Pieces[0]; var got = c.Peek(reg.Items()[0].Ids[0])!.Bounds;
        Assert.Equal(src.WidthMm * .95, got.Width, 2); Assert.Equal(src.HeightMm * .9, got.Height, 2);
    }

    [Fact] public void Template_scan_attaches_loose_labels_and_rejects_mixed_sizes()
    {
        var c = New();
        c.Add(ShapeKind.Curve, "DEPAN", NestingTests.Rect(500, 700)); c.AddText("M Anak", 20, 20, 10); c.AddText("NAMAD", 100, 300, 40);
        c.Selection = c.Page.Select(p => p.Id).ToList();
        var s = TemplateScanner.Scan(c.ReadSelection(), "", ""); var t = Assert.Single(s.Templates);
        Assert.Equal("KID_M", t.SizeId); Assert.Equal(3, Assert.Single(t.Pieces).Members.Count);
        c.AddText("XL", 200, 20, 10); c.Selection = c.Page.Select(p => p.Id).ToList();
        Assert.Single(TemplateScanner.Scan(c.ReadSelection(), "", "").Problems);
    }

    [Fact] public void User_objects_can_never_be_deleted()
    {
        var c = New(); int id = c.Add(ShapeKind.Curve, "ARTWORK", NestingTests.U());
        Assert.Throws<CorelException>(() => c.DeleteGenerated(id)); Assert.NotNull(c.Peek(id));
    }

    [Fact] public void Registry_recovers_from_document_names()
    {
        var c = New(); new NopungGenerator(new()).Run(c, [Unit(1, "A", "1"), Unit(2, "B", "2")], new(), 0, null, default);
        var fresh = new GeneratedRegistry(); Assert.Equal(2, fresh.Recover(c)); Assert.Equal([1, 2], fresh.Items().Select(i => i.Unit));
    }

    [Fact] public void Self_test_passes_on_simulator_and_catches_silent_failure()
    {
        var c = New(); var r = CorelSelfTest.Run(c);
        Assert.True(r.All(s => s.Passed), string.Join("\n", r.Where(s => !s.Passed)));
        c.SilentPowerClipFailure = true; Assert.Contains(CorelSelfTest.Run(c), s => !s.Passed);
    }

    [Fact] public async Task Session_reports_missing_connection_and_document_change()
    {
        var sim = New(); int changes = 0;
        using var s = new CorelSession(() => sim, () => sim) { DocumentChanged = _ => changes++ };
        await Assert.ThrowsAsync<CorelException>(() => s.RunAsync(c => 1));
        await s.ConnectAsync("", true); await s.RunAsync(c => 1); Assert.Equal(1, changes);
        sim.DocumentName = "lain.cdr"; await s.RunAsync(c => 1); Assert.Equal(2, changes);
        sim.Disconnect(); await Assert.ThrowsAsync<CorelException>(() => s.RunAsync(c => 1)); Assert.False(s.Status.Connected);
    }
}
