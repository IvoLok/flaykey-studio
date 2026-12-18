using System.Diagnostics;
using System.Runtime.InteropServices;

namespace KeyboardStudio.Services.Live;

/// <summary>
/// Tells a short sound (a notification ping) from longer sound in one audio stream's level meter. A ping is a burst
/// of <see cref="MinMs"/>..<see cref="MaxMs"/> followed by <see cref="QuietMs"/> of quiet. Pure logic, for the tests.
/// </summary>
public sealed class PingDetector
{
    public const float Loud = 0.02f, Quiet = 0.01f;
    public const int MinMs = 100, MaxMs = 700, QuietMs = 200;

    private long? _start;
    private long _lastLoud;

    /// <summary>Feeds one meter reading at <paramref name="ms"/>; true when a ping just ended.</summary>
    public bool Feed(float peak, long ms)
    {
        if (peak >= Loud || (_start is not null && peak >= Quiet))
        {
            _start ??= ms;
            _lastLoud = ms;
            return false;
        }
        if (_start is not { } start || ms - _lastLoud < QuietMs) return false;
        long length = _lastLoud - start;
        _start = null;
        return length is >= MinMs and <= MaxMs;
    }
}

/// <summary>
/// Discord doesn't blink its taskbar button while you're in a game, but it still plays its message sound. Discord plays
/// UI sounds (message pings) through its audio helper process (Chromium's audio service) and voice chat through the
/// main window's process, so only the helper's stream is watched: voice never triggers a pulse. Only levels are read.
/// </summary>
public static class DiscordPings
{
    private static Thread? _thread;

    public static void Start()
    {
        if (_thread is not null) return;
        _thread = new Thread(Run) { IsBackground = true, Name = "Discord pings" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    private static bool Wanted() => App.Devices.Any(d => d.Live is not null && d.Settings.Live.DiscordSoundAlert);

    private static void Run()
    {
        var helpers = new Dictionary<uint, bool>(); // pid -> is Discord's audio helper
        var streams = new List<(uint Pid, IAudioMeterInformation Meter, PingDetector Detector)>();
        var clock = Stopwatch.StartNew();
        long nextScan = 0;
        while (true)
        {
            try
            {
                if (!Wanted())
                {
                    streams.Clear();
                    Thread.Sleep(1000);
                    continue;
                }
                long now = clock.ElapsedMilliseconds;
                if (now >= nextScan)
                {
                    Scan(streams, helpers);
                    nextScan = now + 3000;
                }
                bool ping = false;
                foreach (var (_, meter, detector) in streams)
                    if (meter.GetPeakValue(out float peak) == 0 && detector.Feed(peak, now)) ping = true;
                if (ping) Pulse();
                Thread.Sleep(streams.Count == 0 ? 500 : 25);
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidComObjectException)
            {
                // The speakers changed or a stream went away: look again.
                streams.Clear();
                nextScan = 0;
                Thread.Sleep(1000);
            }
        }
    }

    /// <summary>Finds the audio streams on the default speakers that belong to Discord's audio helper.</summary>
    private static void Scan(List<(uint Pid, IAudioMeterInformation Meter, PingDetector Detector)> streams, Dictionary<uint, bool> helpers)
    {
        var device = CoreAudio.DefaultEndpoint(CoreAudio.Render);
        var manager = device is null ? null : CoreAudio.Activate<IAudioSessionManager2>(device);
        var found = new List<(uint, IAudioMeterInformation, PingDetector)>();
        if (manager is not null && manager.GetSessionEnumerator(out var sessions) == 0 && sessions.GetCount(out int count) == 0)
        {
            for (int i = 0; i < count; i++)
            {
                if (sessions.GetSession(i, out var session) != 0 || session is not IAudioSessionControl2 control) continue;
                if (control.GetProcessId(out uint pid) != 0 || pid == 0) continue;
                if (!helpers.TryGetValue(pid, out bool helper)) helpers[pid] = helper = IsDiscordAudioHelper(pid);
                if (!helper || session is not IAudioMeterInformation meter) continue;
                // Keep the detector of a stream already watched, so a ping isn't cut in half by the rescan.
                var old = streams.FirstOrDefault(s => s.Pid == pid);
                found.Add((pid, meter, old.Detector ?? new PingDetector()));
            }
        }
        streams.Clear();
        streams.AddRange(found);
    }

    private static void Pulse()
    {
        foreach (var d in App.Devices)
            if (d.Live is { } live && d.Settings.Live.DiscordSoundAlert)
                live.Attention(AttentionWatcher.ColorFor(d.Settings.Live, "discord"));
    }

    internal static bool IsDiscordAudioHelper(uint pid)
    {
        try
        {
            using var p = Process.GetProcessById((int)pid);
            if (!p.ProcessName.Equals("Discord", StringComparison.OrdinalIgnoreCase)
                && !p.ProcessName.StartsWith("DiscordPTB", StringComparison.OrdinalIgnoreCase)
                && !p.ProcessName.StartsWith("DiscordCanary", StringComparison.OrdinalIgnoreCase)) return false;
            return CommandLine(p) is { } cl && IsAudioHelperCommandLine(cl);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    internal static bool IsAudioHelperCommandLine(string commandLine) =>
        commandLine.Contains("--utility-sub-type=audio.mojom.AudioService", StringComparison.OrdinalIgnoreCase);

    /// <summary>Another process's command line (Windows 8.1 and later; works for processes of the same user).</summary>
    private static string? CommandLine(Process p)
    {
        IntPtr handle = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, p.Id);
        if (handle == IntPtr.Zero) return null;
        try
        {
            int size = 4096;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                var buffer = Marshal.AllocHGlobal(size);
                try
                {
                    int status = NtQueryInformationProcess(handle, 60 /* ProcessCommandLineInformation */, buffer, size, out int needed);
                    if (status == 0)
                    {
                        // A UNICODE_STRING: length in bytes, then a pointer to the text (inside the same buffer).
                        int length = Marshal.ReadInt16(buffer) & 0xFFFF;
                        var text = Marshal.ReadIntPtr(buffer, IntPtr.Size);
                        return Marshal.PtrToStringUni(text, length / 2);
                    }
                    if (needed <= size) return null;
                    size = needed;
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            return null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(IntPtr process, int infoClass, IntPtr info, int size, out int returned);
}
