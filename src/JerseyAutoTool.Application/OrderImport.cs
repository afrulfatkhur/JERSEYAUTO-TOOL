using System.Globalization;
using JerseyAutoTool.Core;

namespace JerseyAutoTool.Application;

public enum OrderField { Name, Number, Size, Quantity, Design, Group }

/// <summary>Indeks kolom (mulai 0) untuk tiap data; -1 = tidak ada. HeaderRow -1 = file tanpa judul kolom.</summary>
public sealed class ColumnMap
{
    public int HeaderRow { get; set; } = -1;
    public Dictionary<OrderField, int> Columns { get; set; } = Enum.GetValues<OrderField>().ToDictionary(f => f, _ => -1);
    public int this[OrderField f] { get => Columns.GetValueOrDefault(f, -1); set => Columns[f] = value; }
    /// <summary>Kolom "No" berisi 1, 2, 3, … dianggap nomor urut dan tidak dipakai sebagai nomor punggung.</summary>
    public bool IndexColumnSkipped { get; set; }
    public bool IsUsable => this[OrderField.Size] >= 0 || this[OrderField.Name] >= 0 || this[OrderField.Number] >= 0;
}

public static class OrderImport
{
    private static readonly Dictionary<OrderField, string[]> Headers = new()
    {
        [OrderField.Name] = ["NAMA", "NAME", "NAMA PUNGGUNG", "NAMA PEMAIN", "PLAYER"],
        [OrderField.Number] = ["NOPUNG", "NO PUNGGUNG", "NOMOR PUNGGUNG", "PUNGGUNG", "NOMOR", "NUMBER", "NO", "NOMER"],
        [OrderField.Size] = ["SIZE", "UKURAN", "SZ"],
        [OrderField.Quantity] = ["QTY", "JUMLAH", "QUANTITY", "PCS", "JML"],
        [OrderField.Design] = ["DESIGN", "DESAIN", "MOTIF", "MODEL"],
        [OrderField.Group] = ["GROUP", "GRUP", "TIM", "TEAM", "KELOMPOK"],
    };

    public static ColumnMap Detect(IReadOnlyList<string[]> rows)
    {
        var best = new ColumnMap();
        int bestScore = 0;
        for (int r = 0; r < Math.Min(rows.Count, 25); r++)
        {
            var map = new ColumnMap { HeaderRow = r };
            var cells = rows[r].Select(Clean).ToArray();
            int score = 0;
            foreach (var (field, names) in Headers)
            {
                // Nama yang lebih spesifik didahulukan: "NOPUNG" menang atas "NO" (nomor urut).
                foreach (var n in names)
                {
                    int c = Array.IndexOf(cells, n);
                    if (c < 0 || map.Columns.ContainsValue(c)) continue;
                    if (field == OrderField.Number && n == "NO" && IsRowIndex(rows, r, c)) { map.IndexColumnSkipped = true; continue; }
                    map[field] = c; score++;
                    break;
                }
            }
            if (score > bestScore && map.IsUsable) { best = map; bestScore = score; }
        }
        return best;
    }

    private static bool IsRowIndex(IReadOnlyList<string[]> rows, int header, int column)
    {
        var values = rows.Skip(header + 1).Select(r => column < r.Length ? r[column].Trim().TrimEnd('.') : "").Where(v => v.Length > 0).ToList();
        return values.Count >= 2 && values.Select((v, i) => v == (i + 1).ToString()).All(x => x);
    }

    private static string Clean(string s) =>
        string.Join(' ', new string(s.ToUpperInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries));

    public static List<OrderRow> Parse(IReadOnlyList<string[]> rows, ColumnMap map)
    {
        var list = new List<OrderRow>();
        for (int r = map.HeaderRow + 1; r < rows.Count; r++)
        {
            string Cell(OrderField f) { int c = map[f]; return c >= 0 && c < rows[r].Length ? rows[r][c].Trim() : ""; }
            var row = new OrderRow
            {
                Name = Cell(OrderField.Name), Number = Cell(OrderField.Number), SizeText = Cell(OrderField.Size),
                QuantityText = Cell(OrderField.Quantity) is { Length: > 0 } q ? q : "1",
                Design = Cell(OrderField.Design), Group = Cell(OrderField.Group), SourceRow = r + 1,
            };
            if (row.Name.Length + row.Number.Length + row.SizeText.Length == 0) continue;
            list.Add(row);
        }
        return list;
    }

