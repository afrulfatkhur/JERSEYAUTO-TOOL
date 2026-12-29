using ClosedXML.Excel;
using JerseyAutoTool.Application;
using JerseyAutoTool.Core;
using JerseyAutoTool.Infrastructure;

namespace JerseyAutoTool.Tests;

public class SizeTests
{
    [Fact] public void Catalog_has_exactly_the_15_sizes() =>
        Assert.Equal(["S Anak", "M Anak", "L Anak", "XL Anak", "S", "M", "L", "XL", "2XL", "3XL", "4XL", "5XL", "6XL", "7XL", "8XL"], SizeCatalog.All.Select(s => s.Display));

    [Theory]
    [InlineData("s anak", "KID_S")] [InlineData("ANAK M", "KID_M")] [InlineData("XL-Anak", "KID_XL")] [InlineData("kids L", "KID_L")]
    [InlineData("s", "S")] [InlineData("XXL", "2XL")] [InlineData("xxxl", "3XL")] [InlineData("Size M", "M")] [InlineData(" 8xl ", "8XL")]
    public void Parses(string text, string id) => Assert.Equal(id, SizeCatalog.Parse(text)!.Id);

    [Fact] public void Child_and_adult_are_never_merged()
    {
        foreach (var s in new[] { "S", "M", "L", "XL" }) Assert.NotEqual(SizeCatalog.Parse(s), SizeCatalog.Parse(s + " Anak"));
        Assert.Equal(4, SizeCatalog.All.Count(s => s.IsChild));
    }

    [Fact] public void Unknown_size_is_not_guessed_but_can_be_aliased()
    {
        Assert.Null(SizeCatalog.Parse("XXL Anak")); Assert.Null(SizeCatalog.Parse("9XL")); Assert.Null(SizeCatalog.Parse(""));
        Assert.Equal("KID_XL", SizeCatalog.Parse("XXL Anak", new Dictionary<string, string> { [SizeCatalog.NormalizeText("xxl anak")] = "KID_XL" })!.Id);
    }
}

