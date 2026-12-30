namespace JerseyAutoTool.App.Pages;

internal sealed class TemplatesPage : PageBase
{
    public override string Title => "Template Manager";
    public override string Subtitle => "Setiap ukuran memakai template CorelDRAW sendiri";
    private readonly DataGridView _grid = Ui.Grid(), _rules = Ui.Grid(false);
    private readonly TextBox _design = Ui.Text("", 130);
    private bool _loading;
    private static readonly (string T, FitMode V)[] Fits = [("Lebar + tinggi", FitMode.MaxWidthHeight), ("Lebar maks", FitMode.MaxWidth), ("Tinggi maks", FitMode.MaxHeight), ("Tanpa batas", FitMode.None)];

    public TemplatesPage(IShell shell) : base(shell)
    {
        _grid.Column("Desain", 70); _grid.Column("Ukuran", 60); _grid.Column("Sumber", 110); _grid.Column("Potongan", 50); _grid.Column("Label teks", 90); _grid.Column("Ukuran potongan pertama", 100); _grid.Column("Dokumen", 110);
        var size = Ui.Combo<string>(SizeCatalog.All.Select(s => (s.Display, s.Id)), "XL", null, 90); var from = Ui.Combo<string>(SizeCatalog.All.Select(s => (s.Display, s.Id)), "L", null, 90);
        var x = Ui.Number(100, 10, 400, 72, 2); var y = Ui.Number(100, 10, 400, 72, 2);
        var top = Ui.Flow(Ui.Label("Desain (kosong = semua)"), _design, Ui.Button("SET TEMPLATE DARI SELEKSI", Set, ButtonKind.Primary), Ui.Button("Periksa di dokumen", Check), Ui.Button("Hapus terpilih", Delete, ButtonKind.Danger));
        var scale = Ui.Flow(Ui.Label("Ukuran"), size, Ui.Label("memakai template"), from, Ui.Label("lebar %"), x, Ui.Label("tinggi %"), y, Ui.Button("Simpan aturan skala", () => Scale(Ui.Value<string>(size)!, Ui.Value<string>(from)!, (double)x.Value / 100, (double)y.Value / 100)));

        _rules.Column("Label", 50, true); _rules.Column("Arti", 90, true); _rules.Column("Ganti", 36, false, new DataGridViewCheckBoxColumn());
        var fit = new DataGridViewComboBoxColumn { FlatStyle = FlatStyle.Flat }; fit.Items.AddRange(Fits.Select(f => f.T).ToArray<object>()); _rules.Column("Batas", 80, false, fit);
        _rules.Column("Lebar maks (mm)", 70); _rules.Column("Tinggi maks (mm)", 70);
        _rules.CurrentCellDirtyStateChanged += (_, _) => { if (_rules.IsCurrentCellDirty && _rules.CurrentCell is DataGridViewCheckBoxCell or DataGridViewComboBoxCell) _rules.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        _rules.CellValueChanged += EditRule;
        Controls.Add(Ui.Rows((0, top), (0, Ui.Note("Pilih semua potongan pola semua ukuran di CorelDRAW. Setiap potongan memuat teks ukuran (M, XL, S Anak …) dan bila perlu label NAMAD, NAMAB, 00D, 00B.")),
            (-62, new Card("Template tersimpan", _grid, true)), (0, new Card("Aturan skala (opsional, harus Anda setujui sendiri)", scale)), (-38, new Card("Label nama dan nomor pada jersey (0 = tidak dibatasi)", _rules, true) { Margin = new(0) })));
        App.ConfigChanged += () => OnUi(OnShown);
    }

    public override void OnShown()
    {
        _loading = true; _grid.Rows.Clear(); _rules.Rows.Clear();
        foreach (var t in App.Templates.OrderBy(t => t.Design).ThenBy(t => SizeCatalog.OrderOf(t.SizeId)))
        {
            var p = t.Pieces.FirstOrDefault();
            int i = _grid.Rows.Add(t.Design.Length == 0 ? "(semua)" : t.Design, SizeCatalog.DisplayOf(t.SizeId), t.ScaleFromSizeId == null ? "Template sendiri" : $"Skala dari {SizeCatalog.DisplayOf(t.ScaleFromSizeId)} ({t.ScaleX:P1} × {t.ScaleY:P1})",
                t.Pieces.Count == 0 ? "–" : t.Pieces.Count, string.Join(" ", t.Pieces.SelectMany(x => x.Members).SelectMany(m => m.Labels).Select(l => l.Role).Distinct()), p == null ? "–" : $"{App.Len(p.WidthMm)} × {App.Len(p.HeightMm)}", t.Document);
            _grid.Rows[i].Tag = t;
        }
        var missing = SizeCatalog.All.Where(s => App.Templates.All(t => t.SizeId != s.Id)).ToList();
        foreach (var s in missing) _grid.Rows[_grid.Rows.Add("–", s.Display, "Belum ada template", "–", "", "–", "")].DefaultCellStyle.ForeColor = Theme.Muted;
        foreach (var r in TemplateScanner.LabelRoles)
        {
            var v = App.Settings.JerseyText.Rules.TryGetValue(r, out var q) ? q : App.Settings.JerseyText.Rules[r] = new();
            _rules.Rows[_rules.Rows.Add(r, r switch { "NAMAD" => "Nama depan", "NAMAB" => "Nama belakang", "00D" => "Nomor depan", _ => "Nomor belakang" }, v.Enabled, Fits.First(f => f.V == v.Fit).T, Num.Text(v.MaxWidthMm), Num.Text(v.MaxHeightMm))].Tag = v;
        }
        _grid.ClearSelection(); _rules.ClearSelection(); _loading = false;
    }

    private void EditRule(object? s, DataGridViewCellEventArgs e)
    {
        if (_loading || e.RowIndex < 0 || _rules.Rows[e.RowIndex].Tag is not LabelRule r) return;
        var v = _rules[e.ColumnIndex, e.RowIndex].Value;
        if (e.ColumnIndex >= 4 && (!Num.TryParse(v?.ToString(), out var n) || n < 0)) { Ui.Error("Isi angka 0 atau lebih."); BeginInvoke(OnShown); return; }
        switch (e.ColumnIndex) { case 2: r.Enabled = v is true; break; case 3: r.Fit = Fits.First(f => f.T == (string)v!).V; break; case 4: Num.TryParse(v?.ToString(), out var w); r.MaxWidthMm = w; break; case 5: Num.TryParse(v?.ToString(), out var h); r.MaxHeightMm = h; break; }
        App.SaveSettings();
    }

    private async void Set()
    {
        TemplateScan? scan = null; var design = _design.Text.Trim(); var al = App.Settings.SizeAliases; var doc = App.Corel.Status.DocumentName;
        await Shell.RunCorel("Template", "Set template", (c, _, _) =>
        {
            // Artwork dan hasil generate yang ikut terpilih bukan template.
            var sel = c.ReadSelection().Where(x => !JatNames.IsGenerated(x.Name) || x.Name.StartsWith(JatNames.Prefix + "CLIP")).ToList();
            if (sel.Count == 0) throw new CorelException("Tidak ada objek terpilih. Di CorelDRAW tekan Ctrl+A atau pilih semua potongan pola.");
            scan = TemplateScanner.Scan(sel, design, doc, al); return new(scan.Templates.Count, "", Record: false);
        }, false);
        if (scan != null) Accept(App, scan);
    }

    /// <summary>Menyimpan hasil pembacaan template bila tidak ada masalah.</summary>
    internal static void Accept(AppServices app, TemplateScan scan)
    {
        if (scan.Problems.Count > 0) { Ui.Error("Template tidak disimpan:\n\n" + string.Join("\n", scan.Problems.Take(12).Select(p => "• " + p)) + "\n\nTemplate sebelumnya tidak diubah."); return; }
        var list = string.Join("\n", scan.Templates.Select(t => $"• {SizeCatalog.DisplayOf(t.SizeId)}: {t.Pieces.Count} potongan"));
        if (!Ui.Confirm($"Simpan template untuk {scan.Templates.Count} ukuran?\n\n{list}" + (scan.Warnings.Count > 0 ? "\n\n" + string.Join("\n", scan.Warnings) : ""), "Set template")) return;
        foreach (var t in scan.Templates) { app.Templates.RemoveAll(o => o.SizeId == t.SizeId && o.Design.Equals(t.Design, StringComparison.OrdinalIgnoreCase)); app.Templates.Add(t); }
        app.SaveTemplates();
    }

    private void Scale(string size, string from, double x, double y)
    {
        if (size == from) { Ui.Error("Ukuran tujuan dan sumber harus berbeda."); return; }
        var d = _design.Text.Trim();
        if (TemplateResolver.Resolve(App.Templates, from, d) is null || App.Templates.Any(t => t.SizeId == from && t.ScaleFromSizeId != null)) { Ui.Error($"Ukuran {SizeCatalog.DisplayOf(from)} belum memiliki template sendiri."); return; }
        var old = App.Templates.FirstOrDefault(t => t.SizeId == size && t.Design.Equals(d, StringComparison.OrdinalIgnoreCase));
        if (!Ui.Confirm($"{SizeCatalog.DisplayOf(size)} akan dibuat dari template {SizeCatalog.DisplayOf(from)} dengan lebar {x:P2} dan tinggi {y:P2}." + (old is { ScaleFromSizeId: null } ? "\n\nTemplate khusus ukuran ini akan diganti." : "") + "\n\nPastikan persentasenya sesuai standar pola Anda.")) return;
        if (old != null) App.Templates.Remove(old);
        App.Templates.Add(new() { SizeId = size, Design = d, ScaleFromSizeId = from, ScaleX = x, ScaleY = y }); App.SaveTemplates();
    }

    private void Delete()
    {
        var p = _grid.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Tag).OfType<SizeTemplate>().ToList();
        if (p.Count == 0 || !Ui.Confirm($"Hapus {p.Count} catatan template? Objek di CorelDRAW tidak dihapus.")) return;
        App.Templates.RemoveAll(p.Contains); App.SaveTemplates();
    }

