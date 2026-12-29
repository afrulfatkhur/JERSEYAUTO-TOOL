namespace JerseyAutoTool.Core;

public enum PieceRole { Front, Back, LeftSleeve, RightSleeve, Collar }
public enum FitPolicy { Cover, Contain, FitWidth, FitHeight, Manual }

public static class PieceRoles
{
    public static IReadOnlyList<PieceRole> All { get; } = Enum.GetValues<PieceRole>();
    public static bool IsSleeve(PieceRole r) => r is PieceRole.LeftSleeve or PieceRole.RightSleeve;
    public static string Code(PieceRole r) => r switch
    {
        PieceRole.Front => "FRONT", PieceRole.Back => "BACK", PieceRole.LeftSleeve => "LEFT_SLEEVE",
        PieceRole.RightSleeve => "RIGHT_SLEEVE", _ => "COLLAR",
    };
    public static string Display(PieceRole r) => r switch
    {
        PieceRole.Front => "Depan", PieceRole.Back => "Belakang", PieceRole.LeftSleeve => "Lengan kiri",
        PieceRole.RightSleeve => "Lengan kanan", _ => "Kerah",
    };
}

/// <summary>Satu pemetaan artwork → pola.</summary>
public sealed class ClipMapping
{
    public bool Enabled { get; set; } = true;
    public PieceRole Role { get; set; }
    public string? SizeId { get; set; }
    public int PatternId { get; set; }
    public string PatternName { get; set; } = "";
    public List<int> ArtworkIds { get; set; } = [];
    public List<string> ArtworkNames { get; set; } = [];
    public FitPolicy Policy { get; set; } = FitPolicy.Cover;
    /// <summary>Cermin horizontal. Bawaan selalu mati; hanya pengguna yang boleh menyalakan.</summary>
    public bool Mirror { get; set; }
    public double RotationDegrees { get; set; }
    public double OffsetX { get; set; }
    public double OffsetY { get; set; }
    /// <summary>Pengali tambahan setelah kebijakan fit (1 = tetap).</summary>
    public double Scale { get; set; } = 1;
    public ClipMapping Clone()
    {
        var c = (ClipMapping)MemberwiseClone();
        c.ArtworkIds = [.. ArtworkIds]; c.ArtworkNames = [.. ArtworkNames];
        return c;
    }
}

public sealed class MappingPreset
{
    public string Name { get; set; } = "";
    public List<ClipMapping> Mappings { get; set; } = [];
}

public sealed class TemplateLabel
{
    /// <summary>NAMAD, NAMAB, 00D atau 00B.</summary>
    public string Role { get; set; } = "";
    /// <summary>Jalur indeks anak (mulai 1) dari objek anggota sampai teks label.</summary>
    public List<int> Path { get; set; } = [];
}

public sealed class TemplateMember
{
    public int ShapeId { get; set; }
    public string Name { get; set; } = "";
    public List<TemplateLabel> Labels { get; set; } = [];
}

public sealed class TemplatePiece
{
    public string Name { get; set; } = "";
    public double WidthMm { get; set; }
    public double HeightMm { get; set; }
    /// <summary>Anggota pertama = potongan utama; sisanya objek lepas yang menempel padanya.</summary>
    public List<TemplateMember> Members { get; set; } = [];
}

public sealed class SizeTemplate
{
    public string SizeId { get; set; } = "";
    /// <summary>Kosong = berlaku untuk semua desain.</summary>
    public string Design { get; set; } = "";
    public string Document { get; set; } = "";
    public List<TemplatePiece> Pieces { get; set; } = [];
    /// <summary>Bila diisi, memakai template ukuran lain dengan skala yang disetujui pengguna.</summary>
    public string? ScaleFromSizeId { get; set; }
    public double ScaleX { get; set; } = 1;
    public double ScaleY { get; set; } = 1;
}
