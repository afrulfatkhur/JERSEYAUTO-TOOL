using System.Drawing.Text;
using JerseyAutoTool.App.Canvases;

namespace JerseyAutoTool.App.Pages;

internal sealed class NopungPage : PageBase
{
    public const string GenerateAction = "Generate nopung";
    public override string Title => "Nopung Generator";
    public override string Subtitle => "Nama, nomor, objek, nama dobel + bayangan, dan Group nama + nomor";

    private static readonly (string Text, GeneratorMode Mode)[] Modes =
        [("1  Nama saja", GeneratorMode.NameOnly), ("2  Nomor saja", GeneratorMode.NumberOnly), ("3  Nama + nomor", GeneratorMode.NameAndNumber), ("4  Objek saja", GeneratorMode.ObjectOnly), ("5  Nama dobel + shadow", GeneratorMode.DoubleNameShadow), ("6  Group nama + nomor", GeneratorMode.NameNumberGroup)];
    private readonly NopungCanvas _canvas = new();
    private readonly Label _info = Ui.Label("", font: Theme.Bold), _pos = Ui.Label("–");
    private readonly NumericUpDown _copies = Ui.Number(1, 1, 5000);
    private readonly CheckBox _template;
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill, Font = Theme.Body };
    private readonly Card _shadow, _object;
    private readonly StackPanel _left;
    private List<GeneratedUnitPlan> _plans = [];
    private int _index;
    private GeneratorSettings S => App.Settings.Generator;

    public NopungPage(IShell shell) : base(shell)
    {
        var modes = Ui.Stack();
        foreach (var (t, m) in Modes)
        {
            var r = new RadioButton { Text = t, Checked = S.Mode == m, AutoSize = true, Font = Theme.Body, Margin = new(0, 3, 0, 3) };
            r.CheckedChanged += (_, _) => { if (r.Checked) { S.Mode = m; Saved(); } };
            modes.Controls.Add(r);
        }
        _template = Ui.Check("Pakai Group template dari seleksi Corel", S.UseCorelTemplate, v => { S.UseCorelTemplate = v; Saved(); });
        Ui.Tips.SetToolTip(_template, "Pilih satu Group berisi teks NAMA dan 00 (boleh masing-masing dobel). Font, warna dan efek mengikuti template; batas ukuran mengikuti tab di kanan.");
        var upper = Ui.Check("Nama huruf besar", S.UpperCase, v => { S.UpperCase = v; Saved(); });
        var replace = Ui.Check("Ganti hasil generate sebelumnya", S.ReplacePrevious, v => { S.ReplacePrevious = v; Saved(); });
        var locked = Ui.Check("Kunci rotasi teks saat nesting", S.LockTextRotation, v => { S.LockTextRotation = v; Saved(); });

        var sx = Length(S.ShadowOffsetX, v => S.ShadowOffsetX = v); var sy = Length(S.ShadowOffsetY, v => S.ShadowOffsetY = v);
        var second = Ui.Text(S.SecondaryText, 150); second.TextChanged += (_, _) => { S.SecondaryText = second.Text; Saved(); };
        Ui.Tips.SetToolTip(second, "Kosong = memakai kolom Grup dari order");
        _shadow = new Card("Nama kedua dan shadow", Ui.Fields(("Nama kedua", second), ("Geser X", sx), ("Geser Y", sy), ("Warna shadow", ColorButton(() => S.ShadowColor, v => S.ShadowColor = v))));
        _object = new Card("Objek saja", Ui.Stack(Ui.Note("Menyalin objek yang dipilih di CorelDRAW.\nTidak membuat mockup jersey."), Ui.Fields(("Jumlah salinan", _copies))));
        var gen = Ui.Button("GENERATE KE COREL", Generate, ButtonKind.Primary); gen.AutoSize = false; gen.Size = new(284, 42);
        var next = Ui.Button("Lanjut ke Auto Layout", () => shell.Navigate("layout")); next.AutoSize = false; next.Size = new(284, 38);
        var left = _left = Ui.Stack(new Card("Mode", modes), new Card("Data", Ui.Stack(_info, Ui.Button("Buka Excel / Orders", () => shell.Navigate("orders")), upper, replace, locked, _template)), _shadow, _object, Ui.Stack(gen, next));

        _tabs.TabPages.AddRange([Tab("Nama", S.Name), Tab("Nomor", S.Number), Tab("Nama kedua", S.SecondaryName)]);
        var bar = Ui.Flow(Ui.Button("<", () => Step(-1)), _pos, Ui.Button(">", () => Step(1)), Ui.Button("Pas layar", _canvas.Fit)); _pos.Margin = new(4, 10, 8, 4);
        Controls.Add(Ui.Split(322, left, Ui.Rows((0, bar), (-100, new Card("Pratinjau", _canvas, true)), (256, new Card("Tipografi", _tabs, true) { Margin = new(0) }))));
        App.Orders.Changed += () => OnUi(Refresh2);
        App.ConfigChanged += () => OnUi(() => { SetUnits(this); });
        SetUnits(this);
        Refresh2();
    }

    public override void OnShown() => Refresh2();
    private void SetUnits(Control c) { foreach (Control x in c.Controls) { if (x is LengthBox l) l.Unit = App.Machine.Unit; SetUnits(x); } }
    private void Saved() { App.SaveSettings(); Refresh2(); }
    private LengthBox Length(double v, Action<double> set) { var b = new LengthBox(v) { Width = 92 }; b.ValueChanged += () => { set(b.Mm); Saved(); }; return b; }

    private BrutButton ColorButton(Func<string> get, Action<string> set)
    {
        BrutButton? b = null;
        b = Ui.Button(get(), () =>
        {
            using var d = new ColorDialog { FullOpen = true, Color = ColorTranslator.FromHtml(get()) };
            if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
            set($"#{d.Color.R:X2}{d.Color.G:X2}{d.Color.B:X2}"); b!.Text = get(); Saved();
        });
        return b;
    }

    private static readonly string[] Fonts = LoadFonts();
    private static string[] LoadFonts() { using var f = new InstalledFontCollection(); return f.Families.Select(x => x.Name).Where(n => n.Length > 0 && n[0] != '@').ToArray(); }

    private TabPage Tab(string title, TextStyle t)
    {
        var font = Ui.Combo(190); font.Items.AddRange(Fonts.ToArray<object>()); if (!Fonts.Contains(t.Font)) font.Items.Insert(0, t.Font); font.SelectedItem = t.Font;
        font.SelectedIndexChanged += (_, _) => { t.Font = (string)font.SelectedItem!; Saved(); };
        CheckBox C(string s, bool v, Action<bool> set) => Ui.Check(s, v, x => { set(x); Saved(); });
        NumericUpDown N(double v, decimal min, decimal max, Action<double> set) { var n = Ui.Number((decimal)v, min, max, 70); n.ValueChanged += (_, _) => { set((double)n.Value); Saved(); }; return n; }
        var fit = Ui.Combo<FitMode>([("Lebar maks", FitMode.MaxWidth), ("Tinggi maks", FitMode.MaxHeight), ("Lebar+tinggi (proporsional)", FitMode.MaxWidthHeight), ("Tanpa batas", FitMode.None)], t.Fit, v => { t.Fit = v; Saved(); }, 190);
        var align = Ui.Combo<HAlign>([("Kiri", HAlign.Left), ("Tengah", HAlign.Center), ("Kanan", HAlign.Right)], t.Align, v => { t.Align = v; Saved(); }, 90);
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6, AutoScroll = true, BackColor = Theme.Surface, Padding = new(6) };
        void Row(params (string L, Control C)[] cells) { int r = grid.RowCount++; grid.RowStyles.Add(new(SizeType.AutoSize)); for (int i = 0; i < cells.Length; i++) { grid.Controls.Add(Ui.Label(cells[i].L), i * 2, r); grid.Controls.Add(cells[i].C, i * 2 + 1, r); } }
        for (int i = 0; i < 6; i++) grid.ColumnStyles.Add(new(SizeType.AutoSize));
        Row(("Font", font), ("Tinggi huruf", Length(t.HeightMm, v => t.HeightMm = v)), ("Warna isi", ColorButton(() => t.Fill, v => t.Fill = v)));
        Row(("Batas ukuran", fit), ("Lebar maks", Length(t.MaxWidthMm, v => t.MaxWidthMm = v)), ("Warna outline", ColorButton(() => t.Outline, v => t.Outline = v)));
        Row(("Perataan", Line(align, C("Bold", t.Bold, v => t.Bold = v), C("Italic", t.Italic, v => t.Italic = v))), ("Tinggi maks", Length(t.MaxHeightMm, v => t.MaxHeightMm = v)), ("Tebal outline", Length(t.OutlineWidthMm, v => t.OutlineWidthMm = v)));
        Row(("Posisi X / Y", Line(Length(t.X, v => t.X = v), Length(t.Y, v => t.Y = v))), ("Skala %", N(t.Scale * 100, 1, 1000, v => t.Scale = v / 100)), ("Spasi huruf %", N(t.CharSpacing, -100, 500, v => t.CharSpacing = v)));
        var page = new TabPage(title) { BackColor = Theme.Surface }; page.Controls.Add(grid);
        return page;
    }

    private static FlowLayoutPanel Line(params Control[] c) { var f = Ui.Flow(c); f.WrapContents = false; return f; }
    private void Step(int d) { if (_plans.Count == 0) return; _index = Math.Clamp(_index + d, 0, _plans.Count - 1); ShowPlan(); }
    private void ShowPlan()
    {
        _pos.Text = _plans.Count == 0 || S.Mode == GeneratorMode.ObjectOnly ? "–" : $"{_index + 1} / {_plans.Count}  {_plans[_index].Source.Label}";
        _canvas.Show(_plans.Count == 0 ? null : _plans[_index], S.Mode == GeneratorMode.ObjectOnly ? "Mode objek: pilih objek di CorelDRAW, isi jumlah salinan, lalu GENERATE." : "Belum ada data untuk mode ini.");
    }

    private void Refresh2()
    {
        var units = App.Units(); bool sample = units.Count == 0;
        if (sample) units = [new(1, "Vicko", "08", null, "", "Tim A", 0)];
        _plans = NopungPlanner.Plan(units, S);
        _info.Text = sample ? "Order kosong. Pratinjau memakai contoh." : $"{_plans.Count} unit dari order {(App.Orders.Mode == InputMode.Excel ? "Excel" : "manual")}";
        _left.Show(_shadow, S.Mode == GeneratorMode.DoubleNameShadow); _left.Show(_object, S.Mode == GeneratorMode.ObjectOnly);
        _index = Math.Clamp(_index, 0, Math.Max(0, _plans.Count - 1)); ShowPlan();
    }

    private async void Generate()
    {
        var units = App.Units(); int copies = (int)_copies.Value; var s = S; bool obj = s.Mode == GeneratorMode.ObjectOnly;
        if (!obj && NopungPlanner.Plan(units, s).Count == 0) { Ui.Error("Order belum memuat data untuk mode ini. Isi dulu di Excel / Orders."); return; }
        int n = obj ? copies : NopungPlanner.Plan(units, s).Count;
        if (!Ui.Confirm($"Buat {n} unit di dokumen CorelDRAW?" + (s.ReplacePrevious ? "\n\nHasil Nopung sebelumnya akan diganti." : ""), GenerateAction)) return;
        await Shell.RunCorel("Nopung", GenerateAction, (c, p, ct) => { var r = App.Nopung.Run(c, units, s, copies, p, ct); return new(n, Modes.First(m => m.Mode == s.Mode).Text[3..], r); });
    }
}
