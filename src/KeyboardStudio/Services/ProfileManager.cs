using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace KeyboardStudio.Services;

/// <summary>
/// Switches a keyboard between profiles, and optionally picks the profile from the app in the foreground.
/// A switch only rewrites the parts of the keyboard's configuration that differ, and each one is backed up first.
/// General profiles hold everything; lighting profiles only the lighting, keys profiles only keys, macros and options.
/// </summary>
public static class ProfileManager
{
    /// <summary>Raised when a device's settings were replaced wholesale (profile switch, backup restore, import), so pages reload.</summary>
    public static event Action<DeviceContext>? DataReplaced;

    /// <summary>Live-only lighting is on and can show now: per-key colors, the app drawing them over USB. Lighting is then not written.</summary>
    public static bool LiveOnly(DeviceContext? d) =>
        d is not null && (d.Live?.AppLighting == true // an app's own lighting (automatic switch): never written
            || d.Settings.LiveOnlyLighting && d.Settings.ActiveLighting == LightingKind.PerKey && d.Live?.CanDraw == true);

    public static void NotifyReplaced(DeviceContext d) => DataReplaced?.Invoke(d);

    /// <summary>Profile names are unique per keyboard and kind; returns <paramref name="name"/> or "name (2)", "name (3)"...</summary>
    public static string UniqueName(DeviceSettings s, string name, ProfileKind kind = ProfileKind.General, Profile? except = null)
    {
        name = string.IsNullOrWhiteSpace(name) ? "Profile" : name.Trim();
        string candidate = name;
        for (int i = 2; s.ProfilesOf(kind).Any(p => p != except && string.Equals(p.Name, candidate, StringComparison.OrdinalIgnoreCase)); i++)
            candidate = $"{name} ({i})";
        return candidate;
    }

    /// <summary>
    /// Makes <paramref name="target"/> the active profile of its kind: the current edits are kept in the profiles being
    /// left, the pages show the new one, and if the keyboard is connected the parts of its kind that differ are written.
    /// </summary>
    /// <param name="holdLighting">Don't write the lighting now (an overlay covers the keyboard); the rest is written.</param>
    public static async Task<SwitchResult> SwitchAsync(DeviceContext d, Profile target, bool automatic = false, bool holdLighting = false)
    {
        var s = d.Settings;
        if (!automatic) AutoSwitcher.NoteManual(d);
        var (lighting, keys) = s.PartsOf(target);
        bool change = target.Kind == ProfileKind.General
            ? s.ActiveProfile != target.Name || (lighting is not null && !s.IsActive(lighting)) || (keys is not null && !s.IsActive(keys))
            : !s.IsActive(target);
        if (change)
        {
            s.Save(); // stores the current edits in the profiles being left
            if (lighting is not null)
            {
                s.LoadSetup(lighting.Setup);
                s.ShowProfileLook(lighting.Setup);
            }
            if (keys is not null) s.LoadSetup(keys.Setup);
            s.Activate(target.Kind, target.Name);
            // Picked by hand while a general profile is on: it becomes that profile's choice. (An app's lighting is only
            // for while the app is in front.)
            if (!automatic && s.Active is { } general)
            {
                if (target.Kind == ProfileKind.Lighting) general.LightingProfile = target.Name;
                else if (target.Kind == ProfileKind.Keys) general.KeyProfile = target.Name;
            }
            s.Save();
            NotifyReplaced(d);
        }
        if (!d.Service.IsConnected)
            return new(false, $"Switched to \"{target.Name}\". Connect the keyboard by USB and press \"Send\" to put it on the keyboard.");
        // Only this kind's parts: a lighting switch never sends key edits that weren't sent yet, and the other way round.
        var send = Profile.Part(s.CurrentSetup(), target.Kind);
        if (holdLighting || LiveOnly(d)) send = Without(send, SetupSection.Lighting);
        if (!send.Sections.Any()) return new(true, $"Switched to \"{target.Name}\".");
        bool ok = await d.Service.SendSetupAsync(send, $"Profile: {target.Name}");
        return new(ok, ok ? $"\"{target.Name}\" is on the keyboard." : d.Service.Status);
    }

