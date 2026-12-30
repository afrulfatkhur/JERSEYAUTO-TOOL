using JerseyAutoTool.CorelDraw;
using JerseyAutoTool.Infrastructure;
using Serilog;

namespace JerseyAutoTool.App;

/// <summary>Titik perakitan: semua modul memakai layanan, pengaturan dan data order yang sama.</summary>
internal sealed class AppServices : IDisposable
{
    public string DataFolder { get; }
    public IAppStore Store { get; }
    public LogBuffer LogBuffer { get; }
    public ITableReader Tables { get; } = new TableReader();
    public AppSettings Settings { get; private set; }
    public List<MachineProfile> Machines { get; private set; }
    public List<SizeTemplate> Templates { get; private set; }
    public CorelSession Corel { get; }
    public GeneratedRegistry Registry { get; } = new();
    public OrderBook Orders { get; } = new();
    public PowerClipService Clips { get; }
    public LayoutService Layouts { get; }
    public JerseyGenerator Jerseys { get; }
    public NopungGenerator Nopung { get; }
    public INestingEngine Engine { get; } = new FreeSpaceNestingEngine();
    /// <summary>Pengaturan, profil mesin atau template berubah.</summary>
    public event Action? ConfigChanged;

    public AppServices(string folder)
    {
        DataFolder = folder;
        Directory.CreateDirectory(folder);
        LogBuffer = LogBuffer.Configure(Path.Combine(folder, "logs"));
        Store = new SqliteAppStore(Path.Combine(folder, "jersey-auto-tool.db"));
        Settings = Store.LoadSettings(); Machines = Store.LoadMachines(); Templates = Store.LoadTemplates();
        var saved = Store.LoadOrders();
        Orders.ExcelRows.AddRange(saved.Excel); Orders.ManualRows.AddRange(saved.Manual); Orders.ExcelFile = saved.ExcelFile; Orders.SetMode(saved.Mode);
        ValidateOrders();
        Orders.Changed += SaveOrders;
        Clips = new(Registry); Layouts = new(Registry); Jerseys = new(Registry); Nopung = new(Registry);
        Corel = new CorelSession(CreateCom, SimulatedCorelDraw.CreateDemo)
        {
            DocumentChanged = c =>
            {
                Layouts.Forget();
                int n = Registry.Recover(c);
                if (n > 0) Log.Information("{Count} objek hasil generate dikenali kembali di dokumen", n);
            },
        };
    }

    private static ICorelDraw CreateCom() => OperatingSystem.IsWindows() ? new CorelDrawCom() : throw new CorelException("CorelDRAW hanya tersedia di Windows.");

    public MachineProfile Machine => Machines.FirstOrDefault(m => m.Id == Settings.ActiveMachineId) ?? Machines[0];
    public string Len(double mm) => Machine.Unit == LengthUnit.Centimeter ? $"{Num.Text(Math.Round(mm / 10, 2))} cm" : $"{Num.Text(Math.Round(mm, 1))} mm";

    public void SaveSettings(bool notify = false) { Store.SaveSettings(Settings); if (notify) ConfigChanged?.Invoke(); }
    public void SaveTemplates() { Store.SaveTemplates(Templates); ConfigChanged?.Invoke(); }
    public void Reload()
    {
        Settings = Store.LoadSettings(); Machines = Store.LoadMachines(); Templates = Store.LoadTemplates();
        ValidateOrders();
        ConfigChanged?.Invoke();
    }
    public void ValidateOrders()
    {
        OrderValidator.Validate(Orders.ExcelRows, Settings.SizeAliases, sizeRequired: false);
        OrderValidator.Validate(Orders.ManualRows, Settings.SizeAliases, sizeRequired: false);
        Orders.NotifyChanged();
    }
    private void SaveOrders()
    {
        try { Store.SaveOrders(new() { Mode = Orders.Mode, ExcelFile = Orders.ExcelFile, Excel = Orders.ExcelRows, Manual = Orders.ManualRows }); }
        catch (Exception ex) { Log.Error(ex, "Order tidak tersimpan"); }
    }
    public List<ProductionUnit> Units() => OrderValidator.Expand(Orders.Rows);

    public void Dispose() { Corel.Dispose(); Log.CloseAndFlush(); }
}

/// <summary>Kontrak halaman dan pelaksana operasi panjang milik jendela utama.</summary>
internal interface IShell
{
    AppServices App { get; }
    void Navigate(string page);
    /// <summary>
    /// Menjalankan operasi CorelDRAW di luar thread UI dengan progres, pembatalan, log dan riwayat.
    /// Mengembalikan false bila gagal atau dibatalkan (pengguna sudah diberi tahu).
    /// </summary>
    Task<bool> RunCorel(string module, string action, Func<ICorelDraw, IProgress<WorkProgress>, CancellationToken, OpResult> work, bool showReport = true);
    Task<T?> RunBackground<T>(string module, string action, Func<IProgress<WorkProgress>, CancellationToken, T> work) where T : class;
}

internal sealed record OpResult(int Count, string Detail, OperationReport? Report = null, bool Record = true);

internal abstract class PageBase : UserControl
{
    protected readonly IShell Shell;
    protected AppServices App => Shell.App;
    public abstract string Title { get; }
    public abstract string Subtitle { get; }
    protected PageBase(IShell shell) { Shell = shell; Dock = DockStyle.Fill; BackColor = Theme.Page; Font = Theme.Body; DoubleBuffered = true; }
    /// <summary>Dipanggil setiap kali halaman ditampilkan.</summary>
    public virtual void OnShown() { }
    /// <summary>Menjalankan aksi UI; kesalahan masukan ditampilkan, tidak pernah ditelan.</summary>
    protected static void Try(Action a)
    {
        try { a(); }
        catch (Exception ex) { Log.Warning(ex, "Aksi pengguna gagal"); Ui.Error(ex.Message); }
    }
    protected void OnUi(Action a) { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); }
}
