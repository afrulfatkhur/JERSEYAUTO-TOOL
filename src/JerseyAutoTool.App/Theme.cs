using System.Drawing.Text;

namespace JerseyAutoTool.App;

/// <summary>Neo-brutalism terkendali: arang, putih gading, satu aksen, garis tegas, sudut siku.</summary>
internal static class Theme
{
    public static readonly Color Ink = Color.FromArgb(23, 23, 23);
    public static readonly Color Charcoal = Color.FromArgb(33, 32, 31);
    public static readonly Color CharcoalHi = Color.FromArgb(54, 52, 50);
    public static readonly Color Page = Color.FromArgb(240, 237, 230);
    public static readonly Color Surface = Color.FromArgb(255, 253, 248);
    public static readonly Color Line = Color.FromArgb(203, 198, 187);
    public static readonly Color Muted = Color.FromArgb(105, 101, 94);
    public static readonly Color Accent = Color.FromArgb(242, 193, 78);
    public static readonly Color Good = Color.FromArgb(38, 110, 74);
    public static readonly Color GoodSoft = Color.FromArgb(206, 230, 214);
    public static readonly Color Warn = Color.FromArgb(146, 92, 8);
    public static readonly Color WarnSoft = Color.FromArgb(250, 230, 184);
    public static readonly Color Bad = Color.FromArgb(172, 48, 36);
    public static readonly Color BadSoft = Color.FromArgb(247, 212, 205);

    private static readonly string Family = Pick("Segoe UI", "Liberation Sans", "Arial");
    private static readonly string Heavy = Pick("Segoe UI Black", "Segoe UI", "Liberation Sans", "Arial");
    public static readonly Font Body = new(Family, 9.25f);
    public static readonly Font Bold = new(Family, 9.25f, FontStyle.Bold);
    public static readonly Font Small = new(Family, 8.25f);
    public static readonly Font Caps = new(Family, 8f, FontStyle.Bold);
    public static readonly Font Title = new(Heavy, 17f, FontStyle.Bold);
    public static readonly Font Number = new(Heavy, 16f, FontStyle.Bold);

    private static string Pick(params string[] names)
    {
        using var f = new InstalledFontCollection();
        var have = f.Families.Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return names.FirstOrDefault(have.Contains) ?? FontFamily.GenericSansSerif.Name;
    }
}

internal enum ButtonKind { Primary, Normal, Dark, Danger }

/// <summary>Tombol dengan garis tegas dan bayangan keras; turun saat ditekan. Mendukung Tab, Enter dan Spasi.</summary>
internal sealed class BrutButton : Button
{
    private bool _hover, _down;
    public ButtonKind Kind { get; init; }
    public BrutButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat; Font = Theme.Bold; Cursor = Cursors.Hand; Height = 38; Margin = new(0, 0, 8, 8);
    }
    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }

    public override Size GetPreferredSize(Size proposed)
    {
        var t = TextRenderer.MeasureText(Text, Font);
        return new(t.Width + LogicalToDeviceUnits(26), LogicalToDeviceUnits(38));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        int s = LogicalToDeviceUnits(3), b = Math.Max(1, LogicalToDeviceUnits(2)), o = _down && Enabled ? s : 0;
        g.Clear(Parent?.BackColor ?? Theme.Page);
        var r = new Rectangle(o, o, Width - s, Height - s);
        var (fill, fore) = !Enabled ? (Theme.Page, Theme.Muted) : Kind switch
        {
            ButtonKind.Primary => (_hover ? Color.FromArgb(250, 208, 104) : Theme.Accent, Theme.Ink),
            ButtonKind.Dark => (_hover ? Theme.CharcoalHi : Theme.Charcoal, Color.White),
            ButtonKind.Danger => (_hover ? Color.FromArgb(243, 190, 180) : Theme.BadSoft, Theme.Bad),
            _ => (_hover ? Color.FromArgb(246, 241, 229) : Theme.Surface, Theme.Ink),
        };
        using var ink = new SolidBrush(Enabled ? Theme.Ink : Theme.Line); using var f = new SolidBrush(fill);
        if (Enabled && o == 0) g.FillRectangle(ink, s, s, Width - s, Height - s);
        g.FillRectangle(ink, r);
        g.FillRectangle(f, Rectangle.Inflate(r, -b, -b));
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(r, -b - 2, -b - 2));
        TextRenderer.DrawText(g, Text, Font, r, fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}

