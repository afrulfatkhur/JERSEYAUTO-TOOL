using System.Globalization;
using System.Text.Json;
using JerseyAutoTool.Application;
using JerseyAutoTool.Core;
using Microsoft.Data.Sqlite;

namespace JerseyAutoTool.Infrastructure;

/// <summary>Penyimpanan lokal SQLite: pengaturan, profil mesin, template, preset pemetaan dan riwayat.</summary>
public sealed class SqliteAppStore : IAppStore
{
    private readonly string _cs;

    public SqliteAppStore(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _cs = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();
        Exec("""
            CREATE TABLE IF NOT EXISTS docs (kind TEXT NOT NULL, id TEXT NOT NULL, json TEXT NOT NULL, PRIMARY KEY (kind, id));
            CREATE TABLE IF NOT EXISTS history (id INTEGER PRIMARY KEY AUTOINCREMENT, time TEXT NOT NULL, module TEXT NOT NULL, action TEXT NOT NULL,
                document TEXT NOT NULL, count INTEGER NOT NULL, success INTEGER NOT NULL, detail TEXT NOT NULL);
            """);
        if (LoadMachines().Count == 0)
        {
            var m = new MachineProfile { Id = "default" };
            SaveMachine(m);
            var s = LoadSettings(); s.ActiveMachineId = m.Id; SaveSettings(s);
        }
    }

    private SqliteConnection Open() { var c = new SqliteConnection(_cs); c.Open(); return c; }

    private static void Bind(SqliteCommand cmd, (string, object)[] args) { foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v); }

    private void Exec(string sql, params (string, object)[] args)
    {
        using var c = Open(); using var cmd = c.CreateCommand();
        cmd.CommandText = sql; Bind(cmd, args); cmd.ExecuteNonQuery();
    }

    private List<T> Load<T>(string kind)
    {
        using var c = Open(); using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT json FROM docs WHERE kind=$k ORDER BY rowid"; cmd.Parameters.AddWithValue("$k", kind);
        using var r = cmd.ExecuteReader();
        var list = new List<T>();
        while (r.Read()) if (JsonSerializer.Deserialize<T>(r.GetString(0), ConfigService.Json) is { } v) list.Add(v);
        return list;
    }

    private void Save(string kind, string id, object value) =>
        Exec("INSERT INTO docs(kind,id,json) VALUES($k,$i,$j) ON CONFLICT(kind,id) DO UPDATE SET json=excluded.json",
            ("$k", kind), ("$i", id), ("$j", JsonSerializer.Serialize(value, value.GetType(), ConfigService.Json)));

    private void Delete(string kind, string id) => Exec("DELETE FROM docs WHERE kind=$k AND id=$i", ("$k", kind), ("$i", id));

    public AppSettings LoadSettings() => Load<AppSettings>("settings").FirstOrDefault() ?? new();
    public void SaveSettings(AppSettings s) => Save("settings", "app", s);
    public SavedOrders LoadOrders() => Load<SavedOrders>("orders").FirstOrDefault() ?? new();
    public void SaveOrders(SavedOrders o) => Save("orders", "active", o);
    public List<MachineProfile> LoadMachines() => Load<MachineProfile>("machine");
    public void SaveMachine(MachineProfile m) { if (m.Validate() is { } e) throw new ArgumentException(e); Save("machine", m.Id, m); }
    public void DeleteMachine(string id) => Delete("machine", id);
    public List<MappingPreset> LoadPresets() => Load<MappingPreset>("preset");
    public void SavePreset(MappingPreset p) { if (string.IsNullOrWhiteSpace(p.Name)) throw new ArgumentException("Nama preset wajib diisi."); Save("preset", p.Name.Trim(), p); }
    public void DeletePreset(string name) => Delete("preset", name);
    public List<SizeTemplate> LoadTemplates() => Load<SizeTemplate>("template");

    public void SaveTemplates(IEnumerable<SizeTemplate> templates)
    {
        using var c = Open(); using var tx = c.BeginTransaction();
        using (var del = c.CreateCommand()) { del.Transaction = tx; del.CommandText = "DELETE FROM docs WHERE kind='template'"; del.ExecuteNonQuery(); }
        foreach (var t in templates)
        {
            using var cmd = c.CreateCommand(); cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO docs(kind,id,json) VALUES('template',$i,$j)";
            cmd.Parameters.AddWithValue("$i", $"{t.Design.ToUpperInvariant()}|{t.SizeId}"); cmd.Parameters.AddWithValue("$j", JsonSerializer.Serialize(t, ConfigService.Json));
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public void AddHistory(HistoryEntry e) => Exec("INSERT INTO history(time,module,action,document,count,success,detail) VALUES($t,$m,$a,$d,$c,$s,$x)",
        ("$t", e.Time.ToString("O")), ("$m", e.Module), ("$a", e.Action), ("$d", e.Document), ("$c", e.Count), ("$s", e.Success ? 1 : 0), ("$x", e.Detail));

    public List<HistoryEntry> LoadHistory(int limit = 500)
    {
        using var c = Open(); using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT time,module,action,document,count,success,detail FROM history ORDER BY id DESC LIMIT $l"; cmd.Parameters.AddWithValue("$l", limit);
        using var r = cmd.ExecuteReader();
        var list = new List<HistoryEntry>();
        while (r.Read()) list.Add(new(DateTime.Parse(r.GetString(0), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt32(4), r.GetInt32(5) != 0, r.GetString(6)));
        return list;
    }

    public void ClearHistory() => Exec("DELETE FROM history");
}
