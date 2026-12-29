namespace JerseyAutoTool.Core;

public enum LengthUnit { Millimeter, Centimeter }
public enum PlacementStrategy { Auto, BottomLeft, BestFit, BestArea }

/// <summary>Seluruh ukuran disimpan dalam milimeter; Unit hanya menentukan tampilan.</summary>
public sealed class MachineProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Mesin 178 cm";
    public double WidthMm { get; set; } = 1780;
    public double MaxHeightMm { get; set; } = 1000;
    public double MarginMm { get; set; } = 10;
    public double GapMm { get; set; } = 5;
    public LengthUnit Unit { get; set; } = LengthUnit.Centimeter;

    public MachineProfile Clone() => (MachineProfile)MemberwiseClone();

    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name)) return "Nama profil mesin wajib diisi.";
        if (!(WidthMm > 0) || !(MaxHeightMm > 0)) return "Lebar dan tinggi mesin harus lebih dari 0.";
        if (!(MarginMm >= 0) || !(GapMm >= 0)) return "Margin dan gap tidak boleh negatif.";
        if (WidthMm - 2 * MarginMm <= 0 || MaxHeightMm - 2 * MarginMm <= 0) return "Margin terlalu besar untuk ukuran mesin.";
        return null;
    }
}

public sealed class RotationSettings
{
    public bool Enabled { get; set; } = true;
    public bool Allow90 { get; set; } = true;
    public bool Allow180 { get; set; } = true;
    public bool Allow270 { get; set; } = true;
    /// <summary>0 = tidak dipakai. Mis. 15 = coba setiap 15°.</summary>
    public double CustomStepDegrees { get; set; }
    /// <summary>Arah serat: hanya 0° dan 180° yang boleh.</summary>
    public bool GrainLocked { get; set; }

    public IReadOnlyList<double> Angles(bool locked)
    {
        if (!Enabled || locked) return [0];
        var set = new SortedSet<double> { 0 };
        if (Allow90) set.Add(90);
        if (Allow180) set.Add(180);
        if (Allow270) set.Add(270);
        if (CustomStepDegrees >= 1)
            for (double a = 0; a < 359.999; a += CustomStepDegrees) set.Add(Math.Round(a, 4));
        if (GrainLocked) set.RemoveWhere(a => a % 180 != 0);
        return set.ToList();
    }
}

public sealed class LayoutSettings
{
    public RotationSettings Rotation { get; set; } = new();
    public PlacementStrategy Strategy { get; set; } = PlacementStrategy.Auto;
    public bool FillFromTop { get; set; } = true;
    /// <summary>Celah sempit di dalam satu objek (mis. antar huruf) yang boleh dianggap terisi.</summary>
    public double ClosingMm { get; set; } = 3;
    public NestingLevel Level { get; set; } = NestingLevel.Piece;
    public bool WorkOnCopies { get; set; } = true;
    public bool DrawSheetFrame { get; set; } = true;
    public double SheetSpacingMm { get; set; } = 100;
}

/// <summary>Satuan terkecil yang dipindahkan saat nesting.</summary>
public enum NestingLevel { Piece, LogicalGroup, IndividualObject }

public sealed class AppSettings
{
    public string ActiveMachineId { get; set; } = "";
    public LayoutSettings Layout { get; set; } = new();
    public GeneratorSettings Generator { get; set; } = new();
    public Dictionary<string, string> SizeAliases { get; set; } = [];
    /// <summary>Kata tambahan untuk mengenali potongan pola, mis. "MUKA" → FRONT.</summary>
    public Dictionary<string, string> RoleAliases { get; set; } = [];
    public JerseyTextSettings JerseyText { get; set; } = new();
    /// <summary>Kosong = otomatis mengikuti versi CorelDRAW yang sedang berjalan.</summary>
    public string PreferredProgId { get; set; } = "";
    public bool AutoConnect { get; set; }
    public double PowerClipOffsetX { get; set; }
    public double PowerClipOffsetY { get; set; }
}

/// <summary>Data yang ikut dalam ekspor/impor konfigurasi.</summary>
public sealed class ConfigBundle
{
    public int FormatVersion { get; set; } = 1;
    public AppSettings Settings { get; set; } = new();
    public List<MachineProfile> Machines { get; set; } = [];
    public List<SizeTemplate> Templates { get; set; } = [];
    public List<MappingPreset> Presets { get; set; } = [];
}

public sealed record HistoryEntry(DateTime Time, string Module, string Action, string Document, int Count, bool Success, string Detail);