/// <summary>Kartu bergaris dengan judul kecil di atas.</summary>
internal sealed class Card : Panel
{
    public string Heading { get; }
    public Card(string heading, Control content, bool fill = false)
    {
        Heading = heading;
        BackColor = Theme.Surface; Margin = new(0, 0, 0, 12);
        Padding = new(14, heading.Length > 0 ? 34 : 12, 14, 12);
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer, true);
        if (fill) { Dock = DockStyle.Fill; content.Dock = DockStyle.Fill; }
        else { AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink; Dock = DockStyle.Top; content.Dock = DockStyle.Top; }
        Controls.Add(content);
        Layout += (_, _) => { if (!fill && GetPreferredSize(new(Width, 0)).Height is var h && h != Height) Height = h; };
    }
    /// <summary>Tinggi mengikuti isi pada lebar yang tersedia, termasuk baris tombol yang terlipat.</summary>
    public override Size GetPreferredSize(Size proposed)
    {
        if (!AutoSize || Controls.Count == 0) return base.GetPreferredSize(proposed);
        int w = proposed.Width is > 50 and < 30000 ? proposed.Width : Width;
        return new(w, Controls[0].GetPreferredSize(new(Math.Max(1, w - Padding.Horizontal), 0)).Height + Padding.Vertical);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        int b = Math.Max(1, LogicalToDeviceUnits(2));
        using var p = new Pen(Theme.Ink, b) { Alignment = System.Drawing.Drawing2D.PenAlignment.Inset };
        e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        if (Heading.Length > 0) TextRenderer.DrawText(e.Graphics, Heading.ToUpperInvariant(), Theme.Caps, new Point(LogicalToDeviceUnits(12), LogicalToDeviceUnits(11)), Theme.Ink);
    }
}

/// <summary>Input panjang. Nilai selalu mm; tampilan mengikuti satuan profil mesin aktif.</summary>
internal sealed class LengthBox : Panel
{
    private readonly TextBox _t = new() { BorderStyle = BorderStyle.None, Font = Theme.Body, BackColor = Color.White };
    private readonly Label _u = new() { AutoSize = false, Dock = DockStyle.Right, Width = 30, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.Muted, Font = Theme.Small };
    private LengthUnit _unit = LengthUnit.Centimeter;
    private double _mm;
    private bool _setting;
    public event Action? ValueChanged;

    public LengthBox(double mm = 0)
    {
        BackColor = Color.White; Height = 27; Width = 104; Padding = new(6, 5, 2, 2); Margin = new(0, 2, 8, 6);
        _t.Dock = DockStyle.Fill;
        Controls.Add(_t); Controls.Add(_u);
        _t.TextChanged += (_, _) => { if (_setting) return; if (Num.TryParse(_t.Text, out var v)) { _mm = v * Factor; ValueChanged?.Invoke(); } Invalidate(); };
        _t.Leave += (_, _) => { if (IsValid) Show(_mm); };
        Show(mm); _mm = mm;
    }
    private double Factor => _unit == LengthUnit.Centimeter ? 10 : 1;
    public bool IsValid => Num.TryParse(_t.Text, out _);
    public double Mm { get => _mm; set { _mm = value; Show(value); } }
    public LengthUnit Unit { get => _unit; set { _unit = value; Show(_mm); } }
    private void Show(double mm) { _setting = true; _t.Text = Num.Text(mm / Factor); _u.Text = _unit == LengthUnit.Centimeter ? "cm" : "mm"; _setting = false; Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var p = new Pen(IsValid ? Theme.Ink : Theme.Bad, IsValid ? 1 : 2);
        e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
    }
}

