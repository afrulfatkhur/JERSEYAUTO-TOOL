using JerseyAutoTool.App.Canvases;

namespace JerseyAutoTool.App.Pages;

internal sealed class LayoutPage : PageBase
{
    public const string GenerateAction = "Generate jersey", ApplyAction = "Terapkan layout";
    public override string Title => "Auto Layout";
    public override string Subtitle => "Nesting ruang bebas memakai kontur asli pola, dengan rotasi otomatis";

    private readonly LayoutCanvas _canvas = new();
    private readonly DataGridView _grid = Ui.Grid(false);
    private readonly ComboBox _source, _machine = Ui.Combo(200), _level, _strategy;
    private readonly Label _sourceInfo = Ui.Note(""), _stats = new() { AutoSize = false, Dock = DockStyle.Fill, Font = Theme.Bold, TextAlign = ContentAlignment.MiddleLeft }, _sheet = Ui.Label("Layout –", font: Theme.Bold);
    private readonly BrutButton _generate, _apply;
    private readonly CheckBox _copies;
    /// <summary>Objek yang rotasinya dikunci, berdasarkan Id CorelDRAW karena label bisa kembar.</summary>
    private readonly HashSet<int> _locked = [];
    /// <summary>Kunci rotasi berubah atau layout sudah diterapkan: hasil di layar tidak boleh diterapkan lagi sebelum dihitung ulang.</summary>
    private string _outdated = "";
    private LayoutJob? _job;
    private bool _loading;

