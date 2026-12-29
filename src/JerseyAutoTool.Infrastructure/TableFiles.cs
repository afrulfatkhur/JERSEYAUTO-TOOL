using System.Text;
using ClosedXML.Excel;
using JerseyAutoTool.Application;

namespace JerseyAutoTool.Infrastructure;

/// <summary>Membaca XLSX/CSV sebagai teks. Tidak membutuhkan Microsoft Excel.</summary>
public sealed class TableReader : ITableReader
{
    public IReadOnlyList<SheetTable> Read(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".xlsx" or ".xlsm" => ReadXlsx(path),
        ".csv" or ".txt" => [new(Path.GetFileNameWithoutExtension(path), ReadCsv(path))],
        ".xls" => throw new NotSupportedException("Format .xls lama belum didukung. Simpan ulang sebagai .xlsx."),
        var e => throw new NotSupportedException($"Format {e} tidak didukung. Gunakan .xlsx atau .csv."),
    };

    private static List<SheetTable> ReadXlsx(string path)
    {
        // Dibuka hanya-baca dengan berbagi akses, jadi berkas boleh tetap terbuka di Excel.
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var wb = new XLWorkbook(fs);
        var result = new List<SheetTable>();
        foreach (var ws in wb.Worksheets)
        {
            var used = ws.RangeUsed();
            if (used == null) continue;
            int cols = used.RangeAddress.LastAddress.ColumnNumber, last = used.RangeAddress.LastAddress.RowNumber;
            var rows = new List<string[]>(last);
            for (int r = 1; r <= last; r++)
                // GetFormattedString menjaga angka berformat 00 tetap "08".
                rows.Add(Enumerable.Range(1, cols).Select(c => ws.Cell(r, c).GetFormattedString().Trim()).ToArray());
            result.Add(new(ws.Name, rows));
        }
        if (result.Count == 0) throw new InvalidDataException("Semua sheet kosong.");
        return result;
    }

    private static List<string[]> ReadCsv(string path)
    {
        string text;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var sr = new StreamReader(fs, Encoding.UTF8, true)) text = sr.ReadToEnd();
        var first = text.Split('\n').Take(5).ToList();
        char sep = new[] { ';', '\t', ',' }.MaxBy(c => first.Sum(l => l.Count(x => x == c)));
        var rows = new List<string[]>(); var row = new List<string>(); var sb = new StringBuilder(); bool quoted = false;
        void EndCell() { row.Add(sb.ToString().Trim()); sb.Clear(); }
        void EndRow() { EndCell(); if (row.Any(c => c.Length > 0)) rows.Add([.. row]); row.Clear(); }
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (quoted)
            {
                if (ch != '"') sb.Append(ch);
                else if (i + 1 < text.Length && text[i + 1] == '"') { sb.Append('"'); i++; }
                else quoted = false;
            }
            else if (ch == '"' && sb.ToString().Trim().Length == 0) { sb.Clear(); quoted = true; }
            else if (ch == sep) EndCell();
            else if (ch == '\n') EndRow();
            else if (ch != '\r') sb.Append(ch);
        }
        if (sb.Length > 0 || row.Count > 0) EndRow();
        if (rows.Count == 0) throw new InvalidDataException("Berkas CSV kosong.");
        return rows;
    }
}

public static class SampleWorkbook
{
    public static void Write(string path)
    {
        using var wb = new XLWorkbook();
        Sheet(wb, "Order Nama", ["Nama", "Nomor", "Size", "Qty", "Desain", "Grup"],
        [
            ["Alexa", "11", "L", "1", "", "TIM A"], ["Vicko", "08", "M", "1", "", "TIM A"], ["Rara", "17", "S", "1", "", "TIM A"],
            ["Dzaky", "43", "XL Anak", "1", "", "TIM B"], ["Bima", "7", "2XL", "1", "", "TIM B"], ["Sinta", "00", "M Anak", "2", "", "TIM B"],
        ]);
        Sheet(wb, "Order Polos", ["Size", "Qty", "Desain"], [["S Anak", "4", ""], ["M", "10", ""], ["L", "12", ""], ["XL", "6", ""]]);
        wb.SaveAs(path);

        static void Sheet(XLWorkbook wb, string name, string[] head, string[][] rows)
        {
            var ws = wb.AddWorksheet(name);
            for (int c = 0; c < head.Length; c++)
            {
                var cell = ws.Cell(1, c + 1);
                cell.Value = head[c]; cell.Style.Font.Bold = true; cell.Style.Font.FontColor = XLColor.White; cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#242424");
            }
            for (int r = 0; r < rows.Length; r++)
                for (int c = 0; c < rows[r].Length; c++)
                {
                    var cell = ws.Cell(r + 2, c + 1);
                    if (head[c] == "Qty") cell.Value = int.Parse(rows[r][c]);
                    else { cell.Style.NumberFormat.Format = "@"; cell.Value = rows[r][c]; }
                }
            foreach (var col in Enumerable.Range(1, head.Length)) ws.Column(col).Width = 14;
            ws.SheetView.FreezeRows(1);
        }
    }
}
