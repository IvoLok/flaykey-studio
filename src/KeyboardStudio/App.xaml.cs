using System.IO;
using System.Threading;
using System.Windows;
using KeyboardStudio.Services;
using Sonix.Keyboard;

namespace KeyboardStudio;

/// <summary>One supported keyboard: its profile, its saved settings and the service that talks to it.</summary>
public sealed record DeviceContext(KeyboardModel Model, DeviceSettings Settings, KeyboardService Service)
{
    /// <summary>Live lighting (music visualizer, animations, alerts), for keyboards that support the real-time stream.</summary>
    public Services.Live.LiveEngine? Live { get; set; }
}

public partial class App : Application
{
    /// <summary>One instance per data folder: a test copy (KEYBOARDSTUDIO_HOME) can run next to the real app.</summary>
    private static readonly string InstanceName = "KeyboardStudio.SingleInstance" + (AppSettings.IsSandboxed
        ? "." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(AppSettings.Folder.ToLowerInvariant())))[..12]
        : "");
    private Mutex? _mutex;
    private EventWaitHandle? _showSignal;
    private TrayIcon? _tray;
    private readonly HashSet<string> _lowBatteryWarned = new();

    /// <summary>App-wide preferences.</summary>
    public static AppSettings Settings { get; private set; } = new();

    /// <summary>Every supported keyboard, connected or not; each is watched by its own service.</summary>
    public static IReadOnlyList<DeviceContext> Devices { get; private set; } = [];

    /// <summary>The keyboard the window is showing.</summary>
    public static DeviceContext ActiveDevice { get; private set; } = null!;

    public static KeyboardModel Model => ActiveDevice.Model;
    public static DeviceSettings Device => ActiveDevice.Settings;
    public static KeyboardService Keyboard => ActiveDevice.Service;

    /// <summary>Raised after <see cref="Select"/> switched to another keyboard.</summary>
    public static event Action? CurrentChanged;

    public static void Select(KeyboardModel model)
    {
        var next = Devices.First(d => d.Model == model);
        if (next == ActiveDevice) return;
        ActiveDevice = next;
        Settings.LastDevice = model.Id;
        Settings.Save();
        CurrentChanged?.Invoke();
    }

    /// <summary>The program's earlier names: KeyboardStudio.exe up to 1.0, KeyGlowStudio.exe up to 1.2.</summary>
    internal static readonly string[] OldExeNames = { "KeyboardStudio.exe", "KeyGlowStudio.exe" };

    /// <summary>
    /// An older app restarts its own name after an update (install.cmd refreshes that file with the new build for this):
    /// started under an old name with FlayKeyStudio.exe next to it, this starts FlayKeyStudio.exe instead and quits.
    /// Started as FlayKeyStudio.exe, it removes the leftover old files.
    /// </summary>
    private static bool HandOverToNewName(string[] args)
    {
        try
        {
            if (Environment.ProcessPath is not { } self) return false;
            string dir = Path.GetDirectoryName(self)!;
            string newExe = Path.Combine(dir, "FlayKeyStudio.exe");
            if (OldExeNames.Contains(Path.GetFileName(self), StringComparer.OrdinalIgnoreCase) && File.Exists(newExe))
            {
                var start = new System.Diagnostics.ProcessStartInfo(newExe) { UseShellExecute = false, WorkingDirectory = dir };
                foreach (var a in args) start.ArgumentList.Add(a);
                System.Diagnostics.Process.Start(start);
                return true;
            }
            var leftovers = OldExeNames.Select(n => Path.Combine(dir, n)).Where(File.Exists).ToList();
            if (string.Equals(Path.GetFileName(self), "FlayKeyStudio.exe", StringComparison.OrdinalIgnoreCase) && leftovers.Count > 0)
                Task.Run(async () =>
                {
                    // An old copy may still be closing after handing over.
                    for (int i = 0; i < 20 && leftovers.Any(File.Exists); i++)
                    {
                        foreach (var old in leftovers.Where(File.Exists))
                            try { File.Delete(old); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                        await Task.Delay(500);
                    }
                });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { }
        return false;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        // Drawn by the CPU, not the graphics card: on GPU rendering WPF leaves faint 1-px lines along the edges of
        // every scroll area that cuts off content (page edges, the menu, text boxes). Measured on this app's kind of
        // screens: no more CPU than GPU rendering, also with the live keyboard preview running at 25 fps.
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        // Started as administrator by "Set up HWiNFO": change HWiNFO's settings, start it, and quit (no window, no keyboard).
        if (e.Args.Contains("--hwinfo-setup"))
        {
            if (Services.Live.HwInfo.SetUpElevated() is { } error)
                MessageBox.Show("Couldn't set up HWiNFO: " + error, "FlayKey Studio", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown();
            return;
        }
        if (HandOverToNewName(e.Args))
        {
            Shutdown();
            return;
        }
        _mutex = new Mutex(true, InstanceName, out bool first);
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName + ".Show");
        if (!first)
        {
            // Already running: ask that instance to show its window, then quit.
            _showSignal.Set();
            Shutdown();
            return;
        }

        base.OnStartup(e);
        Settings = AppSettings.Load();
        ThemeManager.Apply(Settings);
        if (Settings.MigratedFromLegacy && Settings.StartWithWindows && !AppSettings.IsSandboxed) Autostart.ReplaceLegacy();

        Devices = KeyboardModel.All.Select(m =>
        {
            var s = DeviceSettings.Load(m);
            var d = new DeviceContext(m, s, new KeyboardService(m, Settings, s));
            // Set before anything keys a dictionary by the record (its hash includes Live). Plays the live effect if it was playing when the app closed.
            if (m.RealtimeLighting) d.Live = new Services.Live.LiveEngine(d);
            return d;
        }).ToList();

        // Show the keyboard used last, unless only another one is plugged in.
        var connected = SonixKeyboard.DetectAll();
        var last = KeyboardModel.ById(Settings.LastDevice);
        var start = last is not null && (connected.Count == 0 || connected.Contains(last)) ? last : connected.FirstOrDefault() ?? KeyboardModel.All[0];
        ActiveDevice = Devices.First(d => d.Model == start);

        var window = new MainWindow();
        MainWindow = window;
        _tray = new TrayIcon(ShowMain, ExitApp);

        bool minimized = e.Args.Contains("--minimized") && Settings.StartMinimized;
        if (!minimized) window.Show();

        new Thread(() =>
        {
            while (_showSignal.WaitOne())
                Dispatcher.Invoke(ShowMain);
        }) { IsBackground = true }.Start();

        foreach (var d in Devices)
        {
            var device = d;
            device.Service.BatteryChanged += () => Dispatcher.Invoke(() => OnBatteryChanged(device));
            device.Service.Start();
        }
        AutoSwitcher.Start();
        Services.Live.AttentionWatcher.Start();
        Services.Live.DiscordPings.Start();
        Services.Live.TypingWatcher.Start();
        Services.Live.EffectHotkeys.Update();
        Services.Layers.SoftLayers.Start();
        ReleaseCheck.Changed += NotifyNewVersion;
        ReleaseCheck.Start();
        UpdateTrayText();
    }

    /// <summary>One tray notification per new version; the bar on every page stays until it is installed or closed.</summary>
    private void NotifyNewVersion()
    {
        if (ReleaseCheck.Available is not { } v || Settings.NotifiedVersion == v.ToString()) return;
        Settings.NotifiedVersion = v.ToString();
        Settings.Save();
        _tray?.Notify($"FlayKey Studio {v} is out", "Click to open the download page.", click: ReleaseCheck.OpenPage);
    }

    private void UpdateTrayText()
    {
        var parts = Devices.Where(d => d.Service.BatteryPercent is not null)
            .Select(d => $"{d.Model.ShortName} {d.Service.BatteryPercent}%{(d.Service.IsWireless ? "" : $" ({BatteryFormat.Age(d.Service)})")}");
        _tray?.SetText(string.Join(" · ", new[] { "FlayKey Studio" }.Concat(parts)));
    }

    private void OnBatteryChanged(DeviceContext d)
    {
        UpdateTrayText();
        var kb = d.Service;
        if (!kb.IsWireless || kb.BatteryPercent is not int pct) return;
        int threshold = Settings.BatteryWarnPercent;
        if (Settings.BatteryWarn && pct < threshold && _lowBatteryWarned.Add(d.Model.Id))
        {
            _tray?.Notify($"{d.Model.ShortName} battery low", $"{pct}% left. Plug in the USB cable to charge.", warning: true);
        }
        else if (pct >= threshold + 5)
        {
            _lowBatteryWarned.Remove(d.Model.Id); // re-arm after charging
        }
    }

    public void ShowMain()
    {
        var w = MainWindow;
        if (w is null) return;
        w.Show();
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
    }

    public void ExitApp()
    {
        Settings.Save();
        Services.KeyStats.Save();
        Services.Live.AttentionWatcher.Stop();
        Services.Layers.SoftLayers.Stop();
        foreach (var d in Devices)
        {
            d.Settings.Save();
            d.Live?.Dispose();
            d.Service.Dispose();
        }
        _tray?.Dispose();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
