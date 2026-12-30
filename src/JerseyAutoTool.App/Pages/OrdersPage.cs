using JerseyAutoTool.Infrastructure;

namespace JerseyAutoTool.App.Pages;

internal sealed class OrdersPage : PageBase
{
    public override string Title => "Excel / Orders";
    public override string Subtitle => "Impor Excel/CSV atau isi manual. Keduanya memakai data dan pemeriksaan yang sama.";
    private readonly DataGridView _grid = Ui.Grid(false);
    private readonly RadioButton _excel = new() { Text = "EXCEL / CSV", AutoSize = true, Font = Theme.Bold, Margin = new(0, 6, 16, 0) }, _manual = new() { Text = "TANPA EXCEL", AutoSize = true, Font = Theme.Bold, Checked = true, Margin = new(0, 6, 16, 0) };
    private readonly Label _summary = new() { Dock = DockStyle.Fill, Font = Theme.Bold, TextAlign = ContentAlignment.MiddleLeft }, _file = Ui.Label("Belum ada file", Theme.Muted);
    private readonly ComboBox _sheet = Ui.Combo(150), _header = Ui.Combo(120);
    private readonly Dictionary<OrderField, ComboBox> _map = [];
    private readonly Control _excelBar, _manualBar;
    private readonly StackPanel _input;
    private static FlowLayoutPanel Pair(string label, Control c) { var f = Ui.Flow(Ui.Label(label), c); f.Dock = DockStyle.None; f.WrapContents = false; return f; }
    private IReadOnlyList<SheetTable> _tables = [];
    private bool _loading;
    private static readonly Dictionary<OrderField, string> Names = new() { [OrderField.Name] = "Nama", [OrderField.Number] = "Nomor", [OrderField.Size] = "Ukuran", [OrderField.Quantity] = "Jumlah", [OrderField.Design] = "Desain", [OrderField.Group] = "Grup" };

