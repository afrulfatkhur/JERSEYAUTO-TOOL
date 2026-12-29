using System.Collections.Concurrent;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace JerseyAutoTool.Infrastructure;

/// <summary>Log terstruktur ke berkas harian dan ke memori untuk halaman Log.</summary>
public sealed class LogBuffer : ILogEventSink
{
    private readonly ConcurrentQueue<LogEvent> _events = new();
    public event Action<LogEvent>? Added;
    public IReadOnlyList<LogEvent> Snapshot() => [.. _events];

    public void Emit(LogEvent e)
    {
        _events.Enqueue(e);
        while (_events.Count > 2000) _events.TryDequeue(out _);
        Added?.Invoke(e);
    }

    public static LogBuffer Configure(string folder)
    {
        var buffer = new LogBuffer();
        Log.Logger = new LoggerConfiguration().MinimumLevel.Debug()
            .WriteTo.File(Path.Combine(folder, "jat-.log"), rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14, shared: true)
            .WriteTo.Sink(buffer).CreateLogger();
        return buffer;
    }
}
