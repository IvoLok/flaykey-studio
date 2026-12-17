using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace KeyboardStudio.Services.Live;

/// <summary>What the newer alerts watch in Windows. All read-only; safe to call from the engine thread.</summary>
internal static class SystemSignals
{
    // ------------------------------------------------------------------ keys

    private static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    /// <summary>The modifier keys held right now, anywhere in Windows.</summary>
    public static ModifierGroup HeldModifiers() =>
        Shortcuts.Group(ctrl: Down(0x11), shift: Down(0x10), alt: Down(0x12), win: Down(0x5B) || Down(0x5C));

    public static bool NumLockOn() => (GetKeyState(0x90) & 1) != 0;

    // ------------------------------------------------------------------ microphone and camera

    private const string ConsentStore = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";
    private static DateTime _privacyChecked = DateTime.MinValue;
    private static bool _privacyInUse;

    /// <summary>
    /// Whether an app is using the microphone or the camera now (checked at most once a second). Windows records each
    /// use in the registry (what its own tray icon shows): LastUsedTimeStop is 0 while in use. Entries left behind by an
    /// app that crashed or by an earlier boot keep a 0 forever, so an entry only counts if it started since this boot
    /// and, for desktop apps, that program is running.
    /// </summary>
    public static bool MicOrCameraInUse()
    {
        if (DateTime.Now - _privacyChecked < TimeSpan.FromSeconds(1)) return _privacyInUse;
        _privacyChecked = DateTime.Now;
        try
        {
            var boot = DateTime.Now - TimeSpan.FromMilliseconds(Environment.TickCount64);
            _privacyInUse = InUse("microphone", boot) || InUse("webcam", boot);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            _privacyInUse = false;
        }
        return _privacyInUse;
    }

    private static bool InUse(string capability, DateTime boot)
    {
        using var root = Registry.CurrentUser.OpenSubKey($@"{ConsentStore}\{capability}");
        if (root is null) return false;
        foreach (var name in root.GetSubKeyNames())
        {
            if (name == "NonPackaged") continue;
            using var app = root.OpenSubKey(name);
            if (app is not null && Active(app.GetValue("LastUsedTimeStop"), app.GetValue("LastUsedTimeStart"), boot)) return true;
        }
        using var desktop = root.OpenSubKey("NonPackaged");
        if (desktop is null) return false;
        foreach (var name in desktop.GetSubKeyNames())
        {
            using var app = desktop.OpenSubKey(name);
            if (app is null || !Active(app.GetValue("LastUsedTimeStop"), app.GetValue("LastUsedTimeStart"), boot)) continue;
            if (IsRunning(name.Replace('#', '\\'))) return true;
        }
        return false;
    }

    /// <summary>An entry counts as in use if it has started since <paramref name="boot"/> and not stopped.</summary>
    internal static bool Active(object? stopValue, object? startValue, DateTime boot) =>
        stopValue is long stop && stop == 0
        && startValue is long start && start > 0
        && DateTime.FromFileTime(start) > boot;

    private static bool IsRunning(string path)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(path);
        foreach (var p in Process.GetProcessesByName(name))
        {
            using (p)
            {
                try
                {
                    if (string.Equals(p.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch (Exception)
                {
                    // Another user's or an elevated process: the name matches, which is good enough.
                    return true;
                }
            }
        }
        return false;
    }

    // ------------------------------------------------------------------ input language

    /// <summary>The input language of the window you're typing in ("bg-BG"), or null if there is none (locked screen).</summary>
    public static string? CurrentLanguage()
    {
        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero) return null;
        uint thread = GetWindowThreadProcessId(fg, out _);
        return LanguageName(GetKeyboardLayout(thread));
    }

    /// <summary>Windows' default input language (Settings → Time &amp; language → Typing).</summary>
    public static string? DefaultLanguage() =>
        SystemParametersInfo(0x59 /* SPI_GETDEFAULTINPUTLANG */, 0, out IntPtr hkl, 0) ? LanguageName(hkl) : null;

    /// <summary>The installed input languages, each once, in Windows' order.</summary>
    public static List<CultureInfo> InstalledLanguages()
    {
        int n = GetKeyboardLayoutList(0, null);
        var list = new IntPtr[Math.Max(n, 0)];
        if (n > 0) GetKeyboardLayoutList(n, list);
        return list.Select(LanguageName).OfType<string>().Distinct()
            .Select(name => { try { return CultureInfo.GetCultureInfo(name); } catch (CultureNotFoundException) { return null; } })
            .OfType<CultureInfo>().ToList();
    }

    private static string? LanguageName(IntPtr hkl)
    {
        int langId = (int)(hkl.ToInt64() & 0xFFFF);
        if (langId == 0) return null;
        try { return CultureInfo.GetCultureInfo(langId).Name; }
        catch (CultureNotFoundException) { return null; }
    }

    /// <summary>
    /// Keys of the shortcuts that switch the input language: Win+Space always works, plus the one set under
    /// HKCU\Keyboard Layout\Toggle ("Language Hotkey"; Windows' default 1 = Alt+Shift).
    /// </summary>
    public static IReadOnlyList<int> LanguageSwitchKeys()
    {
        string? hotkey = null;
        try
        {
            using var toggle = Registry.CurrentUser.OpenSubKey(@"Keyboard Layout\Toggle");
            hotkey = (toggle?.GetValue("Language Hotkey") ?? toggle?.GetValue("Hotkey")) as string;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
        }
        return LanguageSwitchKeys(hotkey);
    }

    /// <param name="hotkey">The registry value: "1" Alt+Shift, "2" Ctrl+Shift, "3" none, "4" the ` key; null means "1".</param>
    internal static IReadOnlyList<int> LanguageSwitchKeys(string? hotkey)
    {
        var keys = new List<int> { Shortcuts.LeftWin, Shortcuts.RightWin, 0x2C };
        switch (hotkey?.Trim() ?? "1")
        {
            case "1": keys.AddRange([Shortcuts.LeftAlt, Shortcuts.LeftShift]); break;
            case "2": keys.AddRange([Shortcuts.LeftCtrl, Shortcuts.LeftShift]); break;
            case "4": keys.Add(0x35); break;
        }
        return keys;
    }

    // ------------------------------------------------------------------ native

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] private static extern short GetKeyState(int vk);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint threadId);
    [DllImport("user32.dll")] private static extern int GetKeyboardLayoutList(int count, [Out] IntPtr[]? list);
    [DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint action, uint param, out IntPtr result, uint winIni);
}
