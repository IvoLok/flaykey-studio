using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace KeyboardStudio.Services;

/// <summary>
/// Switches a keyboard between profiles, and optionally picks the profile from the app in the foreground.
/// A switch only rewrites the parts of the keyboard's configuration that differ, and each one is backed up first.
/// </summary>
public static class ProfileManager
{
    /// <summary>Raised when a device's settings were replaced wholesale (profile switch, backup restore, import), so pages reload.</summary>
    public static event Action<DeviceContext>? DataReplaced;

    public static void NotifyReplaced(DeviceContext d) => DataReplaced?.Invoke(d);

    /// <summary>Profile names are unique per keyboard; returns <paramref name="name"/> or "name (2)", "name (3)"...</summary>
    public static string UniqueName(DeviceSettings s, string name, Profile? except = null)
    {
        name = string.IsNullOrWhiteSpace(name) ? "Profile" : name.Trim();
        string candidate = name;
        for (int i = 2; s.Profiles.Any(p => p != except && string.Equals(p.Name, candidate, StringComparison.OrdinalIgnoreCase)); i++)
            candidate = $"{name} ({i})";
        return candidate;
    }

    /// <summary>
    /// Makes <paramref name="target"/> the active profile: the current edits are kept in the old profile, the pages show
    /// the new one, and if the keyboard is connected the parts that differ are written. Returns a status line.
    /// </summary>
    public static async Task<SwitchResult> SwitchAsync(DeviceContext d, Profile target, bool automatic = false)
    {
        var s = d.Settings;
        if (!automatic) AutoSwitcher.NoteManual(d, target);
        if (s.ActiveProfile != target.Name)
        {
            s.Save(); // stores the current edits in the profile being left
            s.LoadSetup(target.Setup);
            s.ActiveProfile = target.Name;
            s.Save();
            NotifyReplaced(d);
        }
        if (!d.Service.IsConnected)
            return new(false, $"Switched to \"{target.Name}\". Connect the keyboard by USB and press \"Send\" to put it on the keyboard.");
        bool ok = await d.Service.SendSetupAsync(s.CurrentSetup(), $"Profile: {target.Name}");
        return new(ok, ok ? $"\"{target.Name}\" is on the keyboard." : d.Service.Status);
    }

    /// <summary>Loads a backup into the app and writes the parts that differ from the keyboard.</summary>
    public static async Task<string> RestoreAsync(DeviceContext d, Backup b)
    {
        var s = d.Settings;
        s.LoadSetup(b.Setup);
        s.Save();
        NotifyReplaced(d);
        if (!d.Service.IsConnected)
            return "Loaded into the app. Connect the keyboard by USB and press \"Send\" to put it on the keyboard.";
        bool ok = await d.Service.SendSetupAsync(s.CurrentSetup(), $"Restored backup from {b.Time:g}");
        return ok ? $"Restored the setup from {b.Time:g}." : d.Service.Status;
    }
}

/// <summary>
/// Watches the foreground window and switches each keyboard (with auto-switch on) to the profile that lists that app;
/// when no profile lists it, goes back to the profile picked by hand. Only process names are read.
/// </summary>
public static class AutoSwitcher
{
    /// <summary>How long an app must stay in front before switching, so alt-tabbing past it doesn't rewrite the keyboard.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(2);

    private static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private static readonly Dictionary<string, string?> Manual = new();
    private static readonly HashSet<string> SwitchedAutomatically = new();
    private static readonly HashSet<string> Running = new();
    private static string? _candidate;
    private static DateTime _since;
    private static readonly int OwnPid = Environment.ProcessId;

    public static void Start()
    {
        Timer.Tick += async (_, _) => await TickAsync();
        Timer.Start();
    }

    /// <summary>The profile picked by hand, which auto-switching returns to.</summary>
    public static void NoteManual(DeviceContext d, Profile p)
    {
        Manual[d.Model.Id] = p.Name;
        SwitchedAutomatically.Remove(d.Model.Id);
    }

    /// <summary>Normalizes what the user typed: "Game.exe " -> "game".</summary>
    public static string NormalizeApp(string name)
    {
        name = name.Trim().Trim('"');
        name = System.IO.Path.GetFileName(name);
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return name.ToLowerInvariant();
    }

    /// <summary>Process names of the apps that have a window, for the "add app" picker.</summary>
    public static List<string> WindowedApps()
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.Id != OwnPid && p.MainWindowHandle != IntPtr.Zero) names.Add(p.ProcessName.ToLowerInvariant());
            }
            catch (Exception)
            {
                // Exited or protected process.
            }
            finally
            {
                p.Dispose();
            }
        }
        return names.ToList();
    }

    private static string? ForegroundApp()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return null;
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0 || pid == OwnPid) return null; // opening Keyboard Studio itself never switches
        try
        {
            using var p = Process.GetProcessById((int)pid);
            return p.ProcessName.ToLowerInvariant();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static async Task TickAsync()
    {
        if (!App.Devices.Any(d => d.Settings.AutoSwitchProfiles)) return;
        var app = ForegroundApp();
        if (app is null) return;
        if (app != _candidate)
        {
            _candidate = app;
            _since = DateTime.Now;
            return;
        }
        if (DateTime.Now - _since < Settle) return;

        foreach (var d in App.Devices)
        {
            var s = d.Settings;
            string id = d.Model.Id;
            if (!s.AutoSwitchProfiles || s.Profiles.Count == 0 || !d.Service.IsConnected || d.Service.IsBusy || Running.Contains(id)) continue;

            var match = s.Profiles.FirstOrDefault(p => p.Apps.Contains(app));
            Profile? target;
            if (match is not null)
            {
                if (!SwitchedAutomatically.Contains(id)) Manual[id] = s.ActiveProfile;
                target = match;
            }
            else
            {
                if (!SwitchedAutomatically.Contains(id)) continue; // the user's own pick stays
                target = s.Profiles.FirstOrDefault(p => p.Name == Manual.GetValueOrDefault(id));
                if (target is null) continue;
            }
            if (target.Name == s.ActiveProfile)
            {
                // Already showing it; never push edits the user hasn't sent yet on their behalf.
                if (match is null) SwitchedAutomatically.Remove(id);
                continue;
            }

            Running.Add(id);
            try
            {
                await ProfileManager.SwitchAsync(d, target, automatic: true);
                if (match is not null) SwitchedAutomatically.Add(id);
                else SwitchedAutomatically.Remove(id);
            }
            finally
            {
                Running.Remove(id);
            }
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
}

/// <summary>Outcome of a profile switch: whether it reached the keyboard, and a line to show.</summary>
public sealed record SwitchResult(bool Sent, string Message);
