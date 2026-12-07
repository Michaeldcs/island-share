using System.Diagnostics;
using System.Runtime.InteropServices;

namespace IslandShare.Services;

/// <summary>CPU / GPU / RAM via contadores de desempenho do Windows. Sem números inventados.</summary>
public sealed class PerfService : IDisposable
{
    private PerformanceCounter? _cpu;
    private PerformanceCounter? _ramAvailable;
    private readonly List<PerformanceCounter> _gpuCounters = new();
    private ulong _totalRamBytes;

    public float CpuPercent { get; private set; }
    public float GpuPercent { get; private set; }
    public float RamUsedPercent { get; private set; }
    public bool GpuAvailable { get; private set; }

    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    public void Initialize()
    {
        try
        {
            _cpu = new PerformanceCounter("Processor", "% Processor Time", "_Total");
            _ramAvailable = new PerformanceCounter("Memory", "Available MBytes");
            _cpu.NextValue();
            var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (GlobalMemoryStatusEx(ref mem)) _totalRamBytes = mem.ullTotalPhys;
        }
        catch { /* contadores indisponíveis: valores ficam em 0 */ }

        try
        {
            var cat = new PerformanceCounterCategory("GPU Engine");
            foreach (var instance in cat.GetInstanceNames())
            {
                // Só motores 3D (o que o jogo usa); o resto (cópia, vídeo) distorceria.
                if (!instance.Contains("engtype_3D", StringComparison.OrdinalIgnoreCase)) continue;
                _gpuCounters.Add(new PerformanceCounter("GPU Engine", "Utilization Percentage", instance));
            }
            GpuAvailable = _gpuCounters.Count > 0;
        }
        catch { GpuAvailable = false; }
    }

    public void Refresh()
    {
        try { if (_cpu is not null) CpuPercent = _cpu.NextValue(); } catch { }
        try
        {
            if (_ramAvailable is not null && _totalRamBytes > 0)
            {
                var availMb = _ramAvailable.NextValue();
                RamUsedPercent = (float)(1 - availMb * 1024 * 1024 / (double)_totalRamBytes) * 100;
            }
        }
        catch { }
        try
        {
            float sum = 0;
            foreach (var c in _gpuCounters) sum += c.NextValue();
            GpuPercent = Math.Min(100, sum);
        }
        catch { }
    }

    public void Dispose()
    {
        _cpu?.Dispose();
        _ramAvailable?.Dispose();
        foreach (var c in _gpuCounters) c.Dispose();
    }
}

/// <summary>
/// FPS via ETW (estilo PresentMon): conta eventos Present do provedor
/// Microsoft-Windows-DxgKrnl. Se o ETW falhar ou não houver eventos, Fps fica
/// null — NUNCA inventamos número de FPS.
/// </summary>
public sealed class FpsMonitor : IDisposable
{
    private static readonly Guid DxgKrnlProvider = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    private readonly object _lock = new();
    private readonly Queue<DateTimeOffset> _presents = new();
    private Thread? _thread;
    private volatile bool _running;
    private string? _error;

    public double? Fps { get; private set; }
    public string? Error => _error;
    public bool IsRunning => _running;

    public void Start()
    {
        if (_running) return;
        _running = true;
        _thread = new Thread(Run) { IsBackground = true, Name = "IslandShare-FPS-ETW" };
        _thread.Start();
    }

    private void Run()
    {
        try
        {
            using var session = new Microsoft.Diagnostics.Tracing.Session.TraceEventSession("IslandShareFps");
            session.EnableProvider(DxgKrnlProvider, Microsoft.Diagnostics.Tracing.TraceEventLevel.Informational);
            using var source = new Microsoft.Diagnostics.Tracing.ETWTraceEventSource("IslandShareFps");
            source.Dynamic.All += e =>
            {
                if (!e.ProviderName.Contains("DxgKrnl", StringComparison.OrdinalIgnoreCase)) return;
                if (!e.EventName.Contains("Present", StringComparison.OrdinalIgnoreCase)) return;
                lock (_lock)
                {
                    _presents.Enqueue(DateTimeOffset.UtcNow);
                    while (_presents.Count > 0 && DateTimeOffset.UtcNow - _presents.Peek() > TimeSpan.FromSeconds(1))
                        _presents.Dequeue();
                    Fps = _presents.Count;
                }
            };
            source.Process();
        }
        catch (Exception ex)
        {
            _error = ex.Message; // ETW exige elevação em algumas máquinas; FPS fica indisponível.
            Fps = null;
        }
        finally { _running = false; }
    }

    public void Dispose()
    {
        _running = false;
        // A sessão ETW termina com o processo; não há Stop limpo sem manter a referência.
    }
}
