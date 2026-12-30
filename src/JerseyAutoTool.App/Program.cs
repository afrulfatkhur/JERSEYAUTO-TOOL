using JerseyAutoTool.App;
using Serilog;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        // Satu instance per pengguna supaya dua jendela tidak mengendalikan CorelDRAW bersamaan.
        using var mutex = new Mutex(true, "JerseyAutoTool.SingleInstance", out bool first);
        if (!first && args.Contains("--restart"))
        {
            // Setelah impor konfigurasi: tunggu proses lama selesai menutup.
            try { first = mutex.WaitOne(15000); } catch (AbandonedMutexException) { first = true; }
        }
        if (!first) { MessageBox.Show("JERSEY AUTO TOOL sudah berjalan.", "JERSEY AUTO TOOL"); return; }
        var folder = Environment.GetEnvironmentVariable("JAT_DATA") is { Length: > 0 } f ? f
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JerseyAutoTool");
        try
        {
            using var app = new AppServices(folder);
            WinApp.ThreadException += (_, e) => { Log.Error(e.Exception, "Kesalahan UI"); Ui.Error(e.Exception.Message, "Terjadi kesalahan"); };
            AppDomain.CurrentDomain.UnhandledException += (_, e) => { Log.Fatal(e.ExceptionObject as Exception, "Kesalahan fatal"); Log.CloseAndFlush(); };
            TaskScheduler.UnobservedTaskException += (_, e) => { Log.Error(e.Exception, "Kesalahan tugas latar"); e.SetObserved(); };
            Log.Information("Aplikasi dimulai, versi {Version}", typeof(Program).Assembly.GetName().Version);
            WinApp.Run(new MainForm(app));
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Aplikasi berhenti"); Log.CloseAndFlush();
            MessageBox.Show(ex.Message, "JERSEY AUTO TOOL tidak dapat dijalankan", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
