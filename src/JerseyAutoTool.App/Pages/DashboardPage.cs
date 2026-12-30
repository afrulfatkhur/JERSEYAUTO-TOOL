namespace JerseyAutoTool.App.Pages;

internal sealed class DashboardPage : PageBase
{
    public override string Title => "Dashboard";
    public override string Subtitle => "Status koneksi dan produksi terakhir";
    private readonly Label _corel = Big(), _doc = Big(), _machine = Big(), _order = Big();
    private readonly Label _jersey = Big(), _nopung = Big(), _clip = Big(), _layout = Big();
    private readonly DataGridView _ops = Ui.Grid(), _projects = Ui.Grid();
    private static Label Big() => new() { AutoSize = false, Height = 34, Dock = DockStyle.Top, Font = Theme.Number, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, Margin = new(0) };

    public DashboardPage(IShell shell) : base(shell)
    {
        _ops.Column("Waktu", 70); _ops.Column("Modul", 70); _ops.Column("Operasi", 110); _ops.Column("Jumlah", 40); _ops.Column("Hasil", 45); _ops.Column("Keterangan", 220);
        _projects.Column("Dokumen", 150); _projects.Column("Terakhir", 80); _projects.Column("Operasi", 50);
        var next = Ui.Flow(Ui.Button("1  Hubungkan CorelDRAW", () => shell.Navigate("corel"), ButtonKind.Primary), Ui.Button("2  Isi order", () => shell.Navigate("orders")), Ui.Button("3  Siapkan template", () => shell.Navigate("templates")),
            Ui.Button("4  PowerClip", () => shell.Navigate("powerclip")), Ui.Button("5  Nopung", () => shell.Navigate("nopung")), Ui.Button("6  Auto Layout", () => shell.Navigate("layout")));
        Controls.Add(Ui.Rows((94, Four(("CorelDRAW", _corel), ("Dokumen aktif", _doc), ("Profil mesin", _machine), ("Order aktif", _order))),
            (94, Four(("Jersey dibuat", _jersey), ("Unit nopung", _nopung), ("Pola di-PowerClip", _clip), ("Objek di-layout", _layout))), (0, next),
            (-100, Side(new Card("Operasi terakhir", _ops, true), new Card("Dokumen terakhir", _projects, true)))));
        App.Corel.StatusChanged += _ => OnUi(OnShown);
    }

    private static TableLayoutPanel Four(params (string, Label)[] c)
    {
        var t = new TableLayoutPanel { ColumnCount = 4, RowCount = 1, Margin = new(0) };
        t.RowStyles.Add(new(SizeType.Percent, 100));
        for (int i = 0; i < c.Length; i++)
        {
            t.ColumnStyles.Add(new(SizeType.Percent, 25));
            t.Controls.Add(new Card(c[i].Item1, c[i].Item2, true) { Margin = new(0, 0, i < 3 ? 12 : 0, 12) }, i, 0);
        }
        return t;
    }
    private static TableLayoutPanel Side(Control a, Control b)
    {
        var t = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Margin = new(0) };
        t.ColumnStyles.Add(new(SizeType.Percent, 66)); t.ColumnStyles.Add(new(SizeType.Percent, 34)); t.RowStyles.Add(new(SizeType.Percent, 100));
        a.Margin = new(0, 0, 12, 0); b.Margin = new(0); t.Controls.Add(a, 0, 0); t.Controls.Add(b, 1, 0);
        return t;
    }

    public override void OnShown()
    {
        var s = App.Corel.Status; var m = App.Machine;
        _corel.Text = !s.Connected ? "Terputus" : s.Simulated ? "Simulasi" : "v" + s.Version;
        _doc.Text = s.HasDocument ? s.DocumentName : "–";
        _machine.Text = m.Name;
        int units = App.Units().Count, errors = App.Orders.Rows.Count(r => r.State == RowState.Error);
        _order.Text = units == 0 && errors == 0 ? "–" : $"{units} pcs" + (errors > 0 ? $", {errors} salah" : "");
        var h = App.Store.LoadHistory(5000); var ok = h.Where(x => x.Success && x.Document != MainForm.Simulation).ToList();
        _jersey.Text = ok.Where(x => x.Action == LayoutPage.GenerateAction).Sum(x => x.Count).ToString("N0");
        _nopung.Text = ok.Where(x => x.Action == NopungPage.GenerateAction).Sum(x => x.Count).ToString("N0");
        _clip.Text = ok.Where(x => x.Action == PowerClipPage.ApplyAction).Sum(x => x.Count).ToString("N0");
        _layout.Text = ok.Where(x => x.Action == LayoutPage.ApplyAction).Sum(x => x.Count).ToString("N0");
        _ops.Rows.Clear(); _projects.Rows.Clear();
        foreach (var x in h.Take(50)) _ops.Rows.Add(x.Time.ToString("dd/MM HH:mm"), x.Module, x.Action, x.Count, x.Success ? "OK" : "Gagal", x.Detail);
        foreach (var g in h.Where(x => x.Document.Length > 0 && x.Document != MainForm.Simulation).GroupBy(x => x.Document).Take(20)) _projects.Rows.Add(g.Key, g.First().Time.ToString("dd/MM HH:mm"), g.Count());
        _ops.ClearSelection(); _projects.ClearSelection();
    }
}
