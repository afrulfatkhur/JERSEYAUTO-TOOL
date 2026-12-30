using System.Drawing.Drawing2D;

namespace JerseyAutoTool.App.Canvases;

/// <summary>Kanvas mm → layar dengan zoom roda mouse dan geser (tombol tengah/kanan).</summary>
internal abstract class MmCanvas : Control
{
    protected float Scale1 = 1; protected PointF Origin1;
    private Point _pan; private bool _user;
    protected abstract Box World { get; }
    protected MmCanvas()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Color.FromArgb(226, 222, 212); Dock = DockStyle.Fill; TabStop = true;
    }
    public void Fit()
    {
        _user = false; var w = World;
        if (w.Width <= 0 || w.Height <= 0 || Width < 20 || Height < 20) return;
        float pad = LogicalToDeviceUnits(24);
        Scale1 = (float)Math.Min((Width - 2 * pad) / w.Width, (Height - 2 * pad) / w.Height);
        if (Scale1 <= 0) Scale1 = 0.01f;
        Origin1 = new((float)((Width - w.Width * Scale1) / 2 - w.Left * Scale1), (float)((Height + w.Height * Scale1) / 2 + w.Bottom * Scale1));
        Invalidate();
    }
    protected PointF ToScreen(Pt p) => new(Origin1.X + (float)p.X * Scale1, Origin1.Y - (float)p.Y * Scale1);
    protected Pt ToWorld(Point p) => new((p.X - Origin1.X) / Scale1, (Origin1.Y - p.Y) / Scale1);
    protected RectangleF ToScreen(Box b) { var a = ToScreen(new Pt(b.Left, b.Top)); return new(a.X, a.Y, (float)b.Width * Scale1, (float)b.Height * Scale1); }
    protected GraphicsPath Path(Outline o)
    {
        var g = new GraphicsPath(FillMode.Winding);
        foreach (var p in o.Parts) g.AddPolygon(p.Select(ToScreen).ToArray());
        return g;
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); if (!_user) Fit(); }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        _user = true; float k = e.Delta > 0 ? 1.2f : 1 / 1.2f;
        if (Scale1 * k is < 0.005f or > 50f) return;
        Origin1 = new(e.X - (e.X - Origin1.X) * k, e.Y - (e.Y - Origin1.Y) * k); Scale1 *= k; Invalidate();
    }
    protected override void OnMouseDown(MouseEventArgs e) { Focus(); if (e.Button != MouseButtons.Left) _pan = e.Location; base.OnMouseDown(e); }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (e.Button is MouseButtons.Middle or MouseButtons.Right) { _user = true; Origin1 = new(Origin1.X + e.X - _pan.X, Origin1.Y + e.Y - _pan.Y); _pan = e.Location; Invalidate(); }
        base.OnMouseMove(e);
    }
    protected void Empty(Graphics g, string text) => TextRenderer.DrawText(g, text, Theme.Body, ClientRectangle, Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
}

/// <summary>Pratinjau layout. Objek dapat digeser, diputar dengan R, dan tabrakan langsung ditandai merah.</summary>
internal sealed class LayoutCanvas : MmCanvas
{
    private NestResult? _result; private int _sheet; private int _selected = -1; private Pt _grab; private bool _drag;
    private HashSet<int> _bad = [];
    public event Action? Changed;
    public event Action<int>? SelectedChanged;
    public Func<double, string> Format { get; set; } = v => v.ToString("0.#");
    public Func<NestItem, bool> IsLocked { get; set; } = _ => false;
    public NestResult? Result { get => _result; set { _result = value; _sheet = 0; _selected = -1; _bad = []; Fit(); } }
    public int Sheet { get => _sheet; set { _sheet = Math.Clamp(value, 0, Math.Max(0, (_result?.SheetCount ?? 1) - 1)); _selected = -1; Fit(); } }
    public bool HasViolations => _bad.Count > 0;
    protected override Box World => _result == null ? default : new(0, 0, _result.Machine.WidthMm, _result.Machine.MaxHeightMm);

