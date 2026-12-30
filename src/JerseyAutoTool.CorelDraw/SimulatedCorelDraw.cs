using JerseyAutoTool.Core;

namespace JerseyAutoTool.CorelDraw;

/// <summary>
/// CorelDRAW tiruan di memori untuk test otomatis dan mode Simulasi. Tidak menyentuh CorelDRAW asli;
/// keberhasilan di sini bukan bukti bahwa operasi COM sungguhan berhasil.
/// </summary>
public sealed class SimulatedCorelDraw : ICorelDraw
{
    public sealed class Node
    {
        public int Id; public string Name = ""; public ShapeKind Kind; public string Layer = "Layer 1";
        public Outline Shape = new([]); public string Text = ""; public bool Fill;
        public List<Node> Children = []; public Node? Parent; public List<Node> Clip = [];
        public Box Bounds => Kind == ShapeKind.Group ? Box.Of(Children.Select(c => c.Bounds)) : Shape.Bounds;
    }

    private List<Node> _page = [];
    private int _next = 100;
    private bool _connected;
    public string DocumentName { get; set; } = "Simulasi.cdr";
    public List<int> Selection { get; set; } = [];
    /// <summary>Untuk test: melempar kesalahan pada pemanggilan PowerClip ke-n (mulai 1).</summary>
    public int FailPowerClipAt { get; set; }
    /// <summary>Untuk test: PowerClip diam-diam tidak memasukkan isi, seperti kegagalan tanpa pesan.</summary>
    public bool SilentPowerClipFailure { get; set; }
    private int _clipCalls;

    public bool IsSimulated => true;
    public IReadOnlyList<Node> Page => _page;

    public CorelStatus Connect(string preferredProgId) { _connected = true; return GetStatus(); }
    public void Disconnect() => _connected = false;
    public CorelStatus GetStatus() => _connected ? new(true, true, "SIMULASI", DocumentName, "", 1, Selection.Count(id => Find(id) != null)) : throw new CorelException("Simulasi belum terhubung.");

    private static IEnumerable<Node> All(IEnumerable<Node> nodes) => nodes.SelectMany(n => All(n.Children).Prepend(n));
    private Node? Find(int id) => All(_page).FirstOrDefault(n => n.Id == id);
    private Node Need(int id) => Find(id) ?? throw new CorelException($"Objek #{id} tidak ditemukan di halaman aktif.");

    private static ShapeInfo Info(Node n, bool deep) => new()
    {
        Id = n.Id, Name = n.Name, Kind = n.Kind, Layer = n.Layer, Bounds = n.Bounds, Text = n.Text, HasFill = n.Fill, IsPowerClip = n.Clip.Count > 0,
        HasClosedCurve = n.Kind is ShapeKind.Curve or ShapeKind.Rectangle or ShapeKind.Ellipse or ShapeKind.Polygon,
        Children = deep ? n.Children.Select(c => Info(c, true)).ToList() : [],
    };

    public IReadOnlyList<ShapeInfo> ReadSelection() => Selection.Select(Find).Where(n => n != null).Select(n => Info(n!, true)).ToList();
    public IReadOnlyList<ShapeInfo> ReadPage(bool deep = false) => _page.Select(n => Info(n, deep)).ToList();
    public ShapeInfo? Read(int id) => Find(id) is { } n ? Info(n, true) : null;
    public ShapeInfo? Peek(int id) { ReadCount++; return Find(id) is { } n ? Info(n, false) : null; }

    /// <summary>Jumlah pembacaan objek, untuk menjaga agar operasi besar tidak kembali boros panggilan COM.</summary>
    public int ReadCount { get; private set; }
    public Box? Bounds(int id) { ReadCount++; return Find(id)?.Bounds; }
    public Box? PageBounds(IReadOnlySet<int> except)
    {
        var b = _page.Where(n => !except.Contains(n.Id)).Select(n => n.Bounds).ToList();
        return b.Count == 0 ? null : Box.Of(b);
    }

    public IReadOnlyList<GeneratedShape> ListGenerated() =>
        _page.Where(n => JatNames.IsGenerated(n.Name)).Select(n => new GeneratedShape(n.Id, n.Name, n.Kind == ShapeKind.Group)).ToList();

    public int Descend(int id, IReadOnlyList<int> path)
    {
        var n = Need(id);
        foreach (int i in path)
        {
            if (i > n.Children.Count) throw new CorelException("Susunan Group template berubah. Set ulang template.");
            n = n.Children[i - 1];
        }
        return n.Id;
    }

    public Outline ReadOutline(int id) => new(All([Need(id)]).SelectMany(n => n.Shape.Parts));

