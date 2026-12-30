namespace JerseyAutoTool.Core;

public enum ShapeKind { Other, Rectangle, Ellipse, Curve, Polygon, Bitmap, Text, Group }

public sealed record CorelStatus(bool Connected, bool Simulated, string Version, string DocumentName, string DocumentPath, int PageCount, int SelectionCount, int ActivePage = 1)
{
    public static CorelStatus Disconnected { get; } = new(false, false, "", "", "", 0, 0);
    public bool HasDocument => DocumentName.Length > 0;
}

/// <summary>Salinan data sebuah objek CorelDRAW; tidak memegang referensi COM.</summary>
public sealed class ShapeInfo
{
    public int Id { get; init; }
    public string Name { get; init; } = "";
    public ShapeKind Kind { get; init; }
    public string Layer { get; init; } = "";
    public Box Bounds { get; init; }
    public string Text { get; init; } = "";
    public bool HasClosedCurve { get; init; }
    public bool HasFill { get; init; }
    public bool IsPowerClip { get; init; }
    public IReadOnlyList<ShapeInfo> Children { get; init; } = [];

    public IEnumerable<ShapeInfo> SelfAndDescendants() => Children.SelectMany(c => c.SelfAndDescendants()).Prepend(this);
    public string Caption => Name.Length > 0 ? Name : Text.Length > 0 ? $"\"{Text}\"" : $"{Kind} #{Id}";
}

public sealed record GeneratedShape(int Id, string Name, bool IsGroup);

public sealed class CorelException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Batas antara aplikasi dan CorelDRAW. Semua koordinat dalam milimeter, Y ke atas.
/// Implementasi: COM (nyata) dan simulasi (test/latihan).
/// </summary>
public interface ICorelDraw
{
    bool IsSimulated { get; }
    CorelStatus Connect(string preferredProgId);
    void Disconnect();
    CorelStatus GetStatus();

    IReadOnlyList<ShapeInfo> ReadSelection();
    /// <summary>Objek level teratas halaman aktif. deep=false tidak membaca isi Group (jauh lebih cepat).</summary>
    IReadOnlyList<ShapeInfo> ReadPage(bool deep = false);
    /// <summary>Objek beserta seluruh isinya; null bila sudah tidak ada.</summary>
    ShapeInfo? Read(int id);
    /// <summary>Data objek itu sendiri tanpa membaca isi Group.</summary>
    ShapeInfo? Peek(int id);
    /// <summary>Hanya kotak objek; null bila sudah tidak ada. Jauh lebih murah daripada Peek.</summary>
    Box? Bounds(int id);
    /// <summary>Kotak gabungan objek level teratas halaman aktif selain yang dikecualikan; null bila tidak ada.</summary>
    Box? PageBounds(IReadOnlySet<int> except);
    /// <summary>Id dan nama objek buatan aplikasi di halaman aktif, tanpa membaca hal lain.</summary>
    IReadOnlyList<GeneratedShape> ListGenerated();
    /// <summary>Id turunan menurut jalur indeks anak (mulai 1).</summary>
    int Descend(int id, IReadOnlyList<int> path);
    /// <summary>Kontur tertutup objek (rekursif untuk Group). Bitmap/objek tanpa kurva memakai kotaknya.</summary>
    Outline ReadOutline(int id);

    /// <summary>Menduplikasi ke level teratas layer tanpa mengubah objek asal.</summary>
    int Duplicate(int id);
    void Rename(int id, string name);
    void Move(int id, double dx, double dy);
    void Rotate(int id, double degrees, Pt pivot);
    void Resize(int id, double width, double height, Pt center);
    void MirrorHorizontal(int id);
    int Group(IReadOnlyList<int> ids, string name);
    /// <summary>Membongkar Group buatan aplikasi menjadi anggota-anggotanya.</summary>
    IReadOnlyList<int> UngroupGenerated(int id);
    /// <summary>Hanya objek yang dibuat aplikasi ini yang boleh dihapus; selain itu melempar kesalahan.</summary>
    void DeleteGenerated(int id);

    int CreateText(string text, TextStyle style, string name);
    void SetText(int id, string text);
    int CreateFrame(Box box, string name);
    int CreateCurve(Outline outline, string name);

    /// <summary>Memasukkan content ke dalam container (kontur tertutup).</summary>
    void PowerClip(int contentId, int containerId);
    /// <summary>Jumlah objek di dalam PowerClip; -1 bila bukan PowerClip.</summary>
    int PowerClipContentCount(int containerId);
    IReadOnlyList<int> ExtractPowerClip(int containerId);

    /// <summary>Menjalankan beberapa perintah sebagai satu langkah Undo.</summary>
    void Batch(string name, Action action);
    /// <summary>Membuka dokumen baru, menjalankan action, lalu menutupnya tanpa menyimpan. Dokumen pengguna tidak tersentuh.</summary>
    void WithTemporaryDocument(Action action);
}

/// <summary>Nama objek buatan aplikasi. Awalan ini juga menjadi pengaman penghapusan.</summary>
public static class JatNames
{
    public const string Prefix = "JAT|";
    public static bool IsGenerated(string? name) => name != null && name.StartsWith(Prefix, StringComparison.Ordinal);
    public static string Jersey(int unit, int piece, string label) => $"{Prefix}JERSEY|{unit:000}|{piece}|{Clean(label)}";
    public static string Nopung(int unit, string part) => $"{Prefix}NOPUNG|{unit:000}|{Clean(part)}";
    public static string Clip(PieceRole role, string? size, int patternId) => $"{Prefix}CLIP|{PieceRoles.Code(role)}|{size ?? "-"}|P{patternId}";
    public static string Copy(int index, string label) => $"{Prefix}COPY|{index:000}|0|{Clean(label)}";
    public static string Sheet(string source, int n) => $"{Prefix}SHEET|{source.ToUpperInvariant()}|{n}";
    public static bool IsSheet(string name, string source) => name.StartsWith($"{Prefix}SHEET|{source.ToUpperInvariant()}|", StringComparison.Ordinal);

    /// <summary>Sudut putar hasil layout disimpan di nama objek ("…|@90") agar arah asli tetap diketahui setelah aplikasi dibuka ulang.</summary>
    public static string WithAngle(string name, double angle) =>
        SplitAngle(name).Name + (angle == 0 ? "" : "|@" + angle.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture));
    public static (string Name, double Angle) SplitAngle(string name)
    {
        int i = name.LastIndexOf("|@", StringComparison.Ordinal);
        return i > 0 && double.TryParse(name[(i + 2)..], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double a) ? (name[..i], a) : (name, 0);
    }
    public static string Temp => Prefix + "TEMP";
    private static string Clean(string s) => s.Replace('|', '/');
}
