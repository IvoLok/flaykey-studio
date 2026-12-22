using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;

namespace KeyboardStudio.Services.Live;

/// <summary>One reading from HWiNFO: what it is, its label as HWiNFO shows it, and the value in volts or °C.</summary>
public readonly record struct HwReading(string Label, double Value);

/// <summary>The CPU readings FlayKey uses: package temperature and core voltage, each null if HWiNFO doesn't show it.</summary>
public readonly record struct CpuSensors(HwReading? Temperature, HwReading? Voltage);

/// <summary>
/// CPU temperature and voltage from HWiNFO64, which reads the hardware with its own signed driver and, with "Shared
/// Memory Support" on, publishes its readings in a shared memory block. FlayKey only reads that block: it installs no
/// driver and never touches the hardware. The layout is HWiNFO's documented one (HWiNFO_SENS_SM2).
/// </summary>
public static class HwInfo
{
    public const string FolderDefault = @"C:\Program Files\HWiNFO64";
    private const string SharedName = @"Global\HWiNFO_SENS_SM2";
    private const uint Signature = 0x53695748; // "HWiS"; "DEAD" once HWiNFO stopped sharing

    /// <summary>HWiNFO64.exe if installed (Uninstall entry or the usual folder), else null.</summary>
    public static string? Exe()
    {
        foreach (var root in new[] { Microsoft.Win32.Registry.LocalMachine, Microsoft.Win32.Registry.CurrentUser })
            foreach (var path in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
            {
                using var key = root.OpenSubKey(path);
                if (key is null) continue;
                foreach (var name in key.GetSubKeyNames())
                {
                    using var app = key.OpenSubKey(name);
                    if (app?.GetValue("DisplayName") is string display && display.Contains("HWiNFO", StringComparison.OrdinalIgnoreCase)
                        && app.GetValue("InstallLocation") is string folder && File.Exists(Path.Combine(folder, "HWiNFO64.exe")))
                        return Path.Combine(folder, "HWiNFO64.exe");
                }
            }
        var usual = Path.Combine(FolderDefault, "HWiNFO64.exe");
        return File.Exists(usual) ? usual : null;
    }

    public static bool Running() => Process.GetProcessesByName("HWiNFO64").Length > 0;

    /// <summary>How long HWiNFO has been running, or null if it isn't (or Windows won't say: it may run as administrator).</summary>
    public static TimeSpan? RunningFor()
    {
        foreach (var p in Process.GetProcessesByName("HWiNFO64"))
            using (p)
            {
                try { return DateTime.Now - p.StartTime; }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            }
        return null;
    }

    /// <summary>Whether HWiNFO64.INI next to <paramref name="exe"/> already has sharing on.</summary>
    public static bool SharingConfigured(string exe)
    {
        var ini = Path.Combine(Path.GetDirectoryName(exe)!, "HWiNFO64.INI");
        try
        {
            return File.Exists(ini) && File.ReadAllLines(ini).Any(l => l.Trim().Equals("SensorsSM=1", StringComparison.OrdinalIgnoreCase));
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// The settings FlayKey changes in HWiNFO64.INI: shared memory on, and start in the sensors window
    /// (SensorsOnly, as HWiNFO saves it after a Sensors-only start). Everything else in the file is kept.
    /// </summary>
    internal static readonly (string Key, string Value)[] IniChanges = [("SensorsSM", "1"), ("SensorsOnly", "1")];

    /// <summary>Returns the INI text with <see cref="IniChanges"/> set in its [Settings] section (added if missing).</summary>
    internal static string WithSharing(string ini)
    {
        var lines = ini.Replace("\r\n", "\n").Split('\n').ToList();
        if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        int section = lines.FindIndex(l => l.Trim().Equals("[Settings]", StringComparison.OrdinalIgnoreCase));
        if (section < 0)
        {
            lines.Insert(0, "[Settings]");
            section = 0;
        }
        int end = lines.FindIndex(section + 1, l => l.TrimStart().StartsWith('['));
        if (end < 0) end = lines.Count;
        foreach (var (key, value) in IniChanges)
        {
            int at = lines.FindIndex(section + 1, end - section - 1, l => l.Split('=')[0].Trim().Equals(key, StringComparison.OrdinalIgnoreCase));
            if (at >= 0) lines[at] = $"{key}={value}";
            else lines.Insert(end++, $"{key}={value}");
        }
        return string.Join("\r\n", lines) + "\r\n";
    }

    /// <summary>
    /// Runs as administrator (FlayKey started with --hwinfo-setup): backs up HWiNFO64.INI once, turns sharing on,
    /// then starts HWiNFO (as administrator too, so no second prompt). Returns an error message or null.
    /// </summary>
    public static string? SetUpElevated()
    {
        var exe = Exe();
        if (exe is null) return "HWiNFO64 isn't installed.";
        var ini = Path.Combine(Path.GetDirectoryName(exe)!, "HWiNFO64.INI");
        try
        {
            string text = File.Exists(ini) ? File.ReadAllText(ini) : "";
            var backup = ini + ".keyglow-backup";
            if (File.Exists(ini) && !File.Exists(backup)) File.Copy(ini, backup);
            // HWiNFO writes its INI when it closes, so a running copy would undo the change: close it first.
            foreach (var p in Process.GetProcessesByName("HWiNFO64"))
            {
                p.CloseMainWindow();
                if (!p.WaitForExit(5000)) { p.Kill(); p.WaitForExit(3000); }
            }
            text = File.Exists(ini) ? File.ReadAllText(ini) : text;
            File.WriteAllText(ini, WithSharing(text), Encoding.ASCII);
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! });
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return ex.Message;
        }
    }

    /// <summary>Asks Windows to run the setup as administrator (one UAC prompt). False if the prompt was declined.</summary>
    public static bool StartSetup()
    {
        try
        {
            var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--hwinfo-setup") { UseShellExecute = true, Verb = "runas" });
            return p is not null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false; // declined
        }
    }

    /// <summary>Starts HWiNFO (it asks for administrator rights itself).</summary>
    public static bool Start()
    {
        var exe = Exe();
        if (exe is null) return false;
        try
        {
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! });
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    /// <summary>All of HWiNFO's current readings, or null when it isn't sharing (not running, sharing off or timed out).</summary>
    public static List<(int Type, string Sensor, string Label, double Value)>? ReadAll()
    {
        try
        {
            using var map = MemoryMappedFile.OpenExisting(SharedName, MemoryMappedFileRights.Read);
            using var v = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            if (v.ReadUInt32(0) != Signature) return null;
            uint sensorOffset = v.ReadUInt32(20), sensorSize = v.ReadUInt32(24), sensorCount = v.ReadUInt32(28);
            uint readingOffset = v.ReadUInt32(32), readingSize = v.ReadUInt32(36), readingCount = v.ReadUInt32(40);
            var sensors = new string[sensorCount];
            for (uint i = 0; i < sensorCount; i++) sensors[i] = Text(v, sensorOffset + i * sensorSize + 8 + 128, 128); // user name
            var result = new List<(int, string, string, double)>((int)readingCount);
            for (uint i = 0; i < readingCount; i++)
            {
                long at = readingOffset + i * readingSize;
                int type = v.ReadInt32(at);
                uint sensor = v.ReadUInt32(at + 4);
                string label = Text(v, at + 140, 128); // user label
                double value = v.ReadDouble(at + 284);
                result.Add((type, sensor < sensors.Length ? sensors[sensor] : "", label, value));
            }
            return result;
        }
        catch (Exception ex) when (ex is FileNotFoundException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static string Text(MemoryMappedViewAccessor v, long at, int max)
    {
        var bytes = new byte[max];
        v.ReadArray(at, bytes, 0, max);
        int end = Array.IndexOf(bytes, (byte)0);
        return Encoding.Latin1.GetString(bytes, 0, end < 0 ? max : end);
    }

    private const int TypeTemperature = 1, TypeVoltage = 2;

    /// <summary>
    /// Picks the CPU temperature (package, else the hottest core) and core voltage: the voltage measured at the CPU by
    /// the board or VRM (Vcore, VR VOUT), else what the CPU asks for (VID).
    /// </summary>
    public static CpuSensors Pick(IReadOnlyList<(int Type, string Sensor, string Label, double Value)> all)
    {
        HwReading? First(int type, params string[] labels)
        {
            foreach (var want in labels)
                foreach (var r in all)
                    if (r.Type == type && r.Label.Equals(want, StringComparison.OrdinalIgnoreCase) && r.Value > 0)
                        return new HwReading(r.Label, r.Value);
            return null;
        }
        var temp = First(TypeTemperature, "CPU Package", "Core Max", "CPU (Tctl/Tdie)", "CPU");
        var volt = First(TypeVoltage, "Vcore", "VR VOUT", "CPU Core Voltage", "CPU Core", "Core VIDs (avg)", "Core VID", "CPU Core VID");
        return new CpuSensors(temp, volt);
    }
}

/// <summary>
/// Reads HWiNFO once a second on a background thread while something asks for it (<see cref="Want"/>), and decides
/// when to warn: a value at or over its limit for two readings in a row (one short spike doesn't count), then again
/// every 30 s while it stays there.
/// </summary>
public static class HwInfoMonitor
{
    private static readonly object Lock = new();
    private static Thread? _thread;
    private static long _wantedTicks;
    private static CpuSensors? _latest;
    private static DateTime _latestAt = DateTime.MinValue;

    /// <summary>The latest CPU readings, or null when HWiNFO isn't sharing (or nothing asked for a while).</summary>
    public static CpuSensors? Latest
    {
        get { lock (Lock) return DateTime.Now - _latestAt < TimeSpan.FromSeconds(5) ? _latest : null; }
    }

    /// <summary>Call while the readings are needed; polling stops 10 s after the last call.</summary>
    public static void Want()
    {
        Interlocked.Exchange(ref _wantedTicks, DateTime.Now.Ticks);
        lock (Lock)
        {
            if (_thread is { IsAlive: true }) return;
            _thread = new Thread(Run) { IsBackground = true, Name = "HWiNFO readings" };
            _thread.Start();
        }
    }

    private static void Run()
    {
        while (DateTime.Now.Ticks - Interlocked.Read(ref _wantedTicks) < TimeSpan.TicksPerSecond * 10)
        {
            var all = HwInfo.ReadAll();
            lock (Lock)
            {
                if (all is not null)
                {
                    _latest = HwInfo.Pick(all);
                    _latestAt = DateTime.Now;
                }
            }
            Thread.Sleep(1000);
        }
    }
}

/// <summary>
/// Turns readings into a warning that lasts: on after two readings in a row at or over the limit (one spike doesn't
/// count), off only once a reading is back under the limit by <c>margin</c> (so a value hovering at the line doesn't
/// flicker it), or when there is no reading.
/// </summary>
public sealed class LimitWatch
{
    private int _over;

    /// <summary>Whether the warning is on.</summary>
    public bool Active { get; private set; }

    /// <summary>Feeds one new reading (once per HWiNFO update); true when the warning just came on.</summary>
    public bool Feed(double? value, double limit, double margin)
    {
        if (value is not { } v)
        {
            _over = 0;
            Active = false;
            return false;
        }
        if (v >= limit)
        {
            if (Active || ++_over < 2) return false;
            Active = true;
            return true;
        }
        _over = 0;
        if (Active && v < limit - margin) Active = false;
        return false;
    }
}
