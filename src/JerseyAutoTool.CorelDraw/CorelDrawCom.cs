using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using JerseyAutoTool.Core;
using Microsoft.CSharp.RuntimeBinder;
using Serilog;

namespace JerseyAutoTool.CorelDraw;

/// <summary>
/// Adapter COM CorelDRAW dengan late binding, sehingga satu program bekerja untuk CorelDRAW 2024 (v25) hingga 2026 (v27)
/// tanpa interop assembly khusus versi. Harus dipakai dari satu thread STA (lihat CorelSession).
/// Satuan dokumen untuk makro (Document.Unit) diset ke milimeter selama terhubung; satuan penggaris pengguna tidak berubah.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class CorelDrawCom : ICorelDraw
{
    // Nilai enum VGCore yang dipakai.
    private const int CdrMillimeter = 3, CdrFlipHorizontal = 1, CdrFalse = 0, CdrCurveSegment = 1, CdrNoFill = 0;
    private static readonly Dictionary<int, ShapeKind> Kinds = new()
    {
        [1] = ShapeKind.Rectangle, [2] = ShapeKind.Ellipse, [3] = ShapeKind.Curve, [4] = ShapeKind.Polygon,
        [5] = ShapeKind.Bitmap, [6] = ShapeKind.Text, [7] = ShapeKind.Group,
    };
    private const int CdrGuideline = 9;

    private dynamic? _app;
    private readonly Dictionary<int, object> _shapes = [];
    private readonly Dictionary<string, double> _capHeights = [];
    private string _docKey = "";
    private int _page;
    /// <summary>Satuan makro asli tiap dokumen yang pernah disentuh, dikembalikan saat koneksi diputus.</summary>
    private readonly Dictionary<string, int> _oldUnits = [];
    private int _batchDepth;
    private object? _batchDoc;
    private bool? _fastBounds;

    public bool IsSimulated => false;

    // ── Koneksi ───────────────────────────────────────────────────────────

    public static IReadOnlyList<(string ProgId, string Name)> KnownVersions { get; } =
        [("CorelDRAW.Application.25", "CorelDRAW 2024"), ("CorelDRAW.Application.26", "CorelDRAW 2025"), ("CorelDRAW.Application.27", "CorelDRAW 2026")];

    public static IEnumerable<string> InstalledProgIds() => KnownVersions.Select(v => v.ProgId).Where(p => Type.GetTypeFromProgID(p) != null);

    /// <summary>Versi mayor CorelDRAW yang sedang berjalan.</summary>
    private static int? RunningMajor()
    {
        foreach (var p in Process.GetProcessesByName("CorelDRW"))
            using (p)
            {
                try { return p.MainModule?.FileVersionInfo.FileMajorPart; }
                catch (Exception ex) { Log.Debug(ex, "Versi proses CorelDRW tidak terbaca"); return 0; }
            }
        return null;
    }

    public CorelStatus Connect(string preferredProgId)
    {
        int? major = RunningMajor();
        if (major == null) throw new CorelException("CorelDRAW belum berjalan. Buka CorelDRAW dan dokumen produksi terlebih dahulu, lalu klik Hubungkan.");
        var ids = new List<string>();
        if (preferredProgId.Length > 0) ids.Add(preferredProgId);
        if (major > 0) ids.Add("CorelDRAW.Application." + major);
        ids.Add("CorelDRAW.Application");

        MessageFilter.Register();
        var errors = new List<string>();
        foreach (var id in ids.Distinct())
        {
            var type = Type.GetTypeFromProgID(id);
            if (type == null) { errors.Add($"{id}: tidak terdaftar"); continue; }
            try
            {
                // CorelDRAW adalah server satu-instance: CreateInstance pada versi yang sedang berjalan mengembalikan instance itu.
                _app = GetActive(type.GUID) ?? Activator.CreateInstance(type);
                var s = GetStatus();
                Log.Information("COM CorelDRAW {ProgId} versi {Version}", id, s.Version);
                return s;
            }
            catch (Exception ex) { errors.Add($"{id}: {ex.Message}"); Log.Warning(ex, "Gagal menghubungkan {ProgId}", id); _app = null; }
        }
        MessageFilter.Revoke();
        throw new CorelException("Tidak bisa terhubung ke CorelDRAW." + Environment.NewLine + string.Join(Environment.NewLine, errors)
            + Environment.NewLine + "Pastikan CorelDRAW dan aplikasi ini dijalankan dengan hak akses yang sama (keduanya biasa atau keduanya Administrator).");
    }

    public void Disconnect()
    {
        if (_app != null)
        {
            try
            {
                dynamic docs = _app.Documents;
                for (int i = 1; i <= (int)docs.Count; i++)
                {
                    dynamic doc = docs.Item(i);
                    if (_oldUnits.TryGetValue(DocKey(doc), out int unit)) doc.Unit = unit;
                }
            }
            catch (Exception ex) when (IsCom(ex)) { Log.Debug(ex, "Satuan dokumen tidak dapat dikembalikan"); }
        }
        _shapes.Clear(); _capHeights.Clear(); _docKey = ""; _oldUnits.Clear();
        object? app = _app;
        _app = null;
        // Hanya melepas referensi milik aplikasi ini; CorelDRAW tetap berjalan.
        if (app != null && Marshal.IsComObject(app)) Marshal.ReleaseComObject(app);
        MessageFilter.Revoke();
        GC.Collect(); GC.WaitForPendingFinalizers();
    }

    private static bool IsCom(Exception ex) => ex is COMException or InvalidComObjectException or RuntimeBinderException or MissingMethodException or ArgumentException or InvalidCastException;

    private dynamic App => _app ?? throw new CorelException("CorelDRAW belum terhubung.");

    private dynamic Doc
    {
        get
        {
            // Selama satu batch dokumennya tetap, jadi tidak ditanyakan ulang untuk setiap objek.
            if (_batchDoc != null) return _batchDoc;
            dynamic d = App.ActiveDocument ?? throw new CorelException("Tidak ada dokumen aktif di CorelDRAW.");
            string key = DocKey(d);
            int page = (int)d.ActivePage.Index;
            // Referensi objek dari dokumen atau halaman lain tidak boleh terpakai di halaman ini.
            if (key != _docKey || page != _page) { _shapes.Clear(); _docKey = key; _page = page; }
            int unit = (int)d.Unit;
            if (unit != CdrMillimeter) { _oldUnits.TryAdd(key, unit); d.Unit = CdrMillimeter; }
            return d;
        }
    }

    private static string DocKey(dynamic d) => $"{(string)d.FullFileName}|{(string)d.Name}";

    public CorelStatus GetStatus()
    {
        dynamic app = App;
        // CorelDRAW menuliskan "Version 25.x"; hanya angkanya yang dipakai.
        string version = new string($"{app.Version}".SkipWhile(c => !char.IsDigit(c)).ToArray());
        dynamic? d = app.ActiveDocument;
        if (d == null) return new(true, false, version, "", "", 0, 0);
        dynamic doc = Doc;
        return new(true, false, version, (string)doc.Name, (string)doc.FullFileName, (int)doc.Pages.Count, (int)app.ActiveSelectionRange.Count, (int)doc.ActivePage.Index);
    }

    // ── Membaca ───────────────────────────────────────────────────────────

    private int Track(dynamic shape)
    {
        int id = (int)shape.StaticID;
        _shapes[id] = (object)shape;
        return id;
    }

    private dynamic? Find(int id)
    {
        dynamic doc = Doc;
        if (_shapes.TryGetValue(id, out var cached))
        {
            try { if ((int)((dynamic)cached!).StaticID == id) return cached; }
            catch (Exception ex) when (IsCom(ex)) { Log.Debug("Referensi objek {Id} kedaluwarsa: {Message}", id, ex.Message); }
            _shapes.Remove(id);
        }
        object? found = doc.ActivePage.Shapes.FindShape(StaticID: id);
        if (found == null || (int)((dynamic)found).StaticID != id) return null;
        _shapes[id] = found;
        return found;
    }

    private dynamic Need(int id) => Find(id) ?? throw new CorelException($"Objek #{id} tidak ditemukan di halaman aktif.");

    /// <summary>
    /// Satu panggilan GetBoundingBox menggantikan empat properti; CorelDRAW menghitung ulang kotak Group besar pada tiap properti.
    /// Pada pemakaian pertama hasilnya dicocokkan dengan cara lama; bila berbeda atau gagal, cara lama yang dipakai seterusnya.
    /// </summary>
    private Box BoundsOf(dynamic s)
    {
        if (_fastBounds == false) return SlowBounds(s);
        try
        {
            double x = 0, y = 0, w = 0, h = 0;
            s.GetBoundingBox(ref x, ref y, ref w, ref h, false);
            var box = new Box(x, y, x + w, y + h);
            if (_fastBounds == true) return box;
            Box slow = SlowBounds(s);
            _fastBounds = box.Near(slow, 0.001);
            if (_fastBounds == false) Log.Information("GetBoundingBox berbeda dari properti objek, memakai cara lama");
            return slow;
        }
        catch (Exception ex) when (IsCom(ex) && _fastBounds == null)
        {
            Log.Information("GetBoundingBox tidak tersedia, memakai cara lama: {Message}", ex.Message);
            _fastBounds = false;
            return SlowBounds(s);
        }
    }

    private static Box SlowBounds(dynamic s)
    {
        double l = (double)s.LeftX, b = (double)s.BottomY;
        return new(l, b, l + (double)s.SizeWidth, b + (double)s.SizeHeight);
    }

    private ShapeInfo Info(dynamic s, bool deep)
    {
        int type = (int)s.Type;
        var kind = Kinds.GetValueOrDefault(type, ShapeKind.Other);
        var children = new List<ShapeInfo>();
        if (deep && kind == ShapeKind.Group)
        {
            int n = (int)s.Shapes.Count;
            for (int i = 1; i <= n; i++) children.Add(Info(s.Shapes.Item(i), true));
        }
        string text = "";
        if (kind == ShapeKind.Text) text = (string)s.Text.Story.Text ?? "";
        bool closed = kind is ShapeKind.Rectangle or ShapeKind.Ellipse or ShapeKind.Polygon;
        if (kind == ShapeKind.Curve)
        {
            dynamic subs = s.Curve.SubPaths;
            int n = (int)subs.Count;
            for (int i = 1; i <= n && !closed; i++) closed = (bool)subs.Item(i).Closed;
        }
        bool fill = false, clip = false;
        if (kind is not (ShapeKind.Group or ShapeKind.Text or ShapeKind.Bitmap or ShapeKind.Other))
        {
            fill = (int)s.Fill.Type != CdrNoFill;
            clip = s.PowerClip != null;
        }
        return new()
        {
            Id = Track(s), Name = (string)s.Name ?? "", Kind = kind, Layer = LayerName(s), Bounds = BoundsOf(s),
            Text = text.TrimEnd('\r', '\n'), HasClosedCurve = closed, HasFill = fill, IsPowerClip = clip, Children = children,
        };
    }

    private static string LayerName(dynamic s)
    {
        dynamic? layer = s.Layer;
        return layer == null ? "" : (string)layer.Name ?? "";
    }

    public IReadOnlyList<ShapeInfo> ReadSelection()
    {
        _ = Doc;
        dynamic range = App.ActiveSelectionRange;
        int n = (int)range.Count;
        var list = new List<ShapeInfo>(n);
        for (int i = 1; i <= n; i++) list.Add(Info(range.Item(i), true));
        // Sebagian file CDR memuat beberapa objek dengan StaticID sama; tanpa Id unik, objek yang salah bisa terambil.
        var twin = list.SelectMany(x => x.SelfAndDescendants()).GroupBy(x => x.Id).FirstOrDefault(g => g.Count() > 1);
        if (twin != null)
            throw new CorelException($"Dokumen ini memuat {twin.Count()} objek dengan Id internal yang sama ({string.Join(", ", twin.Select(x => x.Caption).Take(4))}). "
                + "Salin semua objek ke dokumen baru (Ctrl+A, Ctrl+C, Ctrl+N, Ctrl+V), lalu ulangi dari dokumen baru itu.");
        return list;
    }

    public IReadOnlyList<ShapeInfo> ReadPage(bool deep = false)
    {
        dynamic shapes = Doc.ActivePage.Shapes;
        int n = (int)shapes.Count;
        var list = new List<ShapeInfo>(n);
        for (int i = 1; i <= n; i++)
        {
            dynamic s = shapes.Item(i);
            if ((int)s.Type != CdrGuideline) list.Add(Info(s, deep));
        }
        return list;
    }

    public ShapeInfo? Read(int id) { dynamic? s = Find(id); return s == null ? null : (ShapeInfo)Info(s, true); }
    public ShapeInfo? Peek(int id) { dynamic? s = Find(id); return s == null ? null : (ShapeInfo)Info(s, false); }

    public Box? Bounds(int id) { dynamic? s = Find(id); return s == null ? null : (Box)BoundsOf(s); }

    public Box? PageBounds(IReadOnlySet<int> except)
    {
        dynamic shapes = Doc.ActivePage.Shapes;
        int n = (int)shapes.Count;
        Box? all = null;
        for (int i = 1; i <= n; i++)
        {
            dynamic s = shapes.Item(i);
            if (except.Contains((int)s.StaticID) || (int)s.Type == CdrGuideline) continue;
            Box b = BoundsOf(s);
            all = all is { } a ? a.Union(b) : b;
        }
        return all;
    }

    public IReadOnlyList<GeneratedShape> ListGenerated()
    {
        dynamic shapes = Doc.ActivePage.Shapes;
        int n = (int)shapes.Count;
        var list = new List<GeneratedShape>();
        for (int i = 1; i <= n; i++)
        {
            dynamic s = shapes.Item(i);
            string name = (string)s.Name ?? "";
            if (JatNames.IsGenerated(name)) list.Add(new(Track(s), name, (int)s.Type == 7));
        }
        return list;
    }

    public int Descend(int id, IReadOnlyList<int> path)
    {
        dynamic s = Need(id);
        foreach (int i in path)
        {
            if ((int)s.Type != 7 || i > (int)s.Shapes.Count) throw new CorelException("Susunan Group template berubah. Set ulang template.");
            s = s.Shapes.Item(i);
        }
        return Track(s);
    }

    public Outline ReadOutline(int id)
    {
        var parts = new List<Pt[]>();
        Collect(Need(id), parts);
        return new(parts);
    }

    private void Collect(dynamic s, List<Pt[]> parts)
    {
        int type = (int)s.Type;
        if (type == 7)
        {
            var children = new List<(object Shape, Box Box)>();
            int n = (int)s.Shapes.Count;
            for (int i = 1; i <= n; i++) { dynamic c = s.Shapes.Item(i); children.Add((c, BoundsOf(c))); }
            // Dari terbesar: isi yang seluruhnya di dalam kontur yang sudah terbaca tidak perlu dibaca lagi.
            foreach (var (child, box) in children.OrderByDescending(c => c.Box.Area))
                if (!new Outline(parts).ContainsBox(box)) Collect(child, parts);
            return;
        }
        Box bounds = BoundsOf(s);
        if (type != 5)
        {
            try
            {
                dynamic? curve = type == 3 ? s.Curve : s.DisplayCurve;
                if (curve != null)
                {
                    int before = parts.Count;
                    ReadCurve(curve, parts);
                    if (parts.Count > before) return;
                }
            }
            catch (Exception ex) when (IsCom(ex)) { Log.Warning(ex, "Kontur objek tipe {Type} tidak terbaca, memakai kotaknya", type); }
        }
        if (bounds.Area > 0) parts.AddRange(Outline.FromBox(bounds).Parts);
    }

    private static void ReadCurve(dynamic curve, List<Pt[]> parts)
    {
        dynamic subs = curve.SubPaths;
        int n = (int)subs.Count;
        for (int i = 1; i <= n; i++)
        {
            dynamic sub = subs.Item(i);
            if (!(bool)sub.Closed) continue;
            dynamic start = sub.StartNode;
            var pts = new List<Pt> { new((double)start.PositionX, (double)start.PositionY) };
            dynamic segs = sub.Segments;
            int m = (int)segs.Count;
            for (int k = 1; k <= m; k++)
            {
                dynamic seg = segs.Item(k);
                dynamic end = seg.EndNode;
                var p = new Pt((double)end.PositionX, (double)end.PositionY);
                if ((int)seg.Type == CdrCurveSegment)
                    CurveFlattener.AppendBezier(pts, pts[^1], new((double)seg.StartingControlPointX, (double)seg.StartingControlPointY),
                        new((double)seg.EndingControlPointX, (double)seg.EndingControlPointY), p);
                else pts.Add(p);
            }
            if (pts.Count > 1 && Math.Abs(pts[0].X - pts[^1].X) < 1e-4 && Math.Abs(pts[0].Y - pts[^1].Y) < 1e-4) pts.RemoveAt(pts.Count - 1);
            if (pts.Count >= 3) parts.Add([.. pts]);
        }
    }

    // ── Mengubah ──────────────────────────────────────────────────────────

    public int Duplicate(int id)
    {
        dynamic s = Need(id);
        Box from = BoundsOf(s);
        // Anggota Group disalin ke layer agar Group asli tidak bertambah isinya.
        dynamic d = s.ParentGroup == null ? s.Duplicate(0, 0) : s.CopyToLayer(Doc.ActiveLayer);
        int copy = Track(d);
        if (copy == id) throw new CorelException("CorelDRAW tidak membuat salinan objek.");
        d.Name = JatNames.Temp;
        if (d.ParentGroup != null) { d.Delete(); throw new CorelException("Objek di dalam Group tidak dapat disalin keluar. Lepaskan dari Group (Ctrl+U) lalu ulangi."); }
        Box to = BoundsOf(d);
        if (!to.Near(from, 0.001)) d.Move(from.Left - to.Left, from.Bottom - to.Bottom);
        return copy;
    }

    public void Rename(int id, string name) => Need(id).Name = name;
    public void Move(int id, double dx, double dy) => Need(id).Move(dx, dy);
    public void Rotate(int id, double degrees, Pt pivot) => Need(id).RotateEx(degrees, pivot.X, pivot.Y);
    public void MirrorHorizontal(int id) => Need(id).Flip(CdrFlipHorizontal);

    public void Resize(int id, double width, double height, Pt center)
    {
        dynamic s = Need(id);
        if (Math.Abs((double)s.SizeWidth - width) > 1e-4 || Math.Abs((double)s.SizeHeight - height) > 1e-4) s.SetSize(width, height);
        Box b = BoundsOf(s);
        s.Move(center.X - b.Center.X, center.Y - b.Center.Y);
    }

    public int Group(IReadOnlyList<int> ids, string name)
    {
        dynamic range = NewRange();
        foreach (int id in ids) range.Add(Need(id));
        dynamic g = range.Group();
        g.Name = name;
        return Track(g);
    }

    private dynamic NewRange()
    {
        try { return App.CreateShapeRange(); }
        catch (Exception ex) when (IsCom(ex)) { Log.Debug("Application.CreateShapeRange tidak tersedia: {Message}", ex.Message); return Doc.CreateShapeRange(); }
    }

    private dynamic NeedGenerated(int id)
    {
        dynamic s = Need(id);
        if (!JatNames.IsGenerated((string)s.Name)) throw new CorelException($"Objek \"{(string)s.Name}\" bukan buatan aplikasi, sehingga tidak dihapus atau dibongkar.");
        return s;
    }

    public IReadOnlyList<int> UngroupGenerated(int id)
    {
        dynamic range = NeedGenerated(id).UngroupEx();
        _shapes.Remove(id);
        return Ids(range);
    }

    private List<int> Ids(dynamic range)
    {
        var ids = new List<int>();
        int n = (int)range.Count;
        for (int i = 1; i <= n; i++) ids.Add(Track(range.Item(i)));
        return ids;
    }

    public void DeleteGenerated(int id) { NeedGenerated(id).Delete(); _shapes.Remove(id); }

    private static (int R, int G, int B) Rgb(string hex)
    {
        int v = int.Parse(hex.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return (v >> 16 & 255, v >> 8 & 255, v & 255);
    }

    private dynamic EditableLayer()
    {
        dynamic layer = Doc.ActiveLayer;
        if (!(bool)layer.Editable) throw new CorelException($"Layer \"{(string)layer.Name}\" terkunci. Buka kuncinya atau pilih layer lain.");
        return layer;
    }

    public int CreateText(string text, TextStyle style, string name)
    {
        dynamic layer = EditableLayer();
        string key = $"{style.Font}|{style.Bold}|{style.Italic}";
        if (!_capHeights.TryGetValue(key, out double cap))
        {
            // Mengukur huruf kapital "H" pada 100 pt agar tinggi huruf yang diminta (mm) tepat untuk font apa pun.
            dynamic probe = layer.CreateArtisticText(0, 0, "H");
            probe.Name = JatNames.Temp;
            Font(probe, style, 100);
            cap = (double)probe.SizeHeight;
            probe.Delete();
            if (cap <= 0) throw new CorelException($"Font \"{style.Font}\" tidak dapat diukur.");
            _capHeights[key] = cap;
        }
        dynamic s = layer.CreateArtisticText(0, 0, text);
        int id = Track(s);
        s.Name = name;
        try
        {
            Font(s, style, 100 * style.HeightMm / cap);
            if (style.CharSpacing != 0) s.Text.Story.CharSpacing = (float)style.CharSpacing;
            var (r, g, b) = Rgb(style.Fill);
            s.Fill.UniformColor.RGBAssign(r, g, b);
            if (style.OutlineWidthMm > 0)
            {
                s.Outline.Width = style.OutlineWidthMm;
                (r, g, b) = Rgb(style.Outline);
                s.Outline.Color.RGBAssign(r, g, b);
            }
            else s.Outline.SetNoOutline();
        }
        catch { s.Delete(); _shapes.Remove(id); throw; }
        return id;
    }

    private static void Font(dynamic shape, TextStyle style, double points)
    {
        dynamic story = shape.Text.Story;
        story.Font = style.Font;
        story.Size = (float)points;
        story.Bold = style.Bold;
        story.Italic = style.Italic;
    }

    public void SetText(int id, string text) => Need(id).Text.Story.Text = text;

    public int CreateFrame(Box box, string name)
    {
        dynamic s = EditableLayer().CreateRectangle2(box.Left, box.Bottom, box.Width, box.Height);
        s.Name = name;
        s.Fill.ApplyNoFill();
        s.Outline.Width = 0.2;
        s.OrderToBack();
        return Track(s);
    }

    public int CreateCurve(Outline outline, string name)
    {
        dynamic layer = EditableLayer();
        dynamic curve = App.CreateCurve(Doc);
        foreach (var part in outline.Parts)
        {
            dynamic sub = curve.CreateSubPath(part[0].X, part[0].Y);
            foreach (var p in part.Skip(1)) sub.AppendLineSegment(p.X, p.Y);
            sub.Closed = true;
        }
        dynamic s = layer.CreateCurve(curve);
        s.Name = name;
        return Track(s);
    }

    public void PowerClip(int contentId, int containerId) => Need(contentId).AddToPowerClip(Need(containerId), CdrFalse);

    public int PowerClipContentCount(int containerId)
    {
        dynamic? clip = Need(containerId).PowerClip;
        return clip == null ? -1 : (int)clip.Shapes.Count;
    }

    public IReadOnlyList<int> ExtractPowerClip(int containerId)
    {
        dynamic clip = Need(containerId).PowerClip ?? throw new CorelException("Objek bukan PowerClip.");
        return Ids(clip.ExtractShapes());
    }

    public void Batch(string name, Action action)
    {
        if (_batchDepth > 0) { action(); return; }
        dynamic app = App, doc = Doc;
        dynamic selection = app.ActiveSelectionRange;
        bool hadSelection = (int)selection.Count > 0;
        doc.BeginCommandGroup(name);
        _batchDepth++;
        _batchDoc = (object)doc;
        try
        {
            app.Optimization = true;
            app.EventsEnabled = false;
            // Objek yang sedang terpilih membuat CorelDRAW memperbarui seleksi pada setiap perubahan.
            Safely(() => doc.PreserveSelection = false);
            Safely(() => doc.ClearSelection());
            action();
        }
        finally
        {
            // EndCommandGroup wajib dipanggil; bila tidak, daftar Undo CorelDRAW rusak.
            _batchDepth--;
            _batchDoc = null;
            Safely(() => doc.PreserveSelection = true);
            Safely(() => app.EventsEnabled = true);
            Safely(() => app.Optimization = false);
            Safely(() => doc.EndCommandGroup());
            if (hadSelection) Safely(() => selection.CreateSelection());
            Safely(() => app.Refresh());
        }

        static void Safely(Action a) { try { a(); } catch (Exception ex) when (IsCom(ex)) { Log.Warning(ex, "Pemulihan status CorelDRAW"); } }
    }

    public void WithTemporaryDocument(Action action)
    {
        dynamic app = App;
        dynamic? previous = app.ActiveDocument;
        dynamic temp = app.CreateDocument();
        _shapes.Clear();
        try { action(); }
        finally
        {
            _shapes.Clear(); _docKey = "";
            temp.Dirty = false;
            temp.Close();
            if (previous != null) previous.Activate();
        }
    }

    // ── Interop ───────────────────────────────────────────────────────────

    [DllImport("oleaut32.dll")] private static extern int GetActiveObject(ref Guid clsid, IntPtr reserved, [MarshalAs(UnmanagedType.IUnknown)] out object? obj);
    private static object? GetActive(Guid clsid) => GetActiveObject(ref clsid, IntPtr.Zero, out var o) == 0 ? o : null;

    /// <summary>Mencoba ulang otomatis saat CorelDRAW sedang sibuk (mis. dialog terbuka) alih-alih langsung gagal.</summary>
    [ComImport, Guid("00000016-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IOleMessageFilter
    {
        [PreserveSig] int HandleInComingCall(int callType, IntPtr caller, int tickCount, IntPtr info);
        [PreserveSig] int RetryRejectedCall(IntPtr callee, int tickCount, int rejectType);
        [PreserveSig] int MessagePending(IntPtr callee, int tickCount, int pendingType);
    }

    private sealed class MessageFilter : IOleMessageFilter
    {
        [DllImport("ole32.dll")] private static extern int CoRegisterMessageFilter(IOleMessageFilter? filter, out IOleMessageFilter? old);
        public static void Register() => CoRegisterMessageFilter(new MessageFilter(), out _);
        public static void Revoke() => CoRegisterMessageFilter(null, out _);
        public int HandleInComingCall(int callType, IntPtr caller, int tickCount, IntPtr info) => 0;
        public int RetryRejectedCall(IntPtr callee, int tickCount, int rejectType) => rejectType == 2 && tickCount < 30000 ? (tickCount < 1000 ? 1 : 200) : -1;
        public int MessagePending(IntPtr callee, int tickCount, int pendingType) => 2;
    }
}