public class OrderTests
{
    private static string Temp(string ext) => Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ext);

    [Fact] public void Xlsx_keeps_leading_zero_for_text_and_formatted_numbers()
    {
        var path = Temp(".xlsx");
        using (var wb = new XLWorkbook())
        {
            var ws = wb.AddWorksheet("Bebas");
            ws.Cell(2, 2).Value = "ORDER TIM";
            string[] h = ["No", "Nama", "Nopung", "Ukuran", "Jumlah"];
            for (int i = 0; i < h.Length; i++) ws.Cell(4, i + 2).Value = h[i];
            object[][] rows = [[1, "Alexa", "11", "L", 1], [2, "Vicko", "08", "M", 2], [3, "Rara", 7, "S", 1]];
            for (int r = 0; r < rows.Length; r++) for (int c = 0; c < 5; c++) ws.Cell(5 + r, c + 2).Value = XLCellValue.FromObject(rows[r][c]);
            ws.Cell(7, 4).Style.NumberFormat.Format = "00";
            wb.SaveAs(path);
        }
        var t = new TableReader().Read(path)[0];
        var map = OrderImport.Detect(t.Rows);
        var o = OrderImport.Parse(t.Rows, map);
        OrderValidator.Validate(o);
        Assert.Equal(["11", "08", "07"], o.Select(x => x.Number));
        Assert.Equal(["Alexa", "Vicko", "Rara"], o.Select(x => x.Name));
        Assert.All(o, x => Assert.Equal(RowState.Ok, x.State));
        Assert.Equal(4, OrderValidator.Expand(o).Count);
        File.Delete(path);
    }

    [Fact] public void Sample_workbook_round_trips()
    {
        var path = Temp(".xlsx"); SampleWorkbook.Write(path);
        var sheets = new TableReader().Read(path);
        Assert.Equal(2, sheets.Count);
        var named = OrderImport.Parse(sheets[0].Rows, OrderImport.Detect(sheets[0].Rows)); OrderValidator.Validate(named);
        Assert.Contains(named, r => r.Number == "08"); Assert.Contains(named, r => r.Number == "00");
        Assert.All(named, r => Assert.Equal(RowState.Ok, r.State));
        var plain = OrderImport.Parse(sheets[1].Rows, OrderImport.Detect(sheets[1].Rows)); OrderValidator.Validate(plain);
        Assert.Equal(32, OrderValidator.Expand(plain).Count);
        Assert.All(OrderValidator.Expand(plain), u => Assert.True(u.Name == "" && u.Number == ""));
        File.Delete(path);
    }

    [Fact] public void Csv_supports_semicolon_quotes_and_manual_mapping()
    {
        var path = Temp(".csv"); File.WriteAllText(path, "A;B;C\n\"Budi; \"\"Jr\"\"\";03;XL Anak\n");
        var t = new TableReader().Read(path)[0];
        var map = new ColumnMap { HeaderRow = 0 }; map[OrderField.Name] = 0; map[OrderField.Number] = 1; map[OrderField.Size] = 2;
        var r = Assert.Single(OrderImport.Parse(t.Rows, map)); OrderValidator.Validate([r]);
        Assert.Equal(("Budi; \"Jr\"", "03", "KID_XL"), (r.Name, r.Number, r.SizeId!));
        File.Delete(path);
    }

    [Fact] public void Validation_flags_bad_rows_and_duplicates()
    {
        List<OrderRow> rows = [
            new() { Name = "A", Number = "1", SizeText = "L", SourceRow = 1 }, new() { Name = "a", Number = "1", SizeText = "l", SourceRow = 2 },
            new() { Name = "B", Number = "2", SizeText = "XXL Anak", SourceRow = 3 }, new() { Name = "C", Number = "3", SizeText = "M", QuantityText = "1.5", SourceRow = 4 },
            new() { Name = "D", Number = "01", SizeText = "M", SourceRow = 5 }, new() { Name = "D", Number = "1", SizeText = "M", SourceRow = 6 }, new() { Name = "E", SourceRow = 7 }];
        OrderValidator.Validate(rows);
        Assert.Equal([RowState.Ok, RowState.Warning, RowState.Error, RowState.Error, RowState.Ok, RowState.Ok, RowState.Error], rows.Select(r => r.State));
        Assert.Contains("baris 1", rows[1].Message);
        Assert.DoesNotContain(OrderValidator.Expand(rows), u => u.SourceRow is 3 or 4 or 7);
    }

    [Fact] public void Paste_works_with_and_without_header()
    {
        var a = OrderImport.ParsePasted("Alexa\t11\tL\r\nVicko\t08\tM\t3\n");
        Assert.Equal(("Vicko", "08", "M", "3"), (a[1].Name, a[1].Number, a[1].SizeText, a[1].QuantityText));
        var b = OrderImport.ParsePasted("Size|Nama|Nomor\nS Anak|Rara|007");
        Assert.Equal(("Rara", "007", "S Anak"), (b[0].Name, b[0].Number, b[0].SizeText));
    }

    [Fact] public void Manual_and_excel_share_model_and_mode_never_switches_by_itself()
    {
        var book = new OrderBook(); book.AddPlain("KID_S", 5, "Desain A");
        book.ExcelRows.Add(new() { Name = "X", SizeText = "S" });
        Assert.Equal(InputMode.Manual, book.Mode);
        OrderValidator.Validate(book.Rows);
        var u = OrderValidator.Expand(book.Rows);
        Assert.Equal(5, u.Count); Assert.All(u, x => Assert.Equal(("KID_S", "Desain A"), (x.SizeId!, x.Design)));
    }

    [Fact] public void Store_persists_everything_and_config_round_trips()
    {
        var p1 = Temp(".db"); var p2 = Temp(".db");
        var a = new SqliteAppStore(p1);
        a.SaveMachine(new() { Id = "m2", Name = "DTF 60", WidthMm = 600, Unit = LengthUnit.Millimeter });
        var s = a.LoadSettings(); s.SizeAliases["XXL ANAK"] = "KID_XL"; s.Generator.Name.Font = "Impact"; s.Layout.Rotation.Allow270 = false; a.SaveSettings(s);
        a.SaveTemplates([new() { SizeId = "KID_S", Pieces = [new() { Name = "P", Members = [new() { ShapeId = 5, Labels = [new() { Role = "00B", Path = [2, 1] }] }] }] }]);
        a.SavePreset(new() { Name = "Tim A", Mappings = [new() { Role = PieceRole.Back, PatternName = "POLA", Mirror = true }] });
        a.AddHistory(new(DateTime.Now, "Test", "Simpan", "doc", 3, true, "ok"));
        a = new SqliteAppStore(p1);
        Assert.Equal(3, Assert.Single(a.LoadHistory()).Count);
        var b = new SqliteAppStore(p2);
        ConfigService.Import(b, ConfigService.Export(a));
        Assert.Equal(2, b.LoadMachines().Count);
        Assert.Equal(("KID_XL", "Impact", false), (b.LoadSettings().SizeAliases["XXL ANAK"], b.LoadSettings().Generator.Name.Font, b.LoadSettings().Layout.Rotation.Allow270));
        Assert.Equal([2, 1], b.LoadTemplates()[0].Pieces[0].Members[0].Labels[0].Path);
        Assert.True(b.LoadPresets()[0].Mappings[0].Mirror);
        Assert.ThrowsAny<Exception>(() => ConfigService.Import(b, "{\"FormatVersion\":1,\"Machines\":[]}"));
        Assert.Equal(2, b.LoadMachines().Count);
        File.Delete(p1); File.Delete(p2);
    }
}
