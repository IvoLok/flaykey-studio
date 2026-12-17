using System.Runtime.InteropServices;

namespace KeyboardStudio.Services.Live;

/// <summary>Total CPU load 0..1 from GetSystemTimes, sampled every half second and smoothed.</summary>
internal sealed class CpuMeter
{
    private long _idle, _kernel, _user;
    private DateTime _last = DateTime.MinValue;
    private double _target;

    /// <summary>The smoothed load, 0 (idle) .. 1 (all cores busy).</summary>
    public double Load { get; private set; }

    /// <summary>Call every frame; takes a new sample every 500 ms and eases toward it.</summary>
    public void Update()
    {
        if (DateTime.Now - _last >= TimeSpan.FromMilliseconds(500) && GetSystemTimes(out var idle, out var kernel, out var user))
        {
            long di = idle - _idle, dk = kernel - _kernel, du = user - _user;
            // Kernel time includes idle time.
            if (_last != DateTime.MinValue && dk + du > 0) _target = Math.Clamp(1 - (double)di / (dk + du), 0, 1);
            (_idle, _kernel, _user, _last) = (idle, kernel, user, DateTime.Now);
        }
        Load += (_target - Load) * 0.08;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out long idleTime, out long kernelTime, out long userTime);
}