/// <summary>Susunan vertikal yang tingginya selalu mengikuti isi pada lebar yang tersedia, termasuk baris yang terlipat.</summary>
internal sealed class StackPanel : Panel
{
    public StackPanel() { AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink; }
    private static bool Fills(Control c) => c.Dock == DockStyle.Top || c is Panel and not LengthBox;
    private int Arrange(int width, bool apply)
    {
        int y = Padding.Top;
        foreach (Control c in Controls)
        {
            if (!OwnVisible(c)) continue;
            int w = Math.Max(1, width - Padding.Horizontal - c.Margin.Horizontal);
            var size = Fills(c) ? new Size(w, c.GetPreferredSize(new(w, 0)).Height) : c.AutoSize ? c.GetPreferredSize(new(w, 0)) : c.Size;
            y += c.Margin.Top;
            if (apply) c.SetBounds(Padding.Left + c.Margin.Left, y, size.Width, size.Height);
            y += size.Height + c.Margin.Bottom;
        }
        return y + Padding.Bottom;
    }
    private readonly HashSet<Control> _hidden = [];
    private bool OwnVisible(Control c) => !_hidden.Contains(c);
    /// <summary>Menampilkan atau menyembunyikan satu anak beserta ruangnya.</summary>
    public void Show(Control c, bool on)
    {
        if (on == OwnVisible(c)) return;
        if (on) _hidden.Remove(c); else _hidden.Add(c);
        c.Visible = on;
        PerformLayout();
        for (Control? p = this; p != null; p = p.Parent) p.PerformLayout();
    }
    public override Size GetPreferredSize(Size proposed) { int w = proposed.Width is > 50 and < 30000 ? proposed.Width : Width; return new(w, Arrange(w, false)); }
    protected override void OnLayout(LayoutEventArgs e)
    {
        int need = Arrange(Width, true);
        // Isi berubah tinggi (mis. teks bertambah satu baris): kartu pembungkus harus ikut menyesuaikan.
        if (need != Height && Parent is Card or StackPanel) Parent.PerformLayout(this, "PreferredSize");
    }
}

internal static class Num
{
    private static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;
    /// <summary>Menerima koma maupun titik desimal.</summary>
    public static bool TryParse(string? s, out double v) =>
        double.TryParse((s ?? "").Trim().Replace(',', '.'), System.Globalization.NumberStyles.AllowDecimalPoint | System.Globalization.NumberStyles.AllowLeadingSign, Inv, out v) && double.IsFinite(v);
    public static string Text(double v) => Math.Round(v, 3).ToString("0.###", Inv);
}

internal static class Ui
{
    public static BrutButton Button(string text, Action click, ButtonKind kind = ButtonKind.Normal, string tip = "")
    {
        var b = new BrutButton { Text = text, Kind = kind, AutoSize = true };
        b.Click += (_, _) => click();
        if (tip.Length > 0) Tips.SetToolTip(b, tip);
        return b;
    }
    public static readonly ToolTip Tips = new() { AutoPopDelay = 12000 };