    public void SelectItem(int id)
    {
        if (_result == null) return;
        int i = _result.Placements.ToList().FindIndex(p => p.Item.Id == id);
        if (i >= 0 && _result.Placements[i].Sheet != _sheet) Sheet = _result.Placements[i].Sheet;
        _selected = i; Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        if (_result == null) { Empty(g, "Pilih sumber objek lalu klik HITUNG LAYOUT.\nHasil nesting tampil di sini."); return; }
        var m = _result.Machine;
        var full = ToScreen(new Box(0, 0, m.WidthMm, m.MaxHeightMm));
        using var ink = new Pen(Theme.Ink, 2); using var thin = new Pen(Color.FromArgb(60, 60, 60), 1);
        g.FillRectangle(Brushes.White, full);
        if (_result.Stats.Count > _sheet)
        {
            // Bagian lembar yang belum terpakai diarsir.
            double used = _result.Stats[_sheet].UsedHeightMm;
            var free = _result.FillFromTop ? new Box(0, 0, m.WidthMm, m.MaxHeightMm - used) : new Box(0, used, m.WidthMm, m.MaxHeightMm);
            if (free.Height > 0) { using var h = new HatchBrush(HatchStyle.WideUpwardDiagonal, Color.FromArgb(226, 222, 212), Color.White); g.FillRectangle(h, ToScreen(free)); }
        }
        using (var dash = new Pen(Theme.Line, 1) { DashStyle = DashStyle.Dash }) { var r = ToScreen(new Box(m.MarginMm, m.MarginMm, m.WidthMm - m.MarginMm, m.MaxHeightMm - m.MarginMm)); g.DrawRectangle(dash, r.X, r.Y, r.Width, r.Height); }
        g.DrawRectangle(ink, full.X, full.Y, full.Width, full.Height);
        TextRenderer.DrawText(g, $"{Format(m.WidthMm)} × {Format(m.MaxHeightMm)}", Theme.Small, new Point((int)full.X, (int)full.Y - LogicalToDeviceUnits(17)), Theme.Muted);

        for (int i = 0; i < _result.Placements.Count; i++)
        {
            var p = _result.Placements[i];
            if (p.Sheet != _sheet) continue;
            using var path = Path(p.World);
            bool bad = _bad.Contains(p.Item.Id), sel = i == _selected;
            using var fill = new SolidBrush(bad ? Color.FromArgb(236, 150, 138) : sel ? Theme.Accent : p.AngleDegrees != 0 ? Color.FromArgb(205, 218, 226) : Color.FromArgb(222, 230, 212));
            g.FillPath(fill, path); g.DrawPath(sel ? ink : thin, path);
            var b = ToScreen(p.World.Bounds);
            if (b.Width > LogicalToDeviceUnits(54) && b.Height > LogicalToDeviceUnits(30))
            {
                var o = p.Item.Outline.Bounds;
                TextRenderer.DrawText(g, $"{p.Item.Label}\n{Format(o.Width)}×{Format(o.Height)}{(p.AngleDegrees != 0 ? $" putar {Num.Text(p.AngleDegrees)}°" : "")}", Theme.Small,
                    Rectangle.Round(b), Theme.Ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
            }
        }
    }

    private static bool Hit(Outline o, Pt p)
    {
        foreach (var poly in o.Parts)
        {
            bool inside = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
                if (poly[i].Y > p.Y != poly[j].Y > p.Y && p.X < (poly[j].X - poly[i].X) * (p.Y - poly[i].Y) / (poly[j].Y - poly[i].Y) + poly[i].X) inside = !inside;
            if (inside) return true;
        }
        return false;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (_result == null || e.Button != MouseButtons.Left) return;
        var w = ToWorld(e.Location);
        _selected = -1;
        for (int i = 0; i < _result.Placements.Count; i++) if (_result.Placements[i].Sheet == _sheet && Hit(_result.Placements[i].World, w)) _selected = i;
        _grab = w; _drag = false;
        if (_selected >= 0) SelectedChanged?.Invoke(_result.Placements[_selected].Item.Id);
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (e.Button != MouseButtons.Left || _selected < 0) return;
        var w = ToWorld(e.Location);
        if (!_drag && Math.Abs(w.X - _grab.X) * Scale1 < 3 && Math.Abs(w.Y - _grab.Y) * Scale1 < 3) return;
        _drag = true; Set(_result!.Placements[_selected].MoveBy(w.X - _grab.X, w.Y - _grab.Y)); _grab = w; Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (_drag) { _drag = false; Check(); } }
    protected override bool IsInputKey(Keys k) => (k & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(k);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_result == null) return;
        if (e.KeyCode == Keys.F) { Fit(); return; }
        if (_selected < 0) return;
        var p = _result.Placements[_selected]; double d = e.Shift ? 10 : 1;
        switch (e.KeyCode)
        {
            case Keys.R when IsLocked(p.Item): System.Media.SystemSounds.Beep.Play(); return;
            case Keys.R: Set(p.WithAngle(p.AngleDegrees + 90)); break;
            case Keys.Left: Set(p.MoveBy(-d, 0)); break;
            case Keys.Right: Set(p.MoveBy(d, 0)); break;
            case Keys.Up: Set(p.MoveBy(0, d)); break;
            case Keys.Down: Set(p.MoveBy(0, -d)); break;
            default: return;
        }
        Check();
    }