    private static KeyboardSetup Without(KeyboardSetup setup, SetupSection section)
    {
        var rest = new KeyboardSetup();
        foreach (var s in setup.Sections.Where(s => s != section)) rest.CopySection(setup, s);
        return rest;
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
/// Watches the foreground window and switches each keyboard (with auto-switch on) to the lighting profile that lists
/// that app; when none lists it, goes back to the lighting that was on before. Only lighting switches by itself: keys and
/// macros are rewritten only when picked by hand, to spare the keyboard's memory. Only process names are read.
/// </summary>
public static class AutoSwitcher
{

    private static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromMilliseconds(200) };

    /// <summary>Keyboards showing an app's lighting profile, drawn live by the app (never written: the keyboard keeps its own).</summary>
    private static readonly HashSet<string> HeldLighting = new();

    /// <summary>Per keyboard: the lighting profile that was on before an app switched it, to go back to.</summary>
    private static readonly Dictionary<string, string?> Home = new();
    private static readonly HashSet<string> Running = new();
    private static readonly int OwnPid = Environment.ProcessId;

    public static void Start()
    {
        Timer.Tick += async (_, _) => await TickAsync();
        Timer.Start();
    }

    /// <summary>A profile picked by hand (or auto-switching just turned on): that is what to come back to from now on.</summary>
    public static void NoteManual(DeviceContext d)
    {
        Home.Remove(d.Model.Id);
        StopLive(d);
    }

    /// <summary>Stops drawing an app's lighting live; whatever is picked now goes through the normal write.</summary>
    private static void StopLive(DeviceContext d)
    {
        HeldLighting.Remove(d.Model.Id);
        if (d.Live is { } live) live.AppLighting = false;
    }

    /// <summary>Whether a lighting profile can be drawn live instead of written: per-key colors or its own live effect, keyboard on USB.</summary>
    private static bool CanShowLive(DeviceContext d, Profile p)
    {
        var part = Profile.Part(d.Settings.SetupOf(p), ProfileKind.Lighting);
        return d.Live?.CanDraw == true && (part.Lighting == LightingKind.PerKey || part.Live is { On: true });
    }

    /// <summary>"wow.exe", "C:\Games\Wow.exe" → "wow": how apps are named in profiles.</summary>
    public static string NormalizeApp(string name)
    {
        name = name.Trim().Trim('"');
        name = System.IO.Path.GetFileName(name);
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return name.ToLowerInvariant();
    }

    private static string? ForegroundApp()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return null;
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0 || pid == OwnPid) return null; // opening FlayKey Studio itself never switches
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
        // Automatic switching turned off while an app's lighting was drawn live: back to the keyboard's own.
        foreach (var d in App.Devices)
            if (!d.Settings.AutoSwitchProfiles && d.Live?.AppLighting == true) StopLive(d);
        if (!App.Devices.Any(d => d.Settings.AutoSwitchProfiles)) return;
        var app = ForegroundApp();
        if (app is null) return;

        foreach (var d in App.Devices)
        {
            var s = d.Settings;
            string id = d.Model.Id;
            if (!s.AutoSwitchProfiles || s.Profiles.Count == 0 || !d.Service.IsConnected || d.Service.IsBusy || Running.Contains(id)) continue;

            var match = s.ProfilesOf(ProfileKind.Lighting).FirstOrDefault(p => p.Apps.Contains(app));
            Profile? target;
            if (match is not null)
            {
                if (!Home.ContainsKey(id)) Home[id] = s.ActiveLightingProfile;
                target = match;
            }
            else if (Home.TryGetValue(id, out var home))
            {
                target = s.Find(ProfileKind.Lighting, home);
                if (target is null)
                {
                    Home.Remove(id);
                    continue;
                }
            }
            else continue; // the user's own pick stays
            // Automatic switches never write to the keyboard: an app's lighting is drawn live by the app while it runs,
            // and the keyboard's memory keeps the user's own lighting. One the app can't draw (a built-in effect, or no
            // USB cable for live drawing) is skipped: the keyboard just keeps what it shows.
            bool live = d.Live?.CoversKeyboard == true || CanShowLive(d, match ?? target);
            if (match is not null && !live && !s.IsActive(match)) continue;

            // Already showing them: never push edits the user hasn't sent yet on their behalf.
            if (s.IsActive(target))
            {
                if (match is null) Home.Remove(id);
                continue;
            }

            Running.Add(id);
            try
            {
                if (match is not null) HeldLighting.Add(id);
                else HeldLighting.Remove(id);
                // Lighting edits not saved yet stay in the profile being left rather than being lost.
                if (s.Unsaved(SetupSection.Lighting)) s.SaveSection(SetupSection.Lighting);
                await ProfileManager.SwitchAsync(d, target, automatic: true, holdLighting: true);
                if (d.Live is { } l) l.AppLighting = match is not null;
                if (match is null) Home.Remove(id);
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