    /// <summary>
    /// Tempel banyak baris sekaligus. Pemisah: Tab, titik koma, | atau koma.
    /// Tanpa judul kolom, urutannya Nama, Nomor, Ukuran, Jumlah, Desain, Grup.
    /// </summary>
    public static List<OrderRow> ParsePasted(string text)
    {
        var lines = text.Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0).ToList();
        if (lines.Count == 0) return [];
        char sep = new[] { '\t', ';', '|', ',' }.FirstOrDefault(c => lines[0].Contains(c), '\t');
        var rows = lines.Select(l => l.Split(sep).Select(c => c.Trim()).ToArray()).ToList();
        var map = Detect(rows.Take(1).ToList());
        if (!map.IsUsable)
        {
            map = new ColumnMap();
            int i = 0;
            foreach (var f in Enum.GetValues<OrderField>()) map[f] = i++;
        }
        return Parse(rows, map);
    }
}

public static class OrderValidator
{
    /// <summary>Mengisi SizeId, Quantity, State dan Message semua baris.</summary>
    public static void Validate(IReadOnlyList<OrderRow> rows, IReadOnlyDictionary<string, string>? aliases = null, bool sizeRequired = true)
    {
        var seen = new Dictionary<string, OrderRow>();
        foreach (var row in rows)
        {
            var errors = new List<string>(); var warnings = new List<string>();
            var size = SizeCatalog.Parse(row.SizeText, aliases);
            row.SizeId = size?.Id;
            if (size == null)
            {
                if (row.SizeText.Trim().Length > 0) errors.Add($"Ukuran \"{row.SizeText}\" tidak ada di katalog; perbaiki atau buat alias di Size Manager");
                else if (sizeRequired) errors.Add("Ukuran kosong");
            }
            if (int.TryParse(row.QuantityText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int q) && q is > 0 and <= 10000) row.Quantity = q;
            else { row.Quantity = 0; errors.Add($"Jumlah \"{row.QuantityText}\" harus bilangan bulat 1–10000"); }
            if (row.Number.Trim().Length > 0 && !row.Number.Trim().All(char.IsAsciiDigit)) warnings.Add("Nomor berisi karakter selain angka");
            if (!row.IsPlain)
            {
                var key = string.Join('\u001f', row.Name.Trim().ToUpperInvariant(), row.Number.Trim(), row.SizeId ?? row.SizeText.Trim().ToUpperInvariant(), row.Design.Trim().ToUpperInvariant(), row.Group.Trim().ToUpperInvariant());
                if (seen.TryGetValue(key, out var first)) warnings.Add($"Duplikat dari baris {first.SourceRow}");
                else seen[key] = row;
            }
            row.State = errors.Count > 0 ? RowState.Error : warnings.Count > 0 ? RowState.Warning : RowState.Ok;
            row.Message = string.Join("; ", errors.Concat(warnings));
        }
    }

    /// <summary>Memecah baris valid menjadi satu unit per jersey. Baris bermasalah tidak pernah ikut.</summary>
    public static List<ProductionUnit> Expand(IEnumerable<OrderRow> rows)
    {
        var units = new List<ProductionUnit>();
        foreach (var r in rows.Where(r => r.State != RowState.Error))
            for (int i = 0; i < r.Quantity; i++)
                units.Add(new(units.Count + 1, r.Name.Trim(), r.Number.Trim(), r.SizeId, r.Design.Trim(), r.Group.Trim(), r.SourceRow));
        return units;
    }
}

/// <summary>Data order aktif. Excel dan manual disimpan terpisah; mode tidak pernah berpindah sendiri.</summary>
public sealed class OrderBook
{
    public InputMode Mode { get; private set; } = InputMode.Manual;
    public List<OrderRow> ExcelRows { get; } = [];
    public List<OrderRow> ManualRows { get; } = [];
    public List<OrderRow> Rows => Mode == InputMode.Excel ? ExcelRows : ManualRows;
    public string ExcelFile { get; set; } = "";
    public event Action? Changed;

    public void SetMode(InputMode mode) { if (Mode == mode) return; Mode = mode; Changed?.Invoke(); }
    public void NotifyChanged() => Changed?.Invoke();

    public void Renumber()
    {
        for (int i = 0; i < ManualRows.Count; i++) ManualRows[i].SourceRow = i + 1;
    }

    public void AddPlain(string sizeId, int quantity, string design)
    {
        if (SizeCatalog.Find(sizeId) == null) throw new ArgumentException("Ukuran tidak dikenal: " + sizeId);
        if (quantity <= 0) return;
        ManualRows.Add(new OrderRow { SizeText = SizeCatalog.DisplayOf(sizeId), QuantityText = quantity.ToString(), Design = design });
        Renumber();
    }
}
