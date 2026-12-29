using System.Text.Json;
using System.Text.Json.Serialization;
using JerseyAutoTool.Core;

namespace JerseyAutoTool.Application;

public static class ConfigService
{
    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public static string Export(IAppStore store) => JsonSerializer.Serialize(new ConfigBundle
    {
        Settings = store.LoadSettings(), Machines = store.LoadMachines(), Templates = store.LoadTemplates(), Presets = store.LoadPresets(),
    }, Json);

    /// <summary>Membaca dan memeriksa berkas lengkap terlebih dahulu; konfigurasi lama baru diganti bila semuanya sah.</summary>
    public static ConfigBundle Import(IAppStore store, string json)
    {
        var b = JsonSerializer.Deserialize<ConfigBundle>(json, Json) ?? throw new FormatException("Berkas konfigurasi kosong.");
        if (b.FormatVersion != 1) throw new FormatException($"Versi konfigurasi {b.FormatVersion} tidak didukung.");
        if (b.Machines.Count == 0) throw new FormatException("Berkas tidak memuat profil mesin.");
        foreach (var m in b.Machines) if (m.Validate() is { } e) throw new FormatException($"Profil {m.Name}: {e}");
        foreach (var t in b.Templates) if (SizeCatalog.Find(t.SizeId) == null) throw new FormatException($"Ukuran template tidak dikenal: {t.SizeId}");
        foreach (var a in b.Settings.SizeAliases) if (SizeCatalog.Find(a.Value) == null) throw new FormatException($"Alias {a.Key} menuju ukuran tidak dikenal.");
        foreach (var old in store.LoadMachines()) store.DeleteMachine(old.Id);
        foreach (var m in b.Machines) store.SaveMachine(m);
        foreach (var old in store.LoadPresets()) store.DeletePreset(old.Name);
        foreach (var p in b.Presets) store.SavePreset(p);
        store.SaveTemplates(b.Templates);
        store.SaveSettings(b.Settings);
        return b;
    }
}
