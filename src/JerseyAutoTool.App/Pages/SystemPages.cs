using System.Text;
using JerseyAutoTool.CorelDraw;
using Serilog.Events;

namespace JerseyAutoTool.App.Pages;

internal sealed class CorelPage : PageBase
{
    public override string Title => "CorelDRAW";
    public override string Subtitle => "Koneksi, pemeriksaan objek, dan uji fungsi pada CorelDRAW yang terpasang";
    private readonly Label _status = new() { AutoSize = true, Font = Theme.Bold, Margin = new(0, 4, 0, 8) };
    private readonly TreeView _tree = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = Theme.Surface, Font = Theme.Body };
    private readonly DataGridView _test = Ui.Grid();

    public CorelPage(IShell shell) : base(shell)
    {
        var ver = Ui.Combo<string>(CorelDrawCom.KnownVersions.Select(v => (v.Name, v.ProgId)).Prepend(("Otomatis (yang sedang berjalan)", "")), App.Settings.PreferredProgId, v => { App.Settings.PreferredProgId = v; App.SaveSettings(); }, 240);
        var auto = Ui.Check("Hubungkan otomatis saat aplikasi dibuka", App.Settings.AutoConnect, v => { App.Settings.AutoConnect = v; App.SaveSettings(); });
        _test.Column("Uji", 90); _test.Column("Hasil", 34); _test.Column("Rincian", 160);
        var conn = new Card("Koneksi", Ui.Stack(_status, Ui.Flow(ver, Ui.Button("HUBUNGKAN", () => Connect(false), ButtonKind.Primary), Ui.Button("Putuskan", async () => await App.Corel.DisconnectAsync()), Ui.Button("Segarkan", async () => await App.Corel.RefreshAsync()),
            Ui.Button("Mode simulasi", () => Connect(true), tip: "Dokumen latihan di memori untuk mencoba alur tanpa CorelDRAW. Tidak menghasilkan file.")), auto));
        var a = new Card("Objek terpilih di CorelDRAW", Ui.Rows((0, Ui.Flow(Ui.Button("Baca seleksi", Inspect), Ui.Button("Kenali ulang hasil generate", Recover, tip: "Menemukan kembali objek buatan aplikasi di halaman aktif"))), (-100, _tree)), true) { Margin = new(0, 0, 12, 0) };
        var b = new Card("Uji fungsi CorelDRAW", Ui.Rows((0, Ui.Flow(Ui.Button("JALANKAN UJI", Test, ButtonKind.Dark, "Memakai dokumen baru sementara yang ditutup tanpa disimpan"))), (0, Ui.Note("Membuktikan satuan, kontur, teks, rotasi, Group dan PowerClip benar-benar bekerja pada versi CorelDRAW Anda.")), (-100, _test)), true) { Margin = new(0) };
        var t = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Margin = new(0) }; t.ColumnStyles.Add(new(SizeType.Percent, 46)); t.ColumnStyles.Add(new(SizeType.Percent, 54)); t.RowStyles.Add(new(SizeType.Percent, 100)); t.Controls.Add(a, 0, 0); t.Controls.Add(b, 1, 0);
        Controls.Add(Ui.Rows((0, conn), (-100, t)));
        App.Corel.StatusChanged += _ => OnUi(OnShown);
    }

    public override void OnShown()
    {
        var s = App.Corel.Status;
        _status.Text = !s.Connected ? "Terputus. Buka CorelDRAW dan dokumen produksi, lalu klik HUBUNGKAN."
            : s.Simulated ? "MODE SIMULASI. Tidak ada perubahan pada CorelDRAW asli."
            : $"Terhubung ke CorelDRAW {s.Version}  ·  " + (s.HasDocument ? $"{s.DocumentName}, {s.PageCount} halaman, {s.SelectionCount} objek terpilih" : "belum ada dokumen aktif");
        _status.ForeColor = !s.Connected ? Theme.Bad : s.Simulated ? Theme.Warn : Theme.Good;
    }

    private async void Connect(bool sim) { await ((MainForm)Shell).RunCorelConnect(App.Settings.PreferredProgId, sim); OnShown(); }

    private async void Inspect()
    {
        List<ShapeInfo> sel = [];
        if (!await Shell.RunCorel("CorelDRAW", "Baca seleksi", (c, _, _) => { sel = c.ReadSelection().ToList(); return new(sel.Count, "", Record: false); }, false)) return;
        _tree.BeginUpdate(); _tree.Nodes.Clear(); foreach (var s in sel) _tree.Nodes.Add(Node(s)); _tree.EndUpdate();
        if (sel.Count == 0) _tree.Nodes.Add("Tidak ada objek terpilih");
        TreeNode Node(ShapeInfo s) => new($"{s.Caption}  [{s.Kind}{(s.IsPowerClip ? ", PowerClip" : "")}{(s.HasClosedCurve ? ", tertutup" : "")}]  {App.Len(s.Bounds.Width)} × {App.Len(s.Bounds.Height)}  layer {s.Layer}", s.Children.Select(Node).ToArray());
    }

    private async void Recover() => await Shell.RunCorel("CorelDRAW", "Kenali ulang hasil generate", (c, _, _) => { int n = App.Registry.Recover(c); var r = new OperationReport(); r.Successes.Add($"{n} objek hasil generate ditemukan di halaman aktif"); return new(n, "", r, false); });

    private async void Test()
    {
        List<SelfTestStep> steps = [];
        await Shell.RunCorel("CorelDRAW", "Uji fungsi CorelDRAW", (c, _, _) => { steps = CorelSelfTest.Run(c); int ok = steps.Count(s => s.Passed); return new(ok, $"{ok}/{steps.Count} lulus" + (c.IsSimulated ? " (simulasi)" : "")); }, false);
        _test.Rows.Clear(); foreach (var s in steps) _test.Rows[_test.Rows.Add(s.Name, s.Passed ? "LULUS" : "GAGAL", s.Detail)].Paint(s.Passed ? RowState.Ok : RowState.Error);
        _test.ClearSelection();
    }
}