    public static Label Label(string text, Color? color = null, Font? font = null) => new() { Text = text, AutoSize = true, ForeColor = color ?? Theme.Ink, Font = font ?? Theme.Body, Margin = new(0, 6, 8, 4) };
    public static Label Note(string text) => new() { Text = text, AutoSize = true, ForeColor = Theme.Muted, Font = Theme.Small, Margin = new(0, 2, 0, 8), Dock = DockStyle.Top };
    public static CheckBox Check(string text, bool value = false, Action<bool>? changed = null)
    {
        var c = new CheckBox { Text = text, Checked = value, AutoSize = true, Font = Theme.Body, Margin = new(0, 3, 12, 3) };
        if (changed != null) c.CheckedChanged += (_, _) => changed(c.Checked);
        return c;
    }
    public static ComboBox Combo(int width = 180) => new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = width, Font = Theme.Body, FlatStyle = FlatStyle.Standard, BackColor = Color.White, Margin = new(0, 2, 8, 6) };
    public static ComboBox Combo<T>(IEnumerable<(string Text, T Value)> items, T selected, Action<T>? changed = null, int width = 180)
    {
        var c = Combo(width);
        foreach (var (t, v) in items) c.Items.Add(new Option<T>(t, v));
        Select(c, selected);
        if (changed != null) c.SelectedIndexChanged += (_, _) => { if (c.SelectedItem is Option<T> o) changed(o.Value); };
        return c;
    }
    public static void Select<T>(ComboBox c, T value)
    {
        for (int i = 0; i < c.Items.Count; i++) if (c.Items[i] is Option<T> o && EqualityComparer<T>.Default.Equals(o.Value, value)) { c.SelectedIndex = i; return; }
    }
    public static T? Value<T>(ComboBox c) => c.SelectedItem is Option<T> o ? o.Value : default;
    public sealed record Option<T>(string Text, T Value) { public override string ToString() => Text; }

    public static TextBox Text(string value = "", int width = 180) => new() { Text = value, Width = width, Font = Theme.Body, BorderStyle = BorderStyle.FixedSingle, Margin = new(0, 2, 8, 6) };
    public static NumericUpDown Number(decimal value, decimal min, decimal max, int width = 76, int decimals = 0)
    {
        var n = new NumericUpDown { Minimum = min, Maximum = max, DecimalPlaces = decimals, Width = width, Font = Theme.Body, BorderStyle = BorderStyle.FixedSingle, Margin = new(0, 2, 8, 6) };
        n.Value = Math.Clamp(value, min, max);
        return n;
    }

    public static FlowLayoutPanel Flow(params Control[] c)
    {
        var f = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top, Margin = new(0) };
        f.Controls.AddRange(c);
        return f;
    }

    /// <summary>Baris label–input dua kolom.</summary>
    public static TableLayoutPanel Fields(params (string Label, Control Control)[] rows)
    {
        var t = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Dock = DockStyle.Top, Margin = new(0) };
        t.ColumnStyles.Add(new(SizeType.Absolute, 116)); t.ColumnStyles.Add(new(SizeType.Percent, 100));
        foreach (var (l, c) in rows)
        {
            int r = t.RowCount++;
            t.RowStyles.Add(new(SizeType.AutoSize));
            if (l.Length > 0) { t.Controls.Add(Label(l), 0, r); t.Controls.Add(c, 1, r); }
            else { t.Controls.Add(c, 0, r); t.SetColumnSpan(c, 2); }
        }
        return t;
    }

    public static StackPanel Stack(params Control[] c)
    {
        var t = new StackPanel { Dock = DockStyle.Top, Margin = new(0) };
        t.Controls.AddRange(c);
        return t;
    }

    /// <summary>Kolom kiri tetap (bisa digulir) dan area kerja lebar di kanan.</summary>
    public static Control Split(int leftWidth, Control left, Control right)
    {
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new(0) };
        t.ColumnStyles.Add(new(SizeType.Absolute, leftWidth)); t.ColumnStyles.Add(new(SizeType.Percent, 100));
        t.RowStyles.Add(new(SizeType.Percent, 100));
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = new(0, 0, 12, 0), Padding = new(0, 0, 4, 0) };
        scroll.Controls.Add(left);
        right.Dock = DockStyle.Fill; right.Margin = new(0);
        t.Controls.Add(scroll, 0, 0); t.Controls.Add(right, 1, 0);
        return t;
    }

    /// <summary>Susunan vertikal: baris dengan tinggi 0 = otomatis, -n = porsi sisa ruang.</summary>
    public static TableLayoutPanel Rows(params (int Height, Control Control)[] rows)
    {
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = new(0) };
        t.ColumnStyles.Add(new(SizeType.Percent, 100));
        foreach (var (h, c) in rows)
        {
            t.RowStyles.Add(h == 0 ? new(SizeType.AutoSize) : h < 0 ? new(SizeType.Percent, -h) : new(SizeType.Absolute, h));
            c.Dock = h == 0 ? DockStyle.Top : DockStyle.Fill;
            t.Controls.Add(c);
        }
        return t;
    }

    public static DataGridView Grid(bool readOnly = true)
    {
        var g = new BufferedGrid
        {
            Dock = DockStyle.Fill, BackgroundColor = Theme.Surface, BorderStyle = BorderStyle.None, GridColor = Theme.Line, ReadOnly = readOnly,
            AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false, RowHeadersVisible = false, EnableHeadersVisualStyles = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, Font = Theme.Body, Margin = new(0),
            CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal, ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing, ColumnHeadersHeight = 32,
        };
        g.ColumnHeadersDefaultCellStyle = new() { BackColor = Theme.Charcoal, ForeColor = Color.White, Font = Theme.Caps, SelectionBackColor = Theme.Charcoal, Padding = new(4, 0, 0, 0) };
        g.DefaultCellStyle = new() { BackColor = Theme.Surface, ForeColor = Theme.Ink, SelectionBackColor = Color.FromArgb(250, 226, 170), SelectionForeColor = Theme.Ink, Padding = new(4, 0, 0, 0) };
        g.RowTemplate.Height = 28;
        g.DataError += (_, e) => { e.ThrowException = false; Serilog.Log.Warning(e.Exception, "Nilai tabel tidak valid"); };
        return g;
    }

    private sealed class BufferedGrid : DataGridView { public BufferedGrid() { DoubleBuffered = true; } }

    public static DataGridViewColumn Column(this DataGridView g, string title, float weight = 100, bool readOnly = false, DataGridViewColumn? c = null)
    {
        c ??= new DataGridViewTextBoxColumn();
        c.HeaderText = title; c.Name = title; c.FillWeight = weight; c.ReadOnly = readOnly; c.SortMode = DataGridViewColumnSortMode.NotSortable;
        g.Columns.Add(c);
        return c;
    }

    public static void Paint(this DataGridViewRow row, RowState state)
    {
        row.DefaultCellStyle.BackColor = state switch { RowState.Error => Theme.BadSoft, RowState.Warning => Theme.WarnSoft, _ => Theme.Surface };
    }

    public static bool Confirm(string text, string title = "Konfirmasi") => MessageBox.Show(Form.ActiveForm, text, title, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    public static void Info(string text, string title = "JERSEY AUTO TOOL") => MessageBox.Show(Form.ActiveForm, text, title, MessageBoxButtons.OK, MessageBoxIcon.Information);
    public static void Error(string text, string title = "Tidak dapat dilanjutkan") => MessageBox.Show(Form.ActiveForm, text, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    public static string? Prompt(string title, string label, string value = "", bool multiline = false)
    {
        using var f = new Form { Text = title, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, BackColor = Theme.Page, ClientSize = new(480, multiline ? 360 : 150), Font = Theme.Body, AutoScaleMode = AutoScaleMode.Dpi };
        var t = new TextBox { Text = value, Multiline = multiline, AcceptsTab = multiline, AcceptsReturn = multiline, ScrollBars = multiline ? ScrollBars.Both : ScrollBars.None, WordWrap = !multiline, BorderStyle = BorderStyle.FixedSingle, Font = Theme.Body };
        var ok = Button("OK", () => f.DialogResult = DialogResult.OK, ButtonKind.Primary);
        var no = Button("Batal", () => f.DialogResult = DialogResult.Cancel);
        var body = Rows((0, Label(label)), (multiline ? -100 : 32, t), (48, Flow(ok, no)));
        body.Padding = new(16);
        f.Controls.Add(body);
        if (!multiline) f.AcceptButton = ok;
        f.CancelButton = no;
        return f.ShowDialog(Form.ActiveForm) == DialogResult.OK ? t.Text : null;
    }
}
