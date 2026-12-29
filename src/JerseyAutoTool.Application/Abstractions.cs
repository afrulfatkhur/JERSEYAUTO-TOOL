using JerseyAutoTool.Core;

namespace JerseyAutoTool.Application;

public interface IAppStore
{
    AppSettings LoadSettings();
    void SaveSettings(AppSettings settings);
    List<MachineProfile> LoadMachines();
    void SaveMachine(MachineProfile machine);
    void DeleteMachine(string id);
    List<SizeTemplate> LoadTemplates();
    void SaveTemplates(IEnumerable<SizeTemplate> templates);
    List<MappingPreset> LoadPresets();
    void SavePreset(MappingPreset preset);
    void DeletePreset(string name);
    void AddHistory(HistoryEntry entry);
    List<HistoryEntry> LoadHistory(int limit = 500);
    void ClearHistory();
}

public sealed record SheetTable(string Name, IReadOnlyList<string[]> Rows);
public interface ITableReader { IReadOnlyList<SheetTable> Read(string path); }

public sealed record WorkProgress(string Stage, int Done, int Total);

public sealed class OperationReport
{
    public List<string> Successes { get; } = [];
    public List<string> Warnings { get; } = [];
    public List<string> Failures { get; } = [];
    public bool Ok => Failures.Count == 0;
    public override string ToString()
    {
        var parts = new List<string>();
        void Add(string title, List<string> l)
        {
            if (l.Count == 0) return;
            parts.Add($"{title} ({l.Count})");
            parts.AddRange(l.Take(20).Select(x => "  • " + x));
            if (l.Count > 20) parts.Add($"  … dan {l.Count - 20} lainnya");
        }
        Add("GAGAL", Failures); Add("PERINGATAN", Warnings); Add("BERHASIL", Successes);
        return string.Join(Environment.NewLine, parts);
    }
}