internal sealed class HistoryPage : PageBase
{
    public override string Title => "History";
    public override string Subtitle => "Catatan operasi yang mengubah dokumen";
    private readonly DataGridView _grid = Ui.Grid();
    public HistoryPage(IShell shell) : base(shell)
    {
        _grid.Column("Waktu", 118); _grid.Column("Modul", 70); _grid.Column("Operasi", 110); _grid.Column("Dokumen", 110); _grid.Column("Jumlah", 40); _grid.Column("Hasil", 45); _grid.Column("Keterangan", 260);
        Controls.Add(Ui.Rows((0, Ui.Flow(Ui.Button("Segarkan", OnShown), Ui.Button("Ekspor CSV…", Export), Ui.Button("Kosongkan", () => { if (Ui.Confirm("Hapus seluruh riwayat operasi?")) { App.Store.ClearHistory(); OnShown(); } }, ButtonKind.Danger))), (-100, new Card("Riwayat operasi", _grid, true) { Margin = new(0) })));
    }
    public override void OnShown() { _grid.Rows.Clear(); foreach (var h in App.Store.LoadHistory()) _grid.Rows[_grid.Rows.Add(h.Time.ToString("dd/MM/yyyy HH:mm:ss"), h.Module, h.Action, h.Document, h.Count, h.Success ? "OK" : "Gagal", h.Detail)].Paint(h.Success ? RowState.Ok : RowState.Error); _grid.ClearSelection(); }
    private void Export()
    {
        using var d = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = "riwayat.csv" }; if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
        static string Q(object? v) => $"\"{v?.ToString()?.Replace("\"", "\"\"")}\"";
        Try(() => File.WriteAllLines(d.FileName, App.Store.LoadHistory(100000).Select(h => string.Join(';', Q(h.Time.ToString("s")), Q(h.Module), Q(h.Action), Q(h.Document), Q(h.Count), Q(h.Success), Q(h.Detail))).Prepend("Waktu;Modul;Operasi;Dokumen;Jumlah;Sukses;Keterangan"), new UTF8Encoding(true)));
    }
}

internal sealed class LogsPage : PageBase
{
    public override string Title => "Logs";
    public override string Subtitle => "Diagnostik dan log terstruktur";
    private readonly TextBox _box = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, BorderStyle = BorderStyle.None, BackColor = Theme.Surface, Font = new Font("Consolas", 9f), Dock = DockStyle.Fill };
    private readonly ComboBox _level; private readonly Label _diag = new() { AutoSize = true, Margin = new(0) };
    public LogsPage(IShell shell) : base(shell)
    {
        _level = Ui.Combo<LogEventLevel>([("Semua", LogEventLevel.Debug), ("Info ke atas", LogEventLevel.Information), ("Peringatan ke atas", LogEventLevel.Warning), ("Kesalahan saja", LogEventLevel.Error)], LogEventLevel.Information, _ => OnShown());
        Controls.Add(Ui.Rows((0, new Card("Diagnostik", _diag)), (0, Ui.Flow(_level, Ui.Button("Segarkan", OnShown), Ui.Button("Salin semua", () => Try(() => Clipboard.SetText(_diag.Text + "\r\n\r\n" + _box.Text + " "))), Ui.Button("Buka folder log", () => Try(() => System.Diagnostics.Process.Start("explorer.exe", Path.Combine(App.DataFolder, "logs")))))), (-100, new Card("Log", _box, true) { Margin = new(0) })));
        App.LogBuffer.Added += e => OnUi(() => { if (Visible && e.Level >= Ui.Value<LogEventLevel>(_level)) _box.AppendText(Line(e)); });
    }
    private static string Line(LogEvent e) => $"{e.Timestamp:HH:mm:ss}  {e.Level.ToString()[..3].ToUpperInvariant()}  {e.RenderMessage()}{(e.Exception == null ? "" : "  → " + e.Exception.GetType().Name + ": " + e.Exception.Message)}\r\n";
    public override void OnShown()
    {
        var s = App.Corel.Status; var min = Ui.Value<LogEventLevel>(_level);
        string installed = OperatingSystem.IsWindows() ? string.Join(", ", CorelDrawCom.InstalledProgIds().Select(p => CorelDrawCom.KnownVersions.First(v => v.ProgId == p).Name)) : "";
        _diag.Text = $"Aplikasi {typeof(LogsPage).Assembly.GetName().Version}   ·   .NET {Environment.Version}   ·   {Environment.OSVersion.VersionString}   ·   {(Environment.Is64BitProcess ? "64-bit" : "32-bit")}\r\nCorelDRAW terpasang: {(installed.Length > 0 ? installed : "tidak ditemukan")}   ·   Status: {(s.Connected ? s.Version : "terputus")}   ·   Dokumen: {(s.HasDocument ? s.DocumentName : "–")}\r\nData: {App.DataFolder}";
        _box.Text = string.Concat(App.LogBuffer.Snapshot().Where(e => e.Level >= min).TakeLast(1000).Select(Line)); _box.SelectionStart = _box.TextLength; _box.ScrollToCaret();
    }
}
