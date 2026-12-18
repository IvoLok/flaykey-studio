using System.Runtime.InteropServices;

namespace KeyboardStudio.Services.Live;

/// <summary>
/// CPU, GPU and RAM use, 0..1 each, for the number-pad meters (Scroll Lock). GPU and RAM are sampled once a second on a background
/// thread (reading the GPU counters can take tens of milliseconds, too long for a frame); <see cref="Update"/> eases
/// the shown values toward the samples every frame.
/// </summary>
internal sealed class SystemMeters : IDisposable
{
    private readonly CpuMeter _cpu = new();
    private readonly GpuCounter _gpu = new();
    private volatile float _gpuTarget, _ramTarget;
    private Thread? _thread;
    private volatile bool _stop;
    private long _shownTicks;

    public double Cpu => _cpu.Load;
    public double Gpu { get; private set; }
    public double Ram { get; private set; }

    /// <summary>False until the GPU counters answered once (no GPU counters on this PC, or not yet).</summary>
    public bool HasGpu => _gpu.Works;

    /// <summary>Call every frame while the meters are shown; starts the sampler on first use.</summary>
    public void Update()
    {
        if (_thread is null)
        {
            _thread = new Thread(Sample) { IsBackground = true, Name = "System meters" };
            _thread.Start();
        }
        Interlocked.Exchange(ref _shownTicks, DateTime.Now.Ticks);
        _cpu.Update();
        Gpu += (_gpuTarget - Gpu) * 0.1;
        Ram += (_ramTarget - Ram) * 0.1;
    }

    private void Sample()
    {
        while (!_stop)
        {
            // Rest while the meters aren't shown (Scroll Lock off).
            if (DateTime.Now.Ticks - Interlocked.Read(ref _shownTicks) > TimeSpan.TicksPerSecond * 5)
            {
                Thread.Sleep(500);
                continue;
            }
            _ramTarget = (float)RamLoad();
            if (_gpu.Read() is { } g) _gpuTarget = (float)g;
            Thread.Sleep(1000);
        }
        _gpu.Dispose();
    }

    public void Dispose() => _stop = true;

    private static double RamLoad()
    {
        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        return GlobalMemoryStatusEx(ref m) ? m.dwMemoryLoad / 100.0 : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);
}

/// <summary>
/// GPU use like Task Manager shows it, from the "GPU Engine" performance counters: each counter instance is one
/// process on one engine of one GPU; per engine the processes add up, and the busiest engine is the GPU's use.
/// </summary>
internal sealed class GpuCounter : IDisposable
{
    private IntPtr _query, _counter;
    private DateTime _reopen = DateTime.MinValue;
    private bool _primed;

    public bool Works { get; private set; }

    /// <summary>The busiest engine's use, 0..1, or null if there's no reading (yet).</summary>
    public double? Read()
    {
        // Processes come and go; a fresh query picks up their counters.
        if (_query == IntPtr.Zero || DateTime.Now >= _reopen)
        {
            Close();
            if (PdhOpenQuery(null, IntPtr.Zero, out _query) != 0) return null;
            if (PdhAddEnglishCounter(_query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out _counter) != 0)
            {
                Close();
                return null;
            }
            _primed = false;
            _reopen = DateTime.Now.AddSeconds(30);
        }
        if (PdhCollectQueryData(_query) != 0) return null;
        if (!_primed)
        {
            _primed = true; // rates need two samples
            return null;
        }
        uint size = 0;
        int status = PdhGetFormattedCounterArray(_counter, PDH_FMT_DOUBLE, ref size, out uint count, IntPtr.Zero);
        if (status != PDH_MORE_DATA || size == 0) return null;
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArray(_counter, PDH_FMT_DOUBLE, ref size, out count, buffer) != 0) return null;
            var items = new List<(string, double)>((int)count);
            int stride = Marshal.SizeOf<PDH_FMT_COUNTERVALUE_ITEM>();
            for (int i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<PDH_FMT_COUNTERVALUE_ITEM>(buffer + i * stride);
                if (item.CStatus is not (0 or 1)) continue; // PDH_CSTATUS_VALID_DATA, NEW_DATA
                items.Add((Marshal.PtrToStringUni(item.Name) ?? "", item.Value));
            }
            Works = true;
            return Busiest(items);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>
    /// Instance names look like "pid_1234_luid_0x0_0xD1F2_phys_0_eng_3_engtype_3D": add up the processes per engine
    /// (everything after the pid) and take the busiest engine, 0..1.
    /// </summary>
    internal static double Busiest(IEnumerable<(string Name, double Percent)> instances)
    {
        var perEngine = new Dictionary<string, double>();
        foreach (var (name, percent) in instances)
        {
            int at = name.IndexOf("_luid_", StringComparison.OrdinalIgnoreCase);
            string engine = at >= 0 ? name[at..] : name;
            perEngine[engine] = perEngine.GetValueOrDefault(engine) + percent;
        }
        return perEngine.Count == 0 ? 0 : Math.Clamp(perEngine.Values.Max() / 100, 0, 1);
    }

    private void Close()
    {
        if (_query != IntPtr.Zero) PdhCloseQuery(_query);
        _query = _counter = IntPtr.Zero;
    }

    public void Dispose() => Close();

    private const uint PDH_FMT_DOUBLE = 0x00000200;
    private const int PDH_MORE_DATA = unchecked((int)0x800007D2);

    [StructLayout(LayoutKind.Sequential)]
    private struct PDH_FMT_COUNTERVALUE_ITEM
    {
        public IntPtr Name;
        public uint CStatus;
        public double Value; // the union's double; aligned to 8 after CStatus
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhOpenQuery(string? source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] private static extern int PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint size, out uint count, IntPtr items);
    [DllImport("pdh.dll")] private static extern int PdhCloseQuery(IntPtr query);
}
