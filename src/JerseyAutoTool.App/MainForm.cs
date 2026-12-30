using JerseyAutoTool.App.Pages;
using Serilog;

namespace JerseyAutoTool.App;

internal sealed class MainForm : Form, IShell
{
    public AppServices App { get; }
    private readonly Dictionary<string, PageBase> _pages = [];
    private readonly Dictionary<string, NavItem> _nav = [];
    private readonly Panel _host = new() { Dock = DockStyle.Fill, Padding = new(20, 6, 20, 8), BackColor = Theme.Page };
    private readonly Label _title = new() { AutoSize = true, Font = Theme.Title, Location = new(18, 10) };
    private readonly Label _sub = new() { AutoSize = true, Font = Theme.Small, ForeColor = Theme.Muted, Location = new(21, 44) };
    private readonly Label _corel = new() { AutoSize = false, Font = Theme.Caps, TextAlign = ContentAlignment.MiddleCenter, Size = new(270, 30), Cursor = Cursors.Hand };
    private readonly Panel _work = new() { Dock = DockStyle.Bottom, Height = 46, BackColor = Theme.Charcoal, Visible = false };
    private readonly Label _stage = new() { AutoSize = false, ForeColor = Color.White, Font = Theme.Bold, TextAlign = ContentAlignment.MiddleLeft, Location = new(16, 8), Size = new(420, 30) };
    private readonly ProgressBar _bar = new() { Location = new(446, 14), Size = new(380, 18), Maximum = 1000 };
    private readonly BrutButton _cancel;
    private CancellationTokenSource? _cts;
    private string _current = "";

    public MainForm(AppServices app)
    {
        App = app;
        AutoScaleDimensions = new(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
        Text = "JERSEY AUTO TOOL"; Font = Theme.Body; BackColor = Theme.Page; ForeColor = Theme.Ink;
        ClientSize = new(1320, 820); MinimumSize = new(1100, 700); StartPosition = FormStartPosition.CenterScreen;
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!); } catch (Exception ex) { Log.Debug(ex, "Ikon aplikasi"); }

        var side = new Panel { Dock = DockStyle.Left, Width = 212, BackColor = Theme.Charcoal, AutoScroll = true };
        int y = 18;
        side.Controls.Add(new Label { Text = "JERSEY\nAUTO TOOL", Font = Theme.Title, ForeColor = Theme.Accent, AutoSize = true, Location = new(14, y) });
        y += 82;
        (string Group, (string Key, string Text, Func<IShell, PageBase> Make)[] Items)[] menu =
        [
            ("", [("dashboard", "Dashboard", s => new DashboardPage(s))]),
            ("PRODUCTION", [("layout", "Auto Layout", s => new LayoutPage(s)), ("powerclip", "Auto PowerClip", s => new PowerClipPage(s)), ("nopung", "Nopung Generator", s => new NopungPage(s))]),
            ("MANAGEMENT", [("orders", "Excel / Orders", s => new OrdersPage(s)), ("templates", "Template Manager", s => new TemplatesPage(s)), ("sizes", "Size Manager", s => new SizesPage(s))]),
            ("SYSTEM", [("machine", "Machine Settings", s => new MachinePage(s)), ("corel", "CorelDRAW", s => new CorelPage(s)), ("history", "History", s => new HistoryPage(s)), ("logs", "Logs", s => new LogsPage(s))]),
        ];
        foreach (var (group, items) in menu)
        {
            if (group.Length > 0) { side.Controls.Add(new Label { Text = group, Font = Theme.Caps, ForeColor = Color.FromArgb(168, 163, 154), AutoSize = true, Location = new(16, y + 10) }); y += 32; }
            foreach (var (key, text, make) in items)
            {
                var n = new NavItem { Text = text, Location = new(0, y), Size = new(212, 34) };
                n.Click += (_, _) => Navigate(key);
                side.Controls.Add(n); _nav[key] = n; y += 34;
                _pages[key] = make(this);
            }
        }