    private async void Check()
    {
        var all = App.Templates.ToList(); if (all.Count == 0) { Ui.Error("Belum ada template."); return; }
        await Shell.RunCorel("Template", "Periksa template", (c, _, _) =>
        {
            var r = new OperationReport();
            foreach (var t in all)
            {
                var err = TemplateResolver.Validate(all, [new(1, "", "", t.SizeId, t.Design, "", 0)], c);
                if (err.Count == 0) r.Successes.Add(SizeCatalog.DisplayOf(t.SizeId) + (t.Design.Length > 0 ? " " + t.Design : "")); else r.Failures.AddRange(err);
            }
            return new(all.Count, "", r, false);
        });
    }
}

internal sealed class SizesPage : PageBase
{
    public override string Title => "Size Manager";
    public override string Subtitle => "15 ukuran tetap. Ukuran anak dan dewasa tidak pernah disatukan.";
    private readonly DataGridView _sizes = Ui.Grid(), _alias = Ui.Grid(), _roles = Ui.Grid();

    public SizesPage(IShell shell) : base(shell)
    {
        _sizes.Column("No", 30); _sizes.Column("Ukuran", 80); _sizes.Column("Kategori", 80); _sizes.Column("Template", 140); _sizes.Column("Di order aktif", 70);
        _alias.Column("Tulisan di order", 120); _alias.Column("Dibaca sebagai", 100); _roles.Column("Kata di CorelDRAW", 120); _roles.Column("Potongan", 100);
        var text = Ui.Text("", 120); var to = Ui.Combo<string>(SizeCatalog.All.Select(s => (s.Display, s.Id)), "M", null, 96);
        var word = Ui.Text("", 120); var role = Ui.Combo<string>([("Depan", "FRONT"), ("Belakang", "BACK"), ("Lengan (tanpa sisi)", "SLEEVE"), ("Lengan kiri", "LEFT_SLEEVE"), ("Lengan kanan", "RIGHT_SLEEVE"), ("Kerah", "COLLAR"), ("Kiri", "LEFT"), ("Kanan", "RIGHT")], "FRONT", null, 140);
        var a = Ui.Rows((0, Ui.Flow(text, Ui.Label("→"), to, Ui.Button("Tambah", () => AddAlias(text, Ui.Value<string>(to)!)), Ui.Button("Hapus", () => Remove(_alias, App.Settings.SizeAliases)))), (-100, _alias));
        var r = Ui.Rows((0, Ui.Flow(word, Ui.Label("→"), role, Ui.Button("Tambah", () => AddRole(word, Ui.Value<string>(role)!)), Ui.Button("Hapus", () => Remove(_roles, App.Settings.RoleAliases)))), (-100, _roles));
        var right = Ui.Rows((-50, new Card("Alias ukuran, mis. XXL Anak → XL Anak", a, true)), (-50, new Card("Kata tambahan untuk deteksi pola, mis. MUKA → Depan", r, true) { Margin = new(0) }));
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 }; t.ColumnStyles.Add(new(SizeType.Percent, 48)); t.ColumnStyles.Add(new(SizeType.Percent, 52)); t.RowStyles.Add(new(SizeType.Percent, 100));
        t.Controls.Add(new Card("Katalog ukuran", _sizes, true) { Margin = new(0, 0, 12, 0) }, 0, 0); right.Margin = new(0); t.Controls.Add(right, 1, 0); Controls.Add(t);
        App.ConfigChanged += () => OnUi(OnShown);
    }

    public override void OnShown()
    {
        _sizes.Rows.Clear(); _alias.Rows.Clear(); _roles.Rows.Clear(); var u = App.Units();
        foreach (var s in SizeCatalog.All)
        {
            var t = App.Templates.Where(x => x.SizeId == s.Id).ToList();
            _sizes.Rows.Add(s.Order + 1, s.Display, s.IsChild ? "Anak" : "Dewasa", t.Count == 0 ? "Belum ada" : string.Join(", ", t.Select(x => (x.Design.Length == 0 ? "Umum" : x.Design) + (x.ScaleFromSizeId != null ? $" (skala {SizeCatalog.DisplayOf(x.ScaleFromSizeId)})" : ""))), u.Count(x => x.SizeId == s.Id) is var n && n > 0 ? n : "–");
        }
        foreach (var (k, v) in App.Settings.SizeAliases) _alias.Rows.Add(k, SizeCatalog.DisplayOf(v));
        foreach (var (k, v) in App.Settings.RoleAliases) _roles.Rows.Add(k, v);
        foreach (var g in new[] { _sizes, _alias, _roles }) g.ClearSelection();
    }

    private void AddAlias(TextBox t, string to)
    {
        var k = SizeCatalog.NormalizeText(t.Text); if (k.Length == 0) return;
        if (SizeCatalog.Parse(k) is { } known) { Ui.Error($"\"{t.Text}\" sudah merupakan ukuran {known.Display} dan tidak boleh dialihkan."); return; }
        App.Settings.SizeAliases[k] = to; t.Clear(); App.SaveSettings(true); App.ValidateOrders();
    }
    private void AddRole(TextBox t, string to) { var k = t.Text.Trim().ToUpperInvariant(); if (k.Length == 0 || k.Contains(' ')) { Ui.Error("Isi satu kata tanpa spasi."); return; } App.Settings.RoleAliases[k] = to; t.Clear(); App.SaveSettings(true); }
    private void Remove(DataGridView g, Dictionary<string, string> d) { foreach (DataGridViewRow r in g.SelectedRows) d.Remove((string)r.Cells[0].Value!); App.SaveSettings(true); App.ValidateOrders(); }
}

