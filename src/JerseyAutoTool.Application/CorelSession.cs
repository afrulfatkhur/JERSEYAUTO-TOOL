using System.Collections.Concurrent;
using JerseyAutoTool.Core;
using Serilog;

namespace JerseyAutoTool.Application;

/// <summary>
/// Semua panggilan CorelDRAW dijalankan berurutan di satu thread STA, sehingga UI tidak membeku
/// dan referensi COM selalu dipakai oleh thread yang membuatnya.
/// </summary>
public sealed class CorelSession : IDisposable
{
    private readonly BlockingCollection<Action> _queue = [];
    private readonly Thread _thread;
    private readonly Func<ICorelDraw> _real;
    private readonly Func<ICorelDraw> _simulated;
    private ICorelDraw? _corel;

    public CorelStatus Status { get; private set; } = CorelStatus.Disconnected;
    public event Action<CorelStatus>? StatusChanged;
    /// <summary>Dipanggil di thread CorelDRAW saat dokumen aktif berganti, sebelum pekerjaan berikutnya berjalan.</summary>
    public Action<ICorelDraw>? DocumentChanged { get; set; }
    private string _document = "";

    public CorelSession(Func<ICorelDraw> real, Func<ICorelDraw> simulated)
    {
        _real = real; _simulated = simulated;
        _thread = new Thread(() => { foreach (var a in _queue.GetConsumingEnumerable()) a(); }) { IsBackground = true, Name = "CorelDRAW STA" };
        if (OperatingSystem.IsWindows()) _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    private Task<T> Post<T>(Func<T> work)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Add(() =>
        {
            try { tcs.SetResult(work()); }
            catch (OperationCanceledException) { tcs.SetCanceled(); }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        return tcs.Task;
    }

    private void Set(CorelStatus s)
    {
        Status = s;
        StatusChanged?.Invoke(s);
        if (!s.HasDocument || _corel == null) return;
        string key = $"{s.Simulated}|{s.DocumentPath}|{s.DocumentName}|{s.ActivePage}";
        if (key == _document) return;
        _document = key;
        Log.Information("Dokumen aktif: {Document}, halaman {Page}", s.DocumentName, s.ActivePage);
        DocumentChanged?.Invoke(_corel);
    }

    public Task<CorelStatus> ConnectAsync(string progId, bool simulated) => Post(() =>
    {
        _corel?.Disconnect();
        _corel = null;
        Set(CorelStatus.Disconnected);
        _document = ""; // daftar objek dibaca ulang dari dokumen pada setiap koneksi baru
        var c = simulated ? _simulated() : _real();
        var s = c.Connect(progId);
        _corel = c;
        Set(s);
        Log.Information("Terhubung ke {Version}, dokumen {Document}, simulasi {Simulated}", s.Version, s.DocumentName, s.Simulated);
        return s;
    });

    public Task DisconnectAsync() => Post(() => { _corel?.Disconnect(); _corel = null; Set(CorelStatus.Disconnected); Log.Information("CorelDRAW diputus"); return 0; });

    /// <summary>Membaca ulang status; bila CorelDRAW ditutup, sesi berubah menjadi terputus dan bisa disambungkan lagi.</summary>
    public Task<CorelStatus> RefreshAsync() => Post(() =>
    {
        if (_corel == null) return Status;
        try { Set(_corel.GetStatus()); }
        catch (Exception ex)
        {
            Log.Warning(ex, "Koneksi CorelDRAW terputus");
            try { _corel.Disconnect(); } catch (Exception e) { Log.Debug(e, "Pembersihan COM setelah terputus"); }
            _corel = null; Set(CorelStatus.Disconnected);
        }
        return Status;
    });

    public Task<T> RunAsync<T>(Func<ICorelDraw, T> work, bool needDocument = true) => Post(() =>
    {
        if (_corel == null) throw new CorelException("CorelDRAW belum terhubung. Buka halaman CorelDRAW lalu klik Hubungkan.");
        CorelStatus s;
        try { s = _corel.GetStatus(); }
        catch (Exception ex)
        {
            try { _corel.Disconnect(); } catch (Exception e) { Log.Debug(e, "Pembersihan COM setelah terputus"); }
            _corel = null; Set(CorelStatus.Disconnected);
            throw new CorelException("Koneksi CorelDRAW terputus. Hubungkan kembali.", ex);
        }
        Set(s);
        if (needDocument && !s.HasDocument) throw new CorelException("Tidak ada dokumen aktif di CorelDRAW.");
        return work(_corel);
    });

    public void Dispose()
    {
        _queue.Add(() => { try { _corel?.Disconnect(); } catch (Exception ex) { Log.Debug(ex, "Disconnect saat keluar"); } });
        _queue.CompleteAdding();
        _thread.Join(2000);
    }
}