    private void Set(Placement p) { var l = _result!.Placements.ToList(); l[_selected] = p; _result = _result.Strategy.EndsWith("manual") ? new(_result.Machine, l, _result.Unplaced, _result.FillFromTop, _result.Strategy) : _result.Replace(l); }
    private void Check()
    {
        _bad = LayoutValidator.Check(_result!.Machine, _result.Placements).SelectMany(v => v.ItemB is { } b ? new[] { v.ItemA, b } : [v.ItemA]).ToHashSet();
        Changed?.Invoke(); Invalidate();
    }
}

/// <summary>Pratinjau kontur pola beserta kotak artwork sesuai kebijakan fit.</summary>
internal sealed class ClipCanvas : MmCanvas
{
    private Outline? _pattern; private Box _art; private string _caption = "";
    protected override Box World => _pattern == null ? default : _pattern.Bounds.Union(_art);
    public void Show(Outline? pattern, Box art, string caption) { _pattern = pattern; _art = art; _caption = caption; Fit(); Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        if (_pattern == null) { Empty(g, "Pilih satu baris pemetaan lalu klik PRATINJAU."); return; }
        using var path = Path(_pattern); var a = ToScreen(_art);
        using var outside = new HatchBrush(HatchStyle.LightUpwardDiagonal, Color.FromArgb(190, 184, 172), Color.FromArgb(232, 228, 219));
        g.FillRectangle(outside, a); g.FillPath(Brushes.White, path);
        g.SetClip(path); using (var on = new SolidBrush(Color.FromArgb(247, 214, 138))) g.FillRectangle(on, a); g.ResetClip();
        using var dash = new Pen(Theme.Muted, 1) { DashStyle = DashStyle.Dash }; g.DrawRectangle(dash, a.X, a.Y, a.Width, a.Height);
        using var ink = new Pen(Theme.Ink, 2); g.DrawPath(ink, path);
        TextRenderer.DrawText(g, _caption, Theme.Small, new Point(8, 8), Theme.Ink);
        TextRenderer.DrawText(g, "Kuning: artwork terlihat · Arsir: terpotong · Putih di dalam pola: tidak tertutup artwork", Theme.Small, new Point(8, Height - LogicalToDeviceUnits(22)), Theme.Muted);
    }
}

/// <summary>Pratinjau Nopung Generator dari rencana yang sama dengan yang dikirim ke CorelDRAW.</summary>
internal sealed class NopungCanvas : MmCanvas
{
    private readonly List<(GraphicsPath Path, Color Fill, Color Line, float LineMm)> _shapes = []; private Box _world; private string _empty = "";
    protected override Box World => _world;

