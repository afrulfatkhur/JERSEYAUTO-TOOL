namespace JerseyAutoTool.Core;

public enum GeneratorMode { NameOnly, NumberOnly, NameAndNumber, ObjectOnly, DoubleNameShadow, NameNumberGroup }
public enum FitMode { None, MaxWidth, MaxHeight, MaxWidthHeight }
public enum HAlign { Left, Center, Right }
public enum ElementKind { Name, SecondaryName, Shadow, Number }

public sealed class TextStyle
{
    public string Font { get; set; } = "Arial";
    public bool Bold { get; set; } = true;
    public bool Italic { get; set; }
    /// <summary>Tinggi huruf kapital dalam mm.</summary>
    public double HeightMm { get; set; } = 60;
    public double MaxWidthMm { get; set; } = 300;
    public double MaxHeightMm { get; set; }
    public FitMode Fit { get; set; } = FitMode.MaxWidth;
    public string Fill { get; set; } = "#171717";
    public string Outline { get; set; } = "#FFFFFF";
    public double OutlineWidthMm { get; set; }
    /// <summary>Jarak antar huruf dalam persen (0 = bawaan font).</summary>
    public double CharSpacing { get; set; }
    public HAlign Align { get; set; } = HAlign.Center;
    /// <summary>Posisi jangkar (titik tengah vertikal) relatif terhadap titik asal unit.</summary>
    public double X { get; set; }
    public double Y { get; set; }
    /// <summary>Skala relatif 1 = 100%.</summary>
    public double Scale { get; set; } = 1;
    public TextStyle Clone() => (TextStyle)MemberwiseClone();
}

public sealed class GeneratorSettings
{
    public GeneratorMode Mode { get; set; } = GeneratorMode.NameNumberGroup;
    public TextStyle Name { get; set; } = new() { Y = 150 };
    public TextStyle SecondaryName { get; set; } = new() { HeightMm = 25, Y = 95, Fill = "#C8472F" };
    public TextStyle Number { get; set; } = new() { HeightMm = 200, MaxWidthMm = 280 };
    public string SecondaryText { get; set; } = "";
    public double ShadowOffsetX { get; set; } = 3;
    public double ShadowOffsetY { get; set; } = -3;
    public string ShadowColor { get; set; } = "#8A8A8A";
    public bool UpperCase { get; set; } = true;
    /// <summary>Memakai Group teks dari CorelDRAW sebagai gaya, bukan pengaturan tipografi di aplikasi.</summary>
    public bool UseCorelTemplate { get; set; }
    public bool ReplacePrevious { get; set; } = true;
    public bool LockTextRotation { get; set; }
}

/// <summary>Satu objek teks yang akan dibuat. Urutan daftar = urutan tumpukan, paling belakang lebih dulu.</summary>
public sealed record TextElement(ElementKind Kind, string Text, TextStyle Style, double OffsetX = 0, double OffsetY = 0);

public sealed record GeneratedUnitPlan(int Index, string GroupName, ProductionUnit Source, IReadOnlyList<TextElement> Elements, bool Grouped);

/// <summary>Batas ukuran teks pada label template jersey (NAMAD, NAMAB, 00D, 00B).</summary>
public sealed class JerseyTextSettings
{
    public Dictionary<string, LabelRule> Rules { get; set; } = new()
    {
        ["NAMAD"] = new(), ["NAMAB"] = new() { MaxWidthMm = 300 }, ["00D"] = new(), ["00B"] = new() { MaxWidthMm = 300 },
    };
}

public sealed class LabelRule
{
    public bool Enabled { get; set; } = true;
    public FitMode Fit { get; set; } = FitMode.MaxWidthHeight;
    public double MaxWidthMm { get; set; }
    public double MaxHeightMm { get; set; }
}

public static class TextFit
{
    /// <summary>Ukuran akhir teks. Hanya mengecilkan, tidak pernah membesarkan. Batas 0 = tidak dibatasi.</summary>
    public static (double W, double H) Apply(double w, double h, FitMode mode, double maxW, double maxH)
    {
        if (w <= 0 || h <= 0) return (w, h);
        switch (mode)
        {
            case FitMode.MaxWidth: return (maxW > 0 ? Math.Min(w, maxW) : w, h);
            case FitMode.MaxHeight: return (w, maxH > 0 ? Math.Min(h, maxH) : h);
            case FitMode.MaxWidthHeight:
                double s = 1;
                if (maxW > 0) s = Math.Min(s, maxW / w);
                if (maxH > 0) s = Math.Min(s, maxH / h);
                return (w * s, h * s);
            default: return (w, h);
        }
    }
}