    private Node Copy(Node n, Node? parent = null)
    {
        var c = new Node { Id = ++_next, Name = n.Name, Kind = n.Kind, Layer = n.Layer, Shape = n.Shape, Text = n.Text, Fill = n.Fill, Parent = parent };
        c.Children = n.Children.Select(x => Copy(x, c)).ToList();
        c.Clip = n.Clip.Select(x => Copy(x)).ToList();
        return c;
    }

    public int Duplicate(int id) { var c = Copy(Need(id)); c.Name = JatNames.Temp; _page.Add(c); return c.Id; }
    public void Rename(int id, string name) => Need(id).Name = name;

    private static void Map(Node n, Func<Outline, Outline> f)
    {
        if (n.Shape.Parts.Count > 0) n.Shape = f(n.Shape);
        foreach (var c in n.Children.Concat(n.Clip)) Map(c, f);
    }

    public void Move(int id, double dx, double dy) => Map(Need(id), o => o.Translate(dx, dy));
    public void Rotate(int id, double degrees, Pt pivot) => Map(Need(id), o => o.Rotate(degrees, pivot));

    public void Resize(int id, double width, double height, Pt center)
    {
        var n = Need(id); var b = n.Bounds; double sx = width / b.Width, sy = height / b.Height;
        Map(n, o => new(o.Parts.Select(p => p.Select(q => new Pt(center.X + (q.X - b.Center.X) * sx, center.Y + (q.Y - b.Center.Y) * sy)).ToArray())));
    }

    public void MirrorHorizontal(int id)
    {
        var n = Need(id); double x = 2 * n.Bounds.Center.X;
        Map(n, o => new(o.Parts.Select(p => p.Select(q => new Pt(x - q.X, q.Y)).ToArray())));
    }

    public int Group(IReadOnlyList<int> ids, string name)
    {
        var items = ids.Select(Need).ToList();
        var g = new Node { Id = ++_next, Name = name, Kind = ShapeKind.Group, Children = items };
        foreach (var i in items) { _page.Remove(i); i.Parent = g; }
        _page.Add(g);
        return g.Id;
    }

    private Node NeedGenerated(int id)
    {
        var n = Need(id);
        return JatNames.IsGenerated(n.Name) ? n : throw new CorelException($"Objek \"{n.Name}\" bukan buatan aplikasi, sehingga tidak dihapus atau dibongkar.");
    }

    public IReadOnlyList<int> UngroupGenerated(int id)
    {
        var g = NeedGenerated(id);
        _page.Remove(g);
        foreach (var c in g.Children) { c.Parent = null; _page.Add(c); }
        return g.Children.Select(c => c.Id).ToList();
    }

    /// <summary>Untuk test: penghapusan berikutnya gagal sekali.</summary>
    public bool FailDeleteOnce { get; set; }
    public void DeleteGenerated(int id) { if (FailDeleteOnce) { FailDeleteOnce = false; throw new CorelException("terkunci"); } var n = NeedGenerated(id); if (n.Parent != null) n.Parent.Children.Remove(n); else _page.Remove(n); }

    /// <summary>Huruf disederhanakan menjadi blok selebar 0,62 × tinggi.</summary>
    private static Outline Letters(string text, double height, double spacing = 0)
    {
        double w = height * 0.62, step = w + height * 0.08 + spacing / 100 * w;
        return new(text.Select((c, i) => (c, i)).Where(x => x.c != ' ').SelectMany(x => Outline.FromBox(new(x.i * step, 0, x.i * step + w, height)).Parts));
    }

    public int CreateText(string text, TextStyle style, string name)
    {
        var n = new Node { Id = ++_next, Name = name, Kind = ShapeKind.Text, Text = text, Fill = true, Shape = Letters(text, style.HeightMm, style.CharSpacing) };
        _page.Add(n);
        return n.Id;
    }

    public void SetText(int id, string text)
    {
        var n = Need(id); var b = n.Bounds;
        n.Text = text; n.Shape = Letters(text, b.Height).Translate(b.Left, b.Bottom);
    }

    public int CreateFrame(Box box, string name) => Add(ShapeKind.Rectangle, name, Outline.FromBox(box));
    public int CreateCurve(Outline outline, string name) => Add(ShapeKind.Curve, name, outline);

    public void PowerClip(int contentId, int containerId)
    {
        if (++_clipCalls == FailPowerClipAt) throw new CorelException("PowerClip ditolak (simulasi kegagalan).");
        var c = Need(contentId); var box = Need(containerId);
        if (SilentPowerClipFailure) return;
        _page.Remove(c); c.Parent = null; box.Clip.Add(c);
    }