    public LayoutPage(IShell shell) : base(shell)
    {
        var L = App.Settings.Layout;
        void Save() { if (!_loading) { App.SaveSettings(); Stale(); } }
        _source = Ui.Combo<LayoutSource>([("Order → jersey dari template", LayoutSource.Jersey), ("Hasil Nopung Generator", LayoutSource.Nopung), ("Hasil PowerClip", LayoutSource.PowerClip), ("Objek terpilih di Corel", LayoutSource.Selection)],
            LayoutSource.Jersey, _ => { Stale(); UpdateSource(); }, 262);
        _machine.SelectedIndexChanged += (_, _) => { if (!_loading && Ui.Value<string>(_machine) is { } id) { App.Settings.ActiveMachineId = id; App.SaveSettings(true); Stale(); } };
        _level = Ui.Combo<NestingLevel>([("Per potongan pola", NestingLevel.Piece), ("Per unit (potongan tetap bersama)", NestingLevel.LogicalGroup), ("Per objek (Group dibongkar)", NestingLevel.IndividualObject)], L.Level, v => { App.Settings.Layout.Level = v; Save(); }, 262);
        _strategy = Ui.Combo<PlacementStrategy>([("Otomatis (bandingkan semua)", PlacementStrategy.Auto), ("Bottom-left", PlacementStrategy.BottomLeft), ("Best-fit celah", PlacementStrategy.BestFit), ("Best-area", PlacementStrategy.BestArea)], L.Strategy, v => { App.Settings.Layout.Strategy = v; Save(); }, 262);
        _generate = Ui.Button("1  GENERATE JERSEY", Generate, tip: "Membuat jersey dari order aktif memakai template tiap ukuran");
        var compute = Ui.Button("2  HITUNG LAYOUT", Compute, ButtonKind.Primary, "Belum mengubah dokumen CorelDRAW");
        _apply = Ui.Button("3  TERAPKAN KE COREL", Apply, ButtonKind.Dark);
        var undo = Ui.Button("Batalkan layout terakhir", Rollback, ButtonKind.Danger);
        foreach (var b in new[] { _generate, compute, _apply, undo }) { b.AutoSize = false; b.Size = new(256, 40); b.Margin = new(0, 0, 0, 8); }

        // Rotasi
        var R = L.Rotation; var angles = new List<Control>();
        CheckBox A(string t, bool v, Action<RotationSettings, bool> set) { var c = Ui.Check(t, v, x => { set(App.Settings.Layout.Rotation, x); Save(); }); angles.Add(c); return c; }
        var a90 = A("90°", R.Allow90, (r, v) => r.Allow90 = v); var a180 = A("180°", R.Allow180, (r, v) => r.Allow180 = v); var a270 = A("270°", R.Allow270, (r, v) => r.Allow270 = v);
        var step = Ui.Number((decimal)R.CustomStepDegrees, 0, 90, 70); step.ValueChanged += (_, _) => { App.Settings.Layout.Rotation.CustomStepDegrees = (double)step.Value; Save(); }; angles.Add(step);
        Ui.Tips.SetToolTip(step, "0 = tidak dipakai. Mis. 15 = coba tiap 15°. Makin kecil makin lama.");
        var grain = A("Arah serat: hanya 0°/180°", R.GrainLocked, (r, v) => r.GrainLocked = v);
        var on = Ui.Check("ROTASI AKTIF", R.Enabled, v => { App.Settings.Layout.Rotation.Enabled = v; foreach (var c in angles) c.Enabled = v; Save(); }); on.Font = Theme.Bold;
        foreach (var c in angles) c.Enabled = R.Enabled;

        _copies = Ui.Check("Kerjakan pada salinan objek", L.WorkOnCopies, v => { App.Settings.Layout.WorkOnCopies = v; Save(); });
        var frame = Ui.Check("Gambar bingkai lembar", L.DrawSheetFrame, v => { App.Settings.Layout.DrawSheetFrame = v; if (!_loading) App.SaveSettings(); });
        var top = Ui.Check("Isi mulai dari atas", L.FillFromTop, v => { App.Settings.Layout.FillFromTop = v; Save(); });

        var left = Ui.Stack(
            new Card("Sumber objek", Ui.Stack(_source, _sourceInfo)), new Card("Langkah", Ui.Stack(_generate, compute, _apply, undo)),
            new Card("Mesin", Ui.Stack(Ui.Flow(_machine, Ui.Button("Atur", () => shell.Navigate("machine"))), top, frame, _copies)),
            new Card("Rotasi", Ui.Stack(on, Ui.Flow(a90, a180, a270), Ui.Flow(Ui.Label("Kelipatan lain °"), step), grain)),
            new Card("Nesting", Ui.Stack(Ui.Label("Satuan yang dipindahkan"), _level, Ui.Label("Strategi"), _strategy)));

        _grid.Column("Objek", 200, true); _grid.Column("Ukuran", 125, true); _grid.Column("Layout", 48, true); _grid.Column("Sudut", 45, true);
        _grid.Column("Kunci rotasi", 78, false, new DataGridViewCheckBoxColumn()); _grid.Column("Status", 120, true);
        _grid.CurrentCellDirtyStateChanged += (_, _) => { if (_grid.IsCurrentCellDirty) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        _grid.CellValueChanged += (_, e) =>
        {
            if (_loading || e.RowIndex < 0 || e.ColumnIndex != 4 || _grid.Rows[e.RowIndex].Tag is not NestItem it) return;
            SetLock(it, (bool)_grid.Rows[e.RowIndex].Cells[4].Value!);
            _outdated = LockChanged; UpdateStats();
        };
        _grid.SelectionChanged += (_, _) => { if (!_loading && _grid.Focused && _grid.CurrentRow?.Tag is NestItem it) _canvas.SelectItem(it.Id); };
        _canvas.Format = App.Len; _canvas.IsLocked = i => i.RotationLocked || IsLocked(i) || !App.Settings.Layout.Rotation.Enabled;
        _canvas.Changed += () => { FillGrid(); UpdateStats(); };
        _canvas.SelectedChanged += id => { foreach (DataGridViewRow r in _grid.Rows) if (r.Tag is NestItem it && it.Id == id) { _loading = true; _grid.ClearSelection(); r.Selected = true; _grid.FirstDisplayedScrollingRowIndex = Math.Max(0, r.Index); _loading = false; } };

        var bar = Ui.Flow(Ui.Button("<", () => Go(-1)), _sheet, Ui.Button(">", () => Go(1)), Ui.Button("Pas layar", _canvas.Fit), Ui.Button("Kunci semua", () => LockAll(true)), Ui.Button("Lepas kunci", () => LockAll(false)));
        bar.Controls.Add(Ui.Label("Geser objek dengan mouse · R putar 90° · panah 1 mm · roda zoom", Theme.Muted, Theme.Small));
        _sheet.Margin = new(4, 10, 8, 4);
        var right = Ui.Rows((0, bar), (-64, _canvas), (34, _stats), (-36, new Card("Informasi objek", _grid, true) { Margin = new(0) }));
        Controls.Add(Ui.Split(322, left, right));
        App.Registry.Changed += () => OnUi(() => { Stale(); UpdateSource(); });
        App.ConfigChanged += () => OnUi(() =>
        {
            LoadMachines();
            // Profil mesin diubah: layout di layar memakai ukuran lama.
            var m = App.Machine;
            if (_canvas.Result?.Machine is { } r && (r.WidthMm, r.MaxHeightMm, r.MarginMm, r.GapMm) != (m.WidthMm, m.MaxHeightMm, m.MarginMm, m.GapMm)) Stale();
        });
        LoadMachines(); Stale();
    }

    private LayoutSource Source => Ui.Value<LayoutSource>(_source);
    public override void OnShown() { LoadMachines(); UpdateSource(); }

    private void LoadMachines()
    {
        _loading = true; _machine.Items.Clear();
        foreach (var m in App.Machines) _machine.Items.Add(new Ui.Option<string>(m.Name, m.Id));
        Ui.Select(_machine, App.Machine.Id); _loading = false;
    }

    private void UpdateSource()
    {
        var s = Source; _generate.Enabled = s == LayoutSource.Jersey; _copies.Enabled = s == LayoutSource.Selection;
        int units = App.Units().Count;
        _sourceInfo.Text = s switch
        {
            LayoutSource.Jersey => $"Order {(App.Orders.Mode == InputMode.Excel ? "Excel" : "manual")}: {units} jersey valid\nSudah digenerate: {App.Registry.Items(GeneratedKind.Jersey).Count} potongan",
            LayoutSource.Nopung => $"{App.Registry.Items(GeneratedKind.Nopung).Count} objek siap", LayoutSource.PowerClip => $"{App.Registry.Items(GeneratedKind.Clip).Count} pola siap",
            _ => "Pilih objek di CorelDRAW, lalu klik HITUNG LAYOUT",
        };
    }

    private void Stale() { _job = null; _canvas.Result = null; _grid.Rows.Clear(); _apply.Enabled = false; _sheet.Text = "Layout –"; _stats.Text = "Belum ada layout"; }
    private void Go(int d) { _canvas.Sheet += d; UpdateStats(); }

    private const string LockChanged = "Kunci rotasi berubah. Klik HITUNG LAYOUT untuk memperbarui.";
    private bool IsLocked(NestItem i) => _job != null && _job.ShapeIds[i.Id].Exists(_locked.Contains);
    private void SetLock(NestItem i, bool on) { foreach (int id in _job!.ShapeIds[i.Id]) if (on) _locked.Add(id); else _locked.Remove(id); }

    private void LockAll(bool on)
    {
        if (_job == null) return;
        foreach (var i in _job.Items) SetLock(i, on);
        _outdated = LockChanged; FillGrid(); UpdateStats();
    }

    private async void Generate()
    {
        var units = App.Units();
        if (units.Count == 0) { Ui.Error("Belum ada order yang valid. Isi dulu di Excel / Orders."); return; }
        int bad = App.Orders.Rows.Count(r => r.State == RowState.Error);
        var noSize = units.Count(u => u.SizeId == null);
        if (noSize > 0) { Ui.Error($"{noSize} jersey belum memiliki ukuran."); return; }
        var sizes = string.Join(", ", units.GroupBy(u => u.SizeId!).OrderBy(g => SizeCatalog.OrderOf(g.Key)).Select(g => $"{SizeCatalog.DisplayOf(g.Key)}: {g.Count()}"));
        if (!Ui.Confirm($"Buat {units.Count} jersey di dokumen CorelDRAW?\n\n{sizes}" + (bad > 0 ? $"\n\n{bad} baris bermasalah akan dilewati." : "") + "\n\nHasil generate jersey sebelumnya akan diganti. Template tidak diubah.", GenerateAction)) return;
        var templates = App.Templates.ToList(); var text = App.Settings.JerseyText; bool upper = App.Settings.Generator.UpperCase;
        await Shell.RunCorel("Auto Layout", GenerateAction, (c, p, ct) => { var r = App.Jerseys.Run(c, units, templates, text, upper, p, ct); return new(units.Count, sizes, r); });
        UpdateSource();
    }

    private async void Compute()
    {
        var src = Source; var set = App.Settings.Layout; var machine = App.Machine.Clone();
        if (set.Level == NestingLevel.IndividualObject && src == LayoutSource.Nopung && App.Registry.Items(GeneratedKind.Nopung).Any(g => g.IsGroup)
            && !Ui.Confirm("Nesting per objek akan membongkar Group nama + nomor hasil generate. Lanjutkan?")) return;
        LayoutJob? job = null;
        if (!await Shell.RunCorel("Auto Layout", "Baca kontur", (c, p, ct) => { job = App.Layouts.Collect(c, src, set, p, ct); return new(job.Items.Count, "", Record: false); }, false) || job == null) return;
        var items = job.Items.Select(i => job.ShapeIds[i.Id].Exists(_locked.Contains) ? i with { RotationLocked = true } : i).ToList();
        var res = await Shell.RunBackground("Auto Layout", "Hitung layout", (p, ct) =>
            App.Engine.Nest(items, machine, set, new Relay(p), ct));
        if (res == null) return;
        // Membongkar Group memicu Registry.Changed yang mengosongkan tampilan; biarkan selesai dulu.
        await Task.Yield();
        BeginInvoke(() =>
        {
            _outdated = ""; _job = job; _canvas.Result = res; FillGrid(); UpdateStats();
            if (job.Warnings.Count > 0) Ui.Info(string.Join("\n", job.Warnings.Take(12)), "Catatan kontur");
        });
    }

    private sealed class Relay(IProgress<WorkProgress> p) : IProgress<NestProgress> { public void Report(NestProgress v) => p.Report(new(v.Stage, v.Done, v.Total)); }

    private void FillGrid()
    {
        if (_job == null || _canvas.Result is not { } r) return;
        _loading = true; _grid.Rows.Clear();
        foreach (var p in r.Placements.OrderBy(p => p.Item.Id))
        {
            var b = p.Item.Outline.Bounds;
            int n = _grid.Rows.Add(p.Item.Label, $"{App.Len(b.Width)} × {App.Len(b.Height)}", p.Sheet + 1, Num.Text(p.AngleDegrees) + "°", p.Item.RotationLocked || IsLocked(p.Item), "Terpasang");
            _grid.Rows[n].Tag = p.Item;
        }
        foreach (var u in r.Unplaced)
        {
            var b = u.Item.Outline.Bounds;
            int n = _grid.Rows.Add(u.Item.Label, $"{App.Len(b.Width)} × {App.Len(b.Height)}", "–", "–", u.Item.RotationLocked || IsLocked(u.Item), u.Reason);
            _grid.Rows[n].Tag = u.Item; _grid.Rows[n].Paint(RowState.Error);
        }
        _grid.ClearSelection(); _loading = false;
    }

    private void UpdateStats()
    {
        if (_canvas.Result is not { } r) return;
        _sheet.Text = $"Layout {(r.SheetCount == 0 ? 0 : _canvas.Sheet + 1)} / {r.SheetCount}";
        bool bad = _canvas.HasViolations;
        _apply.Enabled = !bad && _outdated.Length == 0 && r.Placements.Count > 0;
        _stats.ForeColor = bad ? Theme.Bad : Theme.Ink;
        if (r.SheetCount == 0) { _stats.Text = "Tidak ada objek yang muat di mesin ini"; return; }
        var s = r.Stats[_canvas.Sheet];
        _stats.Text = _outdated.Length > 0 ? _outdated : bad ? "Ada tabrakan atau jarak kurang dari gap (merah). Geser objek dahulu sebelum diterapkan."
            : $"Pemakaian {s.UtilizationPercent:0.0}%  ·  tinggi terpakai {App.Len(s.UsedHeightMm)}  ·  objek {s.UsedAreaMm2 / 1e6:0.00} m²  ·  sisa lembar {s.FreeAreaMm2 / 1e6:0.00} m²  ·  total {r.UtilizationPercent:0.0}%"
              + (r.Unplaced.Count > 0 ? $"  ·  {r.Unplaced.Count} TIDAK MUAT" : "");
    }

    private async void Apply()
    {
        if (_job is not { } job || _canvas.Result is not { } res) return;
        if (!Ui.Confirm($"Pindahkan {res.Placements.Count} objek ke {res.SheetCount} layout di CorelDRAW?" + (res.Unplaced.Count > 0 ? $"\n\n{res.Unplaced.Count} objek tidak muat dan tidak akan dipindahkan." : "") + "\n\nPosisi lama bisa dikembalikan dengan Batalkan layout terakhir.", ApplyAction)) return;
        var set = App.Settings.Layout;
        if (await Shell.RunCorel("Auto Layout", ApplyAction, (c, p, ct) => { var r = App.Layouts.Apply(c, job, res, set, p, ct); return new(res.Placements.Count, $"{res.SheetCount} layout, pemakaian {res.UtilizationPercent:0.0}%", r); }))
        { _outdated = "Layout sudah diterapkan ke CorelDRAW. Klik HITUNG LAYOUT bila ingin menyusun ulang."; UpdateStats(); }
    }

    private async void Rollback()
    {
        if (!App.Layouts.CanRollback) { Ui.Info("Belum ada layout yang diterapkan pada sesi ini."); return; }
        if (!Ui.Confirm("Kembalikan objek ke posisi sebelum layout terakhir?")) return;
        await Shell.RunCorel("Auto Layout", "Batalkan layout", (c, _, _) => { int n = App.Layouts.Rollback(c); var r = new OperationReport(); r.Successes.Add($"{n} objek dikembalikan"); return new(n, "", r); });
        Stale();
    }
}