    public void Show(GeneratedUnitPlan? plan, string empty)
    {
        foreach (var s in _shapes) s.Path.Dispose();
        _shapes.Clear(); _empty = empty; _world = default;
        foreach (var e in plan?.Elements ?? [])
        {
            var path = Glyphs(e.Text, e.Style, out float w0, out float h0);
            if (w0 <= 0 || h0 <= 0) { path.Dispose(); continue; }
            var (w, h) = NopungPlanner.SizeFor(e.Style, w0, h0);
            var c = NopungPlanner.CenterFor(e, w); var b = path.GetBounds();
            using var m = new Matrix();
            m.Translate((float)c.X, (float)c.Y); m.Scale((float)(w / b.Width), (float)(-h / b.Height)); m.Translate(-(b.X + b.Width / 2), -(b.Y + b.Height / 2));
            path.Transform(m);
            _shapes.Add((path, Color(e.Style.Fill), Color(e.Style.Outline), (float)e.Style.OutlineWidthMm));
            var box = new Box(c.X - w / 2, c.Y - h / 2, c.X + w / 2, c.Y + h / 2);
            _world = _world.Area > 0 ? _world.Union(box) : box;
        }
        Fit(); Invalidate();
    }

    private static Color Color(string hex) { try { return ColorTranslator.FromHtml(hex); } catch (Exception) { return System.Drawing.Color.Black; } }

    /// <summary>Path huruf dalam mm, dengan tinggi huruf "H" tepat sama dengan HeightMm.</summary>
    private static GraphicsPath Glyphs(string text, TextStyle s, out float w, out float h)
    {
        var fs = (s.Bold ? FontStyle.Bold : 0) | (s.Italic ? FontStyle.Italic : 0);
        FontFamily ff; try { ff = new(s.Font); } catch (ArgumentException) { ff = new(Theme.Body.FontFamily.Name); }
        using (ff)
        {
            if (!ff.IsStyleAvailable(fs)) fs = Enum.GetValues<FontStyle>().First(ff.IsStyleAvailable);
            using var cap = new GraphicsPath(); cap.AddString("H", ff, (int)fs, 100, PointF.Empty, StringFormat.GenericTypographic);
            float em = cap.GetBounds().Height > 0 ? 100 * (float)s.HeightMm / cap.GetBounds().Height : (float)s.HeightMm;
            var p = new GraphicsPath(FillMode.Winding);
            if (s.CharSpacing == 0) p.AddString(text, ff, (int)fs, em, PointF.Empty, StringFormat.GenericTypographic);
            else
            {
                float x = 0;
                foreach (char ch in text)
                {
                    using var one = new GraphicsPath(); one.AddString(ch.ToString(), ff, (int)fs, em, new PointF(x, 0), StringFormat.GenericTypographic);
                    if (one.PointCount > 0) { p.AddPath(one, false); x = one.GetBounds().Right; } else x += em * 0.3f;
                    x += em * 0.06f + em * 0.3f * (float)s.CharSpacing / 100;
                }
            }
            var b = p.GetBounds(); w = b.Width; h = b.Height;
            return p;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        if (_shapes.Count == 0) { Empty(g, _empty); return; }
        foreach (var (path, fill, line, mm) in _shapes)
        {
            using var p = (GraphicsPath)path.Clone(); using var m = new Matrix(Scale1, 0, 0, -Scale1, Origin1.X, Origin1.Y);
            p.Transform(m); p.FillMode = FillMode.Winding;
            using var b = new SolidBrush(fill); g.FillPath(b, p);
            if (mm > 0) { using var pen = new Pen(line, Math.Max(1, mm * Scale1)) { LineJoin = LineJoin.Round }; g.DrawPath(pen, p); }
        }
        TextRenderer.DrawText(g, $"{_world.Width / 10:0.0} × {_world.Height / 10:0.0} cm", Theme.Small, new Point(8, 8), Theme.Muted);
    }
}
