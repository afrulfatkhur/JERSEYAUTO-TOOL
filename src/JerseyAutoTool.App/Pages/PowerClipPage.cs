using JerseyAutoTool.App.Canvases;

namespace JerseyAutoTool.App.Pages;

internal sealed class PowerClipPage : PageBase
{
    public const string ApplyAction = "Terapkan PowerClip";
    public override string Title => "Auto PowerClip";
    public override string Subtitle => "Artwork masuk ke kontur pola asli. Pola dan artwork sumber tidak diubah.";

    private readonly DataGridView _grid = Ui.Grid(false);
    private readonly TextBox _issues = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, BackColor = Theme.Surface, Font = Theme.Body };
    private readonly ClipCanvas _canvas = new();
    private readonly ComboBox _presets = Ui.Combo(170);
    private readonly LengthBox _dx, _dy;
    private readonly List<ClipMapping> _maps = [];
    private HashSet<string> _failed = [];
    private bool _loading;

    public PowerClipPage(IShell shell) : base(shell)
    {
        _grid.Column("Aktif", 34, false, new DataGridViewCheckBoxColumn());
        _grid.Column("Bagian", 72, false, Combo(PieceRoles.All.Select(PieceRoles.Display)));
        _grid.Column("Ukuran", 56, false, Combo(SizeCatalog.All.Select(s => s.Display).Prepend("–")));
        _grid.Column("Pola", 110, true); _grid.Column("Artwork", 110, true);
        _grid.Column("Fit", 74, false, Combo(Policies.Select(p => p.Text)));
        _grid.Column("Cermin", 42, false, new DataGridViewCheckBoxColumn());
        _grid.Column("Putar °", 42); _grid.Column("Geser X mm", 52); _grid.Column("Geser Y mm", 52); _grid.Column("Skala %", 46);
        _grid.CurrentCellDirtyStateChanged += (_, _) => { if (_grid.IsCurrentCellDirty && _grid.CurrentCell is DataGridViewCheckBoxCell or DataGridViewComboBoxCell) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        _grid.CellValueChanged += Edit;

        _dx = new(App.Settings.PowerClipOffsetX); _dy = new(App.Settings.PowerClipOffsetY);
        void SaveOffset() { App.Settings.PowerClipOffsetX = _dx.Mm; App.Settings.PowerClipOffsetY = _dy.Mm; App.SaveSettings(); }
        _dx.ValueChanged += SaveOffset; _dy.ValueChanged += SaveOffset;

        var top = Ui.Flow(
            Ui.Button("1  DETEKSI DARI SELEKSI", Detect, ButtonKind.Primary, "Pilih pola dan artwork di CorelDRAW lebih dahulu"),
            Ui.Button("Tambah manual", () => { _maps.Add(new ClipMapping { Enabled = false }); Fill(_maps.Count - 1); }),
            Ui.Button("Pola ← seleksi", () => Pick(true), tip: "Memakai satu objek yang sedang dipilih di CorelDRAW sebagai pola baris ini"),
            Ui.Button("Artwork ← seleksi", () => Pick(false), tip: "Boleh beberapa objek; akan digabung pada salinannya"),
            Ui.Button("Hapus baris", Remove), Ui.Label("Preset"), _presets, Ui.Button("Muat", LoadPreset), Ui.Button("Simpan", SavePreset), Ui.Button("Hapus", DeletePreset));
        var act = Ui.Flow(
            Ui.Button("2  PRATINJAU", Preview, tip: "Menampilkan hasil fit baris terpilih tanpa mengubah dokumen"),
            Ui.Button("3  TERAPKAN POWERCLIP", () => Apply(false), ButtonKind.Dark), Ui.Button("Ulangi yang gagal", () => Apply(true)),
            Ui.Button("Rollback", Rollback, ButtonKind.Danger, "Menghapus hasil PowerClip buatan aplikasi"), Ui.Button("Pulihkan artwork", Restore),
            Ui.Button("Jadikan template jersey", MakeTemplate, tip: "Hasil PowerClip yang berlabel ukuran langsung dipakai Auto Layout"),
            Ui.Label("Geser hasil X"), _dx, Ui.Label("Y"), _dy);
        Ui.Tips.SetToolTip(_dx, "0 = hasil tepat di atas pola asli");
        var bottom = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Margin = new(0) };
        bottom.ColumnStyles.Add(new(SizeType.Percent, 60)); bottom.ColumnStyles.Add(new(SizeType.Percent, 40)); bottom.RowStyles.Add(new(SizeType.Percent, 100));
        bottom.Controls.Add(new Card("Pratinjau", _canvas, true) { Margin = new(0, 0, 12, 0) }, 0, 0); bottom.Controls.Add(new Card("Perlu diperiksa", _issues, true) { Margin = new(0) }, 1, 0);
        Controls.Add(Ui.Rows((0, top), (-48, new Card("Pemetaan artwork → pola", _grid, true)), (0, act), (-52, bottom)));
        _issues.Text = "Pilih semua pola dan artwork di CorelDRAW, lalu klik DETEKSI.\r\n\r\nNama yang dikenali: DEPAN/FRONT, BELAKANG/BACK, LENGAN/SLEEVE + KIRI/KANAN, KERAH/COLLAR. Artwork ditandai kata ARTWORK, DESAIN atau MOTIF, atau berupa gambar.\r\n\r\nSatu artwork LENGAN dipakai untuk kedua lengan tanpa dicerminkan; centang Cermin bila memang diperlukan.";
        App.ConfigChanged += () => OnUi(() => { Units(); Presets(); });
        Units(); Presets();
    }

    private static readonly (string Text, FitPolicy Value)[] Policies = [("Cover (penuhi)", FitPolicy.Cover), ("Contain (utuh)", FitPolicy.Contain), ("Fit lebar", FitPolicy.FitWidth), ("Fit tinggi", FitPolicy.FitHeight), ("Manual", FitPolicy.Manual)];
    private static DataGridViewComboBoxColumn Combo(IEnumerable<string> items) { var c = new DataGridViewComboBoxColumn { FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox }; c.Items.AddRange(items.ToArray<object>()); return c; }
    private void Units() { _dx.Unit = _dy.Unit = App.Machine.Unit; }
    private void Presets() { _presets.Items.Clear(); foreach (var p in App.Store.LoadPresets()) _presets.Items.Add(p.Name); if (_presets.Items.Count > 0) _presets.SelectedIndex = 0; }

    private void Fill(int select = -1)
    {
        _loading = true; _grid.Rows.Clear();
        foreach (var m in _maps)
        {
            int i = _grid.Rows.Add(m.Enabled, PieceRoles.Display(m.Role), m.SizeId == null ? "–" : SizeCatalog.DisplayOf(m.SizeId), m.PatternId == 0 ? "(belum dipilih)" : Show(m.PatternName, m.PatternId),
                m.ArtworkIds.Count == 0 ? "(belum dipilih)" : string.Join(" + ", m.ArtworkIds.Zip(m.ArtworkNames, (id, n) => Show(n, id))),
                Policies.First(p => p.Value == m.Policy).Text, m.Mirror, Num.Text(m.RotationDegrees), Num.Text(m.OffsetX), Num.Text(m.OffsetY), Num.Text(m.Scale * 100));
            if (m.PatternId == 0 || m.ArtworkIds.Count == 0) _grid.Rows[i].Paint(RowState.Warning);
        }
        _grid.ClearSelection(); _loading = false;
        if (select >= 0 && select < _grid.Rows.Count) _grid.CurrentCell = _grid.Rows[select].Cells[1];
    }
    private static string Show(string name, int id) => name.Length > 0 ? name : $"Objek #{id}";

    private void Edit(object? s, DataGridViewCellEventArgs e)
    {
        if (_loading || e.RowIndex < 0 || e.RowIndex >= _maps.Count) return;
        var m = _maps[e.RowIndex]; var v = _grid[e.ColumnIndex, e.RowIndex].Value; bool ok = true; double n = 0;
        if (e.ColumnIndex >= 7) ok = Num.TryParse(v?.ToString(), out n);
        switch (e.ColumnIndex)
        {
            case 0: m.Enabled = v is true; break;
            case 1: m.Role = PieceRoles.All.First(r => PieceRoles.Display(r) == (string)v!); break;
            case 2: m.SizeId = SizeCatalog.All.FirstOrDefault(x => x.Display == (string)v!)?.Id; break;
            case 5: m.Policy = Policies.First(p => p.Text == (string)v!).Value; break;
            case 6: m.Mirror = v is true; break;
            case 7 when ok: m.RotationDegrees = n; break;
            case 8 when ok: m.OffsetX = n; break;
            case 9 when ok: m.OffsetY = n; break;
            case 10 when ok && n > 0: m.Scale = n / 100; break;
            case >= 7:
                Ui.Error("Isi dengan angka yang valid.");
                BeginInvoke(() => Fill(e.RowIndex));
                break;
        }
    }

    private int Current => _grid.CurrentRow?.Index ?? -1;
    private void Remove() { int i = Current; if (i < 0) return; _maps.RemoveAt(i); Fill(Math.Min(i, _maps.Count - 1)); }

    private async void Detect()
    {
        if (_maps.Count > 0 && !Ui.Confirm("Ganti pemetaan saat ini dengan hasil deteksi baru?")) return;
        DetectionResult? d = null; var sa = App.Settings.SizeAliases; var ra = App.Settings.RoleAliases;
        await Shell.RunCorel("PowerClip", "Deteksi pola", (c, _, _) =>
        {
            var sel = c.ReadSelection();
            if (sel.Count == 0) throw new CorelException("Tidak ada objek terpilih. Pilih semua pola dan artwork di CorelDRAW lebih dahulu.");
            d = PatternDetector.Detect(sel.Where(x => !JatNames.IsGenerated(x.Name)).ToList(), sa, ra);
            return new(d.Patterns.Count, "", Record: false);
        }, false);
        if (d == null) return;
        _maps.Clear(); _maps.AddRange(d.Mappings);
        // Pola yang meragukan tetap ditampilkan (nonaktif) supaya pengguna tinggal menentukan bagiannya.
        foreach (var p in d.Patterns.Where(p => p.Role == null))
            _maps.Add(new() { Enabled = false, Role = p.Likely.FirstOrDefault(), SizeId = p.SizeId, PatternId = p.Shape.Id, PatternName = p.Shape.Name });
        Fill();
        _issues.Text = $"{d.Patterns.Count} pola dan {d.Artworks.Count} artwork terbaca. {_maps.Count(m => m.Enabled)} pasangan siap.\r\n\r\n" + (d.Issues.Count == 0 ? "Tidak ada yang meragukan." : string.Join("\r\n", d.Issues.Select(x => "• " + x)));
    }

    private async void Pick(bool pattern)
    {
        int i = Current; if (i < 0) { Ui.Error("Pilih satu baris pemetaan dahulu, atau klik Tambah manual."); return; }
        List<ShapeInfo> sel = [];
        if (!await Shell.RunCorel("PowerClip", "Baca seleksi", (c, _, _) => { sel = c.ReadSelection().ToList(); return new(sel.Count, "", Record: false); }, false)) return;
        if (sel.Count == 0 || pattern && sel.Count != 1) { Ui.Error(pattern ? "Pilih tepat satu objek pola di CorelDRAW." : "Pilih artwork di CorelDRAW."); return; }
        var m = _maps[i];
        if (pattern)
        {
            if (PowerClipService.FindContainer(sel[0]) == null) { Ui.Error("Objek itu tidak memiliki kontur tertutup, sehingga tidak bisa menjadi wadah PowerClip."); return; }
            m.PatternId = sel[0].Id; m.PatternName = sel[0].Name;
        }
        else { m.ArtworkIds = sel.Select(s => s.Id).ToList(); m.ArtworkNames = sel.Select(s => s.Name).ToList(); }
        m.Enabled = m.PatternId != 0 && m.ArtworkIds.Count > 0;
        Fill(i);
    }

    private async void Preview()
    {
        int i = Current; if (i < 0) { Ui.Error("Pilih satu baris pemetaan dahulu."); return; }
        var m = _maps[i].Clone(); Outline? o = null; Box art = default;
        await Shell.RunCorel("PowerClip", "Pratinjau", (c, _, _) =>
        {
            m.Enabled = true; var err = PowerClipService.Validate(c, [m]); if (err.Count > 0) throw new CorelException(string.Join("\n", err));
            var box = PowerClipService.FindContainer(c.Read(m.PatternId)!)!; o = c.ReadOutline(box.Id);
            var a = Box.Of(m.ArtworkIds.Select(id => c.Peek(id)!.Bounds)); if (m.RotationDegrees != 0) a = Outline.FromBox(a).Rotate(m.RotationDegrees, a.Center).Bounds;
            var f = PowerClipService.Fit(a.Width, a.Height, box.Bounds, m);
            art = new(f.Center.X - f.Width / 2, f.Center.Y - f.Height / 2, f.Center.X + f.Width / 2, f.Center.Y + f.Height / 2);
            return new(1, "", Record: false);
        }, false);
        if (o != null) _canvas.Show(o, art, $"{PowerClipService.Name(m)} · artwork {App.Len(art.Width)} × {App.Len(art.Height)}{(m.Mirror ? " · dicerminkan" : "")}");
    }

    private async void Apply(bool onlyFailed)
    {
        _grid.EndEdit();
        var run = _maps.Where(m => m.Enabled && (!onlyFailed || _failed.Contains(PowerClipService.Name(m)))).Select(m => m.Clone()).ToList();
        if (run.Count == 0) { Ui.Error(onlyFailed ? "Tidak ada pola yang gagal untuk diulang." : "Belum ada pemetaan aktif."); return; }
        int mirror = run.Count(m => m.Mirror);
        if (!Ui.Confirm($"Buat PowerClip untuk {run.Count} pola?" + (mirror > 0 ? $"\n{mirror} artwork akan dicerminkan sesuai centang Anda." : "") + "\n\nPola dan artwork asli tidak diubah. Hasil lama untuk pola yang sama akan diganti.", ApplyAction)) return;
        double dx = _dx.Mm, dy = _dy.Mm; OperationReport? rep = null;
        await Shell.RunCorel("PowerClip", ApplyAction, (c, p, ct) => { rep = App.Clips.Apply(c, run, dx, dy, p, ct); return new(rep.Successes.Count, $"{rep.Successes.Count} berhasil, {rep.Failures.Count} gagal", rep); });
        if (rep != null) { _failed = rep.Failures.Select(f => f.Split(':')[0]).ToHashSet(); _issues.Text = rep.ToString(); }
    }

    private async void Rollback()
    {
        if (App.Clips.LastOutputs.Count == 0) { Ui.Info("Belum ada hasil PowerClip pada sesi ini."); return; }
        if (!Ui.Confirm($"Hapus {App.Clips.LastOutputs.Count} hasil PowerClip? Pola dan artwork asli tetap ada." + (App.Templates.Any(t => t.Pieces.Any(p => p.Members.Any(m => App.Clips.LastOutputs.Any(o => o.OutputId == m.ShapeId)))) ? "\n\nPERHATIAN: sebagian hasil ini dipakai sebagai template jersey. Template harus diset ulang setelahnya." : ""))) return;
        await Shell.RunCorel("PowerClip", "Rollback PowerClip", (c, _, _) => { int n = App.Clips.Rollback(c); var r = new OperationReport(); r.Successes.Add($"{n} hasil PowerClip dihapus"); return new(n, "", r); });
    }
    private async void Restore() => await Shell.RunCorel("PowerClip", "Pulihkan artwork", (c, _, _) => { var r = App.Clips.RestoreArtwork(c); return new(r.Successes.Count, "", r); });

    private async void MakeTemplate()
    {
        var ids = App.Registry.Items(GeneratedKind.Clip).SelectMany(i => i.Ids).ToList();
        if (ids.Count == 0) { Ui.Error("Terapkan PowerClip terlebih dahulu."); return; }
        TemplateScan? scan = null; var al = App.Settings.SizeAliases; var doc = App.Corel.Status.DocumentName;
        await Shell.RunCorel("PowerClip", "Jadikan template", (c, _, _) => { scan = TemplateScanner.Scan(ids.Select(c.Read).OfType<ShapeInfo>().ToList(), "", doc, al); return new(scan.Templates.Count, "", Record: false); }, false);
        if (scan != null) TemplatesPage.Accept(App, scan);
    }

    private void SavePreset()
    {
        if (_maps.Count == 0) { Ui.Error("Belum ada pemetaan untuk disimpan."); return; }
        if (Ui.Prompt("Simpan preset", "Nama preset. Objek dicocokkan kembali berdasarkan namanya di CorelDRAW.", _presets.Text) is not { Length: > 0 } n) return;
        Try(() => { App.Store.SavePreset(new() { Name = n.Trim(), Mappings = _maps }); Presets(); _presets.SelectedItem = n.Trim(); });
    }
    private void DeletePreset() { if (_presets.Text.Length > 0 && Ui.Confirm($"Hapus preset \"{_presets.Text}\"?")) { App.Store.DeletePreset(_presets.Text); Presets(); } }
    private async void LoadPreset()
    {
        var p = App.Store.LoadPresets().FirstOrDefault(x => x.Name == _presets.Text); if (p == null) return;
        (List<ClipMapping> Maps, List<string> Issues)? r = null;
        await Shell.RunCorel("PowerClip", "Muat preset", (c, _, _) => { r = PowerClipService.ApplyPreset(p, c.ReadPage(true)); return new(p.Mappings.Count, "", Record: false); }, false);
        if (r is not { } x) return;
        _maps.Clear(); _maps.AddRange(x.Maps); Fill();
        _issues.Text = x.Issues.Count == 0 ? $"Preset {p.Name}: semua objek ditemukan." : string.Join("\r\n", x.Issues.Select(i => "• " + i));
    }
}
