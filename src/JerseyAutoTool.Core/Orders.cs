namespace JerseyAutoTool.Core;

public enum InputMode { Excel, Manual }
public enum RowState { Ok, Warning, Error }

/// <summary>Baris order. Dipakai sama persis oleh mode Excel maupun tanpa Excel.</summary>
public sealed class OrderRow
{
    public string Name { get; set; } = "";
    /// <summary>Selalu teks agar nol di depan ("08") tidak hilang.</summary>
    public string Number { get; set; } = "";
    public string SizeText { get; set; } = "";
    public string QuantityText { get; set; } = "1";
    public string Design { get; set; } = "";
    public string Group { get; set; } = "";
    public int SourceRow { get; set; }

    // Hasil validasi
    public string? SizeId { get; set; }
    public int Quantity { get; set; } = 1;
    public RowState State { get; set; }
    public string Message { get; set; } = "";

    public bool IsPlain => string.IsNullOrWhiteSpace(Name) && string.IsNullOrWhiteSpace(Number);
    public OrderRow Clone() => (OrderRow)MemberwiseClone();
}

/// <summary>Satu jersey yang akan diproduksi (order sudah dipecah per jumlah).</summary>
public sealed record ProductionUnit(int Index, string Name, string Number, string? SizeId, string Design, string Group, int SourceRow)
{
    public string Label
    {
        get
        {
            var who = $"{Name} {Number}".Trim();
            var size = SizeId == null ? "" : SizeCatalog.DisplayOf(SizeId);
            return who.Length == 0 ? $"Polos {size}".Trim() : size.Length == 0 ? who : $"{who} ({size})";
        }
    }
}