    public OrdersPage(IShell shell) : base(shell)
    {
        _manual.CheckedChanged += (_, _) => { if (!_loading) { App.Orders.SetMode(_manual.Checked ? InputMode.Manual : InputMode.Excel); Sync(); } };
        var maps = new List<Control> { Pair("Sheet", _sheet), Pair("Judul kolom di", _header) };
        foreach (var f in Enum.GetValues<OrderField>()) { var c = Ui.Combo(112); c.SelectedIndexChanged += (_, _) => { if (!_loading) Import(); }; _map[f] = c; maps.Add(Pair(Names[f], c)); }
        _sheet.SelectedIndexChanged += (_, _) => { if (!_loading) LoadSheet(true); };
        _header.SelectedIndexChanged += (_, _) => { if (!_loading) { FillColumns(); Import(); } };
        _excelBar = Ui.Stack(Ui.Flow(Ui.Button("Pilih file…", Browse, ButtonKind.Primary), Ui.Button("Buat contoh Excel", Sample), _file), Ui.Flow([.. maps]));

        var size = Ui.Combo<string>(SizeCatalog.All.Select(s => (s.Display, s.Id)), "M", null, 90); var qty = Ui.Number(1, 1, 10000); var design = Ui.Text("", 110);
        _manualBar = Ui.Flow(Ui.Button("Tambah baris", () => Add(new OrderRow { SizeText = Ui.Value<string>(size) is { } id ? SizeCatalog.DisplayOf(id) : "M" }), ButtonKind.Primary), Ui.Button("Duplikat", Duplicate),
            Ui.Button("Tempel banyak…", Paste, tip: "Urutan: Nama, Nomor, Ukuran, Jumlah, Desain, Grup"), Ui.Label("Polos: ukuran"), size, Ui.Label("jumlah"), qty, Ui.Label("desain"), design,
            Ui.Button("Tambah polos", () => { App.Orders.AddPlain(Ui.Value<string>(size)!, (int)qty.Value, design.Text.Trim()); Changed(); }));

        _grid.Column("Baris", 34, true); _grid.Column("Nama", 120); _grid.Column("Nomor", 50); _grid.Column("Ukuran", 60); _grid.Column("Jumlah", 45); _grid.Column("Desain", 70); _grid.Column("Grup", 70); _grid.Column("Pemeriksaan", 200, true);
        _grid.CellEndEdit += Edit;
        _grid.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete && !_grid.IsCurrentCellInEditMode) { Remove(); e.Handled = true; } };
        var tools = Ui.Flow(Ui.Button("Hapus terpilih", Remove), Ui.Button("Kosongkan", Clear, ButtonKind.Danger), Ui.Button("Nopung Generator →", () => shell.Navigate("nopung")), Ui.Button("Auto Layout →", () => shell.Navigate("layout")));
        _input = Ui.Stack(_excelBar, _manualBar);
        Controls.Add(Ui.Rows((0, Ui.Flow(_excel, _manual)), (0, new Card("", _input)), (-100, new Card("Data order", _grid, true)), (30, _summary), (0, tools)));
        if (App.Orders.ExcelFile.Length > 0) _file.Text = Path.GetFileName(App.Orders.ExcelFile) + " (data tersimpan)";
        App.Orders.Changed += () => OnUi(Sync);
        Sync();
    }

    private void Changed() { App.ValidateOrders(); Sync(); }

    private void Sync()
    {
        _loading = true;
        bool man = App.Orders.Mode == InputMode.Manual; _manual.Checked = man; _excel.Checked = !man; _input.Show(_manualBar, man); _input.Show(_excelBar, !man);
        int top = _grid.FirstDisplayedScrollingRowIndex; var cur = _grid.CurrentCellAddress;
        _grid.Rows.Clear();
        foreach (var r in App.Orders.Rows)
        {
            int i = _grid.Rows.Add(r.SourceRow, r.Name, r.Number, r.SizeText, r.QuantityText, r.Design, r.Group, r.State == RowState.Ok ? r.SizeId == null ? "OK (tanpa ukuran, hanya untuk Nopung)" : "OK" : r.Message);
            _grid.Rows[i].Tag = r; _grid.Rows[i].Paint(r.State);
        }
        _grid.ClearSelection();
        if (cur.Y >= 0 && cur.Y < _grid.Rows.Count) _grid.CurrentCell = _grid[Math.Max(1, cur.X), cur.Y];
        if (top >= 0 && top < _grid.Rows.Count) _grid.FirstDisplayedScrollingRowIndex = top;
        _loading = false;
        var u = App.Units(); int bad = App.Orders.Rows.Count(r => r.State == RowState.Error), warn = App.Orders.Rows.Count(r => r.State == RowState.Warning);
        _summary.Text = $"Total {u.Count} pcs" + (bad > 0 ? $"  ·  {bad} baris salah dilewati" : "") + (warn > 0 ? $"  ·  {warn} peringatan" : "") + "    " + string.Join("  ", u.Where(x => x.SizeId != null).GroupBy(x => x.SizeId!).OrderBy(g => SizeCatalog.OrderOf(g.Key)).Select(g => $"{SizeCatalog.DisplayOf(g.Key)}: {g.Count()}"));
        _summary.ForeColor = bad > 0 ? Theme.Bad : Theme.Ink;
    }

    private void Edit(object? s, DataGridViewCellEventArgs e)
    {
        if (_loading || _grid.Rows[e.RowIndex].Tag is not OrderRow r) return;
        var v = _grid[e.ColumnIndex, e.RowIndex].Value?.ToString()?.Trim() ?? "";
        switch (e.ColumnIndex) { case 1: r.Name = v; break; case 2: r.Number = v; break; case 3: r.SizeText = v; break; case 4: r.QuantityText = v; break; case 5: r.Design = v; break; case 6: r.Group = v; break; }
        // Pengisian ulang tabel ditunda sampai DataGridView selesai berpindah sel.
        BeginInvoke(Changed);
    }

    private List<OrderRow> Picked() => _grid.SelectedRows.Cast<DataGridViewRow>().OrderBy(r => r.Index).Select(r => r.Tag).OfType<OrderRow>().ToList();
    private void Add(OrderRow r) { App.Orders.ManualRows.Add(r); App.Orders.Renumber(); Changed(); if (_grid.Rows.Count > 0) { _grid.CurrentCell = _grid[1, _grid.Rows.Count - 1]; _grid.Focus(); _grid.BeginEdit(true); } }
    private void Duplicate() { var p = Picked(); if (p.Count == 0) { Ui.Error("Pilih baris yang ingin diduplikat."); return; } foreach (var r in p) App.Orders.ManualRows.Add(r.Clone()); App.Orders.Renumber(); Changed(); }
    private void Remove() { foreach (var r in Picked()) App.Orders.Rows.Remove(r); App.Orders.Renumber(); Changed(); }
    private void Clear() { if (App.Orders.Rows.Count > 0 && Ui.Confirm($"Kosongkan {App.Orders.Rows.Count} baris order {(App.Orders.Mode == InputMode.Excel ? "Excel" : "manual")}?")) { App.Orders.Rows.Clear(); Changed(); } }

    private void Paste()
    {
        string clip = ""; try { clip = Clipboard.GetText(); } catch (System.Runtime.InteropServices.ExternalException ex) { Serilog.Log.Debug(ex, "Clipboard sibuk"); }
        if (Ui.Prompt("Tempel banyak baris", "Satu order per baris: Nama, Nomor, Ukuran, Jumlah, Desain, Grup.\nPemisah Tab, titik koma, | atau koma. Judul kolom boleh ikut.", clip, true) is not { } t) return;
        var rows = OrderImport.ParsePasted(t);
        if (rows.Count == 0) { Ui.Error("Tidak ada baris yang terbaca."); return; }
        App.Orders.ManualRows.AddRange(rows); App.Orders.Renumber(); Changed();
    }

    private void Browse()
    {
        using var d = new OpenFileDialog { Filter = "Data order (*.xlsx;*.xlsm;*.csv)|*.xlsx;*.xlsm;*.csv" };
        if (d.ShowDialog(FindForm()) == DialogResult.OK) Try(() => Open(d.FileName));
    }

    internal void Open(string path)
    {
        _tables = App.Tables.Read(path); App.Orders.ExcelFile = path; _file.Text = Path.GetFileName(path);
        _loading = true; _sheet.Items.Clear(); foreach (var t in _tables) _sheet.Items.Add(t.Name); _sheet.SelectedIndex = 0; _loading = false;
        LoadSheet(true);
    }

    private void LoadSheet(bool detect)
    {
        var t = _tables[_sheet.SelectedIndex]; var m = OrderImport.Detect(t.Rows);
        _loading = true; _header.Items.Clear(); _header.Items.Add("tanpa judul"); for (int i = 1; i <= Math.Min(25, t.Rows.Count); i++) _header.Items.Add($"baris {i}");
        _header.SelectedIndex = m.HeaderRow + 1; _loading = false;
        FillColumns();
        _loading = true; foreach (var (f, c) in _map) c.SelectedIndex = m[f] + 1; _loading = false;
        Import();
        if (m.IndexColumnSkipped && m[OrderField.Number] < 0) Ui.Info("Kolom \"No\" berisi 1, 2, 3, … sehingga dianggap nomor urut, bukan nomor punggung.\n\nBila itu memang nomor punggung, pilih kolomnya di pilihan Nomor.");
        if (!m.IsUsable) Ui.Info("Judul kolom tidak dikenali. Tentukan kolom Nama, Nomor dan Ukuran secara manual.");
    }

    private void FillColumns()
    {
        var t = _tables[_sheet.SelectedIndex]; int h = _header.SelectedIndex - 1, cols = t.Rows.Count == 0 ? 0 : t.Rows.Max(r => r.Length);
        _loading = true;
        foreach (var c in _map.Values)
        {
            int keep = c.SelectedIndex; c.Items.Clear(); c.Items.Add("(tidak ada)");
            for (int i = 0; i < cols; i++) { var n = h >= 0 && i < t.Rows[h].Length ? t.Rows[h][i] : ""; c.Items.Add($"{ClosedXML.Excel.XLHelper.GetColumnLetterFromNumber(i + 1)}: {n}"); }
            c.SelectedIndex = keep >= 0 && keep < c.Items.Count ? keep : 0;
        }
        _loading = false;
    }

    private void Import()
    {
        if (_tables.Count == 0) return;
        var m = new ColumnMap { HeaderRow = _header.SelectedIndex - 1 }; foreach (var (f, c) in _map) m[f] = c.SelectedIndex - 1;
        App.Orders.ExcelRows.Clear(); if (m.IsUsable) App.Orders.ExcelRows.AddRange(OrderImport.Parse(_tables[_sheet.SelectedIndex].Rows, m));
        Changed();
    }

    private void Sample()
    {
        using var d = new SaveFileDialog { Filter = "Excel (*.xlsx)|*.xlsx", FileName = "contoh-order.xlsx" };
        if (d.ShowDialog(FindForm()) == DialogResult.OK) Try(() => { SampleWorkbook.Write(d.FileName); Open(d.FileName); });
    }
}
