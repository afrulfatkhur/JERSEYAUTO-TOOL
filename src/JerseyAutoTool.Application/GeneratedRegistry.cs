using JerseyAutoTool.Core;

namespace JerseyAutoTool.Application;

public enum GeneratedKind { Jersey, Nopung, Clip }

/// <summary>Satu potongan/objek hasil generate yang bisa dinesting.</summary>
public sealed class GeneratedItem
{
    public GeneratedKind Kind { get; init; }
    public int Unit { get; init; }
    public string Label { get; init; } = "";
    public List<int> Ids { get; init; } = [];
    public bool LockRotation { get; init; }
    public bool IsGroup { get; init; }
    /// <summary>Kunci geometri template: potongan dengan kunci sama berbagi kontur sehingga pembacaan COM cukup sekali.</summary>
    public string? GeometryKey { get; init; }
    /// <summary>Sudut putar terhadap arah asli template, hasil layout yang sudah diterapkan.</summary>
    public double Angle { get; set; }
    /// <summary>Kotak terakhir yang diketahui. Bila berbeda dari dokumen, objek sudah diubah pengguna dan konturnya dibaca ulang.</summary>
    public Box? KnownBox { get; set; }
    /// <summary>Potongan sudah disebar oleh layout per potongan, jadi unitnya tidak lagi berkumpul.</summary>
    public bool Scattered { get; set; }
}

/// <summary>Daftar objek hasil generate yang masih hidup di dokumen aktif.</summary>
public sealed class GeneratedRegistry
{
    private readonly List<GeneratedItem> _items = [];
    private readonly object _gate = new();
    public event Action? Changed;

    public List<GeneratedItem> Items(GeneratedKind? kind = null) { lock (_gate) return _items.Where(i => kind == null || i.Kind == kind).ToList(); }
    public void Replace(GeneratedKind kind, IEnumerable<GeneratedItem> items, bool keepOld = false)
    {
        var list = items.ToList();
        lock (_gate) { if (!keepOld) _items.RemoveAll(i => i.Kind == kind); _items.AddRange(list); }
        Changed?.Invoke();
    }
    public void Clear() { lock (_gate) _items.Clear(); Changed?.Invoke(); }

    /// <summary>
    /// Membangun ulang daftar dari nama objek "JAT|…" di halaman aktif, mis. setelah aplikasi ditutup atau koneksi putus.
    /// </summary>
    public int Recover(ICorelDraw corel)
    {
        var found = new List<GeneratedItem>();
        foreach (var s in corel.ListGenerated())
        {
            var (name, angle) = JatNames.SplitAngle(s.Name);
            var p = name.Split('|');
            if (p.Length < 4 || p[0] != "JAT") continue;
            _ = int.TryParse(p[2], out int unit);
            GeneratedKind? kind = p[1] switch { "JERSEY" => GeneratedKind.Jersey, "NOPUNG" => GeneratedKind.Nopung, "CLIP" => GeneratedKind.Clip, _ => null };
            if (kind is { } k) found.Add(new() { Kind = k, Unit = unit, Label = p[^1], Ids = [s.Id], IsGroup = s.IsGroup, Angle = angle });
        }
        lock (_gate) { _items.Clear(); _items.AddRange(found); }
        Changed?.Invoke();
        return found.Count;
    }

    /// <summary>
    /// Menghapus hasil lama beserta bingkai layoutnya. Hanya menyentuh objek bernama "JAT|".
    /// Kegagalan per objek dilaporkan, tidak menggagalkan hasil baru yang sudah jadi.
    /// </summary>
    public int DeleteExisting(ICorelDraw corel, GeneratedKind kind, OperationReport? report = null)
    {
        int n = 0, failed = 0;
        var ids = Items(kind).SelectMany(i => i.Ids).ToHashSet();
        foreach (var s in corel.ListGenerated())
        {
            bool sheet = JatNames.IsSheet(s.Name, kind.ToString());
            if (!sheet && !ids.Contains(s.Id)) continue;
            try { corel.DeleteGenerated(s.Id); if (!sheet) n++; }
            catch (Exception ex) { failed++; Serilog.Log.Warning(ex, "Hasil lama {Name} tidak bisa dihapus", s.Name); }
        }
        if (failed > 0) report?.Warnings.Add($"{failed} objek hasil lama tidak bisa dihapus (mungkin layernya terkunci). Hapus manual agar tidak ikut tercetak.");
        Replace(kind, []);
        return n;
    }
}