    public int PowerClipContentCount(int containerId) { int n = Need(containerId).Clip.Count; return n == 0 ? -1 : n; }

    public IReadOnlyList<int> ExtractPowerClip(int containerId)
    {
        var c = Need(containerId); var items = c.Clip.ToList();
        c.Clip.Clear(); _page.AddRange(items);
        return items.Select(i => i.Id).ToList();
    }

    public void Batch(string name, Action action) => action();

    public void WithTemporaryDocument(Action action)
    {
        var old = (_page, Selection); (_page, Selection) = ([], []);
        try { action(); } finally { (_page, Selection) = old; }
    }

    // ── Penyusun dokumen contoh ───────────────────────────────────────────

    public int Add(ShapeKind kind, string name, Outline outline, string text = "", string layer = "Layer 1", bool fill = false)
    {
        var n = new Node { Id = ++_next, Name = name, Kind = kind, Shape = outline, Text = text, Layer = layer, Fill = fill };
        _page.Add(n);
        return n.Id;
    }

    public int AddText(string text, double x, double y, double height, string name = "") => Add(ShapeKind.Text, name, Letters(text, height).Translate(x, y), text, fill: true);

    public static Outline Body(double w, double h, double neck)
    {
        List<Pt> o = [new(0, 0), new(w, 0), new(w, h * .6)];
        CurveFlattener.AppendBezier(o, o[^1], new(w * .85, h * .65), new(w * .85, h * .8), new(w * .95, h * .92), 0.3);
        o.Add(new(w * .66, h)); CurveFlattener.AppendBezier(o, o[^1], new(w * .6, h * neck), new(w * .4, h * neck), new(w * .34, h), 0.3);
        o.Add(new(w * .05, h * .92)); CurveFlattener.AppendBezier(o, o[^1], new(w * .15, h * .8), new(w * .15, h * .65), new(0, h * .6), 0.3);
        return new([[.. o]]);
    }

    public static Outline Sleeve(double w, double h)
    {
        List<Pt> o = [new(0, 0), new(w, 0), new(w * .97, h * .3)];
        CurveFlattener.AppendBezier(o, o[^1], new(w * .75, h * .4), new(w * .7, h), new(w * .5, h), 0.3);
        CurveFlattener.AppendBezier(o, o[^1], new(w * .3, h), new(w * .25, h * .4), new(w * .03, h * .3), 0.3);
        return new([[.. o]]);
    }

    /// <summary>Dokumen latihan: pola lengkap untuk semua ukuran (berlabel ukuran, nama dan nomor) serta artwork.</summary>
    public static SimulatedCorelDraw CreateDemo()
    {
        var c = new SimulatedCorelDraw();
        double y = 0;
        foreach (var size in SizeCatalog.All)
        {
            double k = size.IsChild ? 0.62 + 0.05 * size.Order : 0.86 + 0.045 * (size.Order - 4);
            double x = 0;
            foreach (var (name, shape) in new (string, Outline)[]
                     { ("POLA DEPAN", Body(520 * k, 720 * k, .8)), ("POLA BELAKANG", Body(520 * k, 740 * k, .94)), ("POLA LENGAN KIRI", Sleeve(400 * k, 230 * k)), ("POLA LENGAN KANAN", Sleeve(400 * k, 230 * k)) })
            {
                double w = shape.Bounds.Width, h = shape.Bounds.Height;
                var ids = new List<int> { c.Add(ShapeKind.Curve, name, shape.Translate(x, y)), c.AddText(size.Display, x + 20, y + 12, 8) };
                if (name.EndsWith("DEPAN")) ids.Add(c.AddText("00D", x + w * .42, y + h * .55, 60 * k));
                if (name.EndsWith("BELAKANG")) { ids.Add(c.AddText("NAMAB", x + w * .3, y + h * .72, 45 * k)); ids.Add(c.AddText("00B", x + w * .27, y + h * .36, 170 * k)); }
                c.Group(ids, $"{name} {size.Display}");
                x += w + 40;
            }
            y -= 740 * k * 1.1 + 60;
        }
        c.Add(ShapeKind.Bitmap, "ARTWORK DEPAN", Outline.FromBox(new(-900, 0, -400, 750)), layer: "ARTWORK", fill: true);
        c.Add(ShapeKind.Bitmap, "ARTWORK BELAKANG", Outline.FromBox(new(-900, -900, -400, -150)), layer: "ARTWORK", fill: true);
        c.Add(ShapeKind.Bitmap, "ARTWORK LENGAN", Outline.FromBox(new(-900, -1300, -450, -1000)), layer: "ARTWORK", fill: true);
        c.Selection = c._page.Select(n => n.Id).ToList();
        return c;
    }
}