internal sealed class MachinePage : PageBase
{
    public override string Title => "Machine Settings";
    public override string Subtitle => "Profil mesin, margin, gap, dan cadangan konfigurasi";
    private readonly ListBox _list = new() { Dock = DockStyle.Fill, Font = Theme.Bold, BorderStyle = BorderStyle.None, BackColor = Theme.Surface, ItemHeight = 28, DrawMode = DrawMode.OwnerDrawFixed };
    private readonly TextBox _name = Ui.Text("", 240); private readonly LengthBox _w = new(), _h = new(), _m = new(), _g = new();
    private readonly ComboBox _unit; private MachineProfile _edit = new(); private bool _loading;

    public MachinePage(IShell shell) : base(shell)
    {
        _unit = Ui.Combo<LengthUnit>([("Sentimeter (cm)", LengthUnit.Centimeter), ("Milimeter (mm)", LengthUnit.Millimeter)], LengthUnit.Centimeter, u => { foreach (var b in new[] { _w, _h, _m, _g }) b.Unit = u; });
        _list.DrawItem += (_, e) =>
        {
            if (e.Index < 0) return; var m = (MachineProfile)_list.Items[e.Index]; bool sel = (e.State & DrawItemState.Selected) != 0;
            using var b = new SolidBrush(sel ? Theme.Accent : Theme.Surface); e.Graphics.FillRectangle(b, e.Bounds);
            TextRenderer.DrawText(e.Graphics, m.Name + (m.Id == App.Machine.Id ? "   ● AKTIF" : ""), Theme.Bold, e.Bounds, Theme.Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        };
        _list.SelectedIndexChanged += (_, _) => { if (!_loading && _list.SelectedItem is MachineProfile m) Load2(m.Clone()); };
        var form = Ui.Fields(("Nama profil", _name), ("Satuan", _unit), ("Lebar mesin", _w), ("Tinggi maks", _h), ("Margin tepi", _m), ("Gap objek", _g));
        var left = Ui.Rows((-100, new Card("Profil mesin", _list, true)), (0, Ui.Flow(Ui.Button("Profil baru", () => Load2(new() { Name = "Mesin baru" })), Ui.Button("Hapus", Delete, ButtonKind.Danger))));
        var right = Ui.Stack(new Card("Pengaturan profil", Ui.Stack(form, Ui.Flow(Ui.Button("SIMPAN", () => Save(false), ButtonKind.Primary), Ui.Button("Simpan dan jadikan aktif", () => Save(true))))),
            new Card("Cadangan konfigurasi", Ui.Stack(Ui.Note("Berisi profil mesin, template, preset pemetaan, alias dan pengaturan generator."), Ui.Flow(Ui.Button("Ekspor…", Export), Ui.Button("Impor…", Import)))));
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 }; t.ColumnStyles.Add(new(SizeType.Absolute, 340)); t.ColumnStyles.Add(new(SizeType.Percent, 100)); t.RowStyles.Add(new(SizeType.Percent, 100));
        left.Margin = new(0, 0, 12, 0); t.Controls.Add(left, 0, 0); var hold = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = new(0) }; hold.Controls.Add(right); t.Controls.Add(hold, 1, 0); Controls.Add(t);
        App.ConfigChanged += () => OnUi(() => Fill(_edit.Id));
        Fill(App.Machine.Id); Load2(App.Machine.Clone());
    }

    private void Fill(string id) { _loading = true; _list.Items.Clear(); foreach (var m in App.Machines) { int i = _list.Items.Add(m); if (m.Id == id) _list.SelectedIndex = i; } _loading = false; }
    private void Load2(MachineProfile m) { _edit = m; _name.Text = m.Name; Ui.Select(_unit, m.Unit); foreach (var b in new[] { _w, _h, _m, _g }) b.Unit = m.Unit; _w.Mm = m.WidthMm; _h.Mm = m.MaxHeightMm; _m.Mm = m.MarginMm; _g.Mm = m.GapMm; }

    private void Save(bool activate) => Try(() =>
    {
        if (new[] { _w, _h, _m, _g }.Any(b => !b.IsValid)) throw new ArgumentException("Isi semua ukuran dengan angka.");
        (_edit.Name, _edit.Unit, _edit.WidthMm, _edit.MaxHeightMm, _edit.MarginMm, _edit.GapMm) = (_name.Text.Trim(), Ui.Value<LengthUnit>(_unit), _w.Mm, _h.Mm, _m.Mm, _g.Mm);
        App.Store.SaveMachine(_edit); if (activate) { App.Settings.ActiveMachineId = _edit.Id; App.SaveSettings(); }
        App.Reload(); Fill(_edit.Id);
    });
    private void Delete()
    {
        if (_list.SelectedItem is not MachineProfile m) return;
        if (App.Machines.Count == 1) { Ui.Error("Minimal harus ada satu profil mesin."); return; }
        if (!Ui.Confirm($"Hapus profil \"{m.Name}\"?")) return;
        App.Store.DeleteMachine(m.Id); App.Reload(); Fill(App.Machine.Id); Load2(App.Machine.Clone());
    }
    private void Export() { using var d = new SaveFileDialog { Filter = "Konfigurasi (*.json)|*.json", FileName = "jersey-auto-tool-config.json" }; if (d.ShowDialog(FindForm()) == DialogResult.OK) Try(() => { File.WriteAllText(d.FileName, ConfigService.Export(App.Store)); Ui.Info("Konfigurasi diekspor."); }); }
    private void Import()
    {
        using var d = new OpenFileDialog { Filter = "Konfigurasi (*.json)|*.json" };
        if (d.ShowDialog(FindForm()) != DialogResult.OK || !Ui.Confirm("Ganti seluruh konfigurasi saat ini dengan isi berkas?\n\nAplikasi akan dimulai ulang setelah impor. Order yang belum selesai akan hilang.")) return;
        Try(() => { ConfigService.Import(App.Store, File.ReadAllText(d.FileName)); System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, "--restart") { UseShellExecute = false }); WinApp.Exit(); });
    }
}