        var head = new Panel { Dock = DockStyle.Top, Height = 70, BackColor = Theme.Page };
        head.Controls.AddRange([_title, _sub, _corel]);
        head.Resize += (_, _) => _corel.Location = new(head.Width - _corel.Width - 20, (head.Height - _corel.Height) / 2);
        _corel.Paint += (_, e) => ControlPaint.DrawBorder(e.Graphics, _corel.ClientRectangle, Theme.Ink, 2, ButtonBorderStyle.Solid, Theme.Ink, 2, ButtonBorderStyle.Solid, Theme.Ink, 2, ButtonBorderStyle.Solid, Theme.Ink, 2, ButtonBorderStyle.Solid);
        _corel.Click += (_, _) => Navigate("corel");

        _cancel = Ui.Button("Batalkan", () => { _cts?.Cancel(); _stage.Text = "Membatalkan…"; });
        _cancel.Location = new(844, 6);
        _work.Controls.AddRange([_stage, _bar, _cancel]);

        Controls.Add(_host); Controls.Add(head); Controls.Add(_work); Controls.Add(side);
        App.Corel.StatusChanged += s => Ui2(() => ShowStatus(s));
        ShowStatus(App.Corel.Status);
        Navigate("dashboard");
        // Status dokumen/seleksi dibaca ulang saat pengguna kembali dari CorelDRAW.
        Activated += async (_, _) => { if (_cts == null && App.Corel.Status.Connected) await App.Corel.RefreshAsync(); };
        Shown += async (_, _) => { if (App.Settings.AutoConnect) await RunCorelConnect(App.Settings.PreferredProgId, false, quiet: true); };
    }

    private void Ui2(Action a) { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); }

    private void ShowStatus(CorelStatus s)
    {
        _corel.Text = !s.Connected ? "COREL: TERPUTUS" : (s.Simulated ? "SIMULASI (BUKAN COREL ASLI)" : $"COREL v{s.Version.Split('.')[0]}") + (s.HasDocument ? $" · {s.DocumentName}" : " · TANPA DOKUMEN");
        _corel.AutoEllipsis = true;
        (_corel.BackColor, _corel.ForeColor) = !s.Connected ? (Theme.BadSoft, Theme.Bad) : s.Simulated || !s.HasDocument ? (Theme.WarnSoft, Theme.Warn) : (Theme.GoodSoft, Theme.Good);
    }

    public void Navigate(string key)
    {
        if (_cts != null && key != _current) return; // halaman tidak berpindah di tengah operasi
        var p = _pages[key];
        if (_current != key)
        {
            if (_current.Length > 0) _nav[_current].Active = false;
            _nav[key].Active = true; _current = key;
            _host.SuspendLayout();
            foreach (Control c in _host.Controls) c.Visible = false;
            if (!_host.Controls.Contains(p)) _host.Controls.Add(p);
            p.Visible = true; p.BringToFront();
            _host.ResumeLayout();
            _title.Text = p.Title; _sub.Text = p.Subtitle;
        }
        p.OnShown();
    }

    // Semua halaman dimasukkan sebelum penskalaan DPI agar ukurannya ikut menyesuaikan.
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        foreach (var p in _pages.Values.Where(p => !_host.Controls.Contains(p))) { p.Visible = false; _host.Controls.Add(p); }
    }

    private bool Begin(string stage)
    {
        if (_cts != null) { Ui.Error("Masih ada operasi yang berjalan. Tunggu selesai atau batalkan dahulu."); return false; }
        _cts = new(); _stage.Text = stage; _bar.Value = 0; _work.Visible = true; _host.Enabled = false; UseWaitCursor = true;
        return true;
    }

    private void End() { _cts?.Dispose(); _cts = null; _work.Visible = false; _host.Enabled = true; UseWaitCursor = false; }

    private Progress<WorkProgress> Reporter()
    {
        long last = 0;
        return new(p =>
        {
            if (_cts == null || _cts.IsCancellationRequested) return;
            if (Environment.TickCount64 - last < 60 && p.Done < p.Total) return;
            last = Environment.TickCount64;
            _stage.Text = $"{p.Stage}  {p.Done}/{p.Total}";
            _bar.Value = p.Total <= 0 ? 0 : Math.Clamp(1000 * p.Done / p.Total, 0, 1000);
        });
    }

    internal const string Simulation = "(simulasi)";
    private void Record(string module, string action, int count, bool ok, string detail)
    {
        try { App.Store.AddHistory(new(DateTime.Now, module, action, App.Corel.Status.Simulated ? Simulation : App.Corel.Status.DocumentName, count, ok, detail)); }
        catch (Exception ex) { Log.Error(ex, "Riwayat tidak tersimpan"); }
    }

    public async Task<bool> RunCorel(string module, string action, Func<ICorelDraw, IProgress<WorkProgress>, CancellationToken, OpResult> work, bool showReport = true)
    {
        if (!Begin(action)) return false;
        var progress = Reporter(); var ct = _cts!.Token;
        Log.Information("Mulai {Module}: {Action}", module, action);
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var r = await App.Corel.RunAsync(c => work(c, progress, ct));
            bool ok = r.Report?.Ok ?? true;
            Log.Information("Selesai {Module}: {Action}, jumlah {Count}, sukses {Ok}, {Seconds:0.0} detik. {Detail}", module, action, r.Count, ok, clock.Elapsed.TotalSeconds, r.Detail);
            if (r.Report != null) foreach (var f in r.Report.Failures) Log.Error("{Module}: {Failure}", module, f);
            if (r.Record) Record(module, action, r.Count, ok, r.Detail + (ok ? "" : " · " + string.Join("; ", r.Report!.Failures.Take(3))));
            End();
            if (showReport && r.Report != null) { if (ok) Ui.Info(r.Report.ToString(), action); else Ui.Error(r.Report.ToString(), action); }
            return ok;
        }
        catch (OperationCanceledException) { End(); Log.Information("Dibatalkan {Module}: {Action}", module, action); Record(module, action, 0, false, "Dibatalkan pengguna"); return false; }
        catch (Exception ex)
        {
            End(); Log.Error(ex, "Gagal {Module}: {Action}", module, action); Record(module, action, 0, false, ex.Message);
            Ui.Error(ex.Message, action + " gagal");
            return false;
        }
    }

    public async Task<T?> RunBackground<T>(string module, string action, Func<IProgress<WorkProgress>, CancellationToken, T> work) where T : class
    {
        if (!Begin(action)) return null;
        var progress = Reporter(); var ct = _cts!.Token;
        try { var r = await Task.Run(() => work(progress, ct), ct); End(); return r; }
        catch (OperationCanceledException) { End(); Log.Information("Dibatalkan {Module}: {Action}", module, action); return null; }
        catch (Exception ex) { End(); Log.Error(ex, "Gagal {Module}: {Action}", module, action); Ui.Error(ex.Message, action + " gagal"); return null; }
    }

    internal async Task<bool> RunCorelConnect(string progId, bool simulated, bool quiet = false)
    {
        if (!Begin("Menghubungkan CorelDRAW")) return false;
        try { await App.Corel.ConnectAsync(progId, simulated); End(); return true; }
        catch (Exception ex) { End(); Log.Warning(ex, "Koneksi CorelDRAW gagal"); if (!quiet) Ui.Error(ex.Message, "Koneksi gagal"); return false; }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_cts != null) { e.Cancel = true; Ui.Error("Operasi masih berjalan. Batalkan dahulu sebelum menutup aplikasi."); }
        base.OnFormClosing(e);
    }

    private sealed class NavItem : Control
    {
        private bool _active, _hover;
        public bool Active { get => _active; set { _active = value; Invalidate(); } }
        public NavItem() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true); Cursor = Cursors.Hand; TabStop = true; AccessibleRole = AccessibleRole.MenuItem; }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); base.OnMouseDown(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode is Keys.Enter or Keys.Space) OnClick(EventArgs.Empty); base.OnKeyDown(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Active ? Theme.Accent : _hover || Focused ? Theme.CharcoalHi : Theme.Charcoal);
            TextRenderer.DrawText(e.Graphics, Text, Active ? Theme.Bold : Theme.Body, new Rectangle(LogicalToDeviceUnits(18), 0, Width - 20, Height), Active ? Theme.Ink : Color.FromArgb(238, 234, 226), TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        }
    }
}
