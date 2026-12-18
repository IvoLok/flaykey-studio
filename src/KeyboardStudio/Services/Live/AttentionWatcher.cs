using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace KeyboardStudio.Services.Live;

/// <summary>
/// Windows notifications for the live-lighting alerts, through one hidden window on the UI thread:
/// <list type="bullet">
/// <item>An app asks for attention: its taskbar button starts blinking (FlashWindowEx), which is what chat apps, finished
/// downloads and installers waiting for input do. Windows reports it to shell-hook windows as HSHELL_FLASH. (Toast
/// notifications themselves can only be read by packaged apps.)</item>
/// <item>Something was copied (clipboard format listener).</item>
/// <item>Windows was locked or unlocked (session notifications).</item>
/// </list>
/// </summary>
public static class AttentionWatcher
{
    private const int HSHELL_FLASH = 0x8006; // HSHELL_REDRAW | HSHELL_HIGHBIT
    private const int WM_CLIPBOARDUPDATE = 0x031D;
    private const int WM_WTSSESSION_CHANGE = 0x02B1;
    private const int WTS_SESSION_LOCK = 7, WTS_SESSION_UNLOCK = 8;
    private static readonly TimeSpan PerWindowCooldown = TimeSpan.FromSeconds(15);
    private static readonly Dictionary<IntPtr, DateTime> LastPulse = new();
    private static HwndSource? _window;
    private static int _shellMessage;
    private static bool _shellHook, _clipboard, _sessions;
    private const int WM_POWERBROADCAST = 0x0218, PBT_POWERSETTINGCHANGE = 0x8013, WM_HOTKEY = 0x0312;
    /// <summary>GUID_CONSOLE_DISPLAY_STATE: the screen went off (0), on (1) or dimmed (2).</summary>
    private static readonly Guid DisplayState = new("6FE69556-704A-47A0-8F24-C28D936FDA47");
    private static IntPtr _displayNotify;

    /// <summary>The hidden window, for hotkeys (zero before <see cref="Start"/>).</summary>
    internal static IntPtr Handle => _window?.Handle ?? IntPtr.Zero;

    public static void Start()
    {
        if (_window is not null) return;
        // A hidden top-level window (never shown, kept off Alt+Tab): message-only windows don't get shell-hook messages.
        _window = new HwndSource(new HwndSourceParameters("KeyGlow Studio attention") { WindowStyle = unchecked((int)0x80000000) /* WS_POPUP */, ExtendedWindowStyle = 0x80 /* WS_EX_TOOLWINDOW */, Width = 0, Height = 0 });
        _shellMessage = RegisterWindowMessage("SHELLHOOK");
        _shellHook = _shellMessage != 0 && RegisterShellHookWindow(_window.Handle);
        _clipboard = AddClipboardFormatListener(_window.Handle);
        _sessions = WTSRegisterSessionNotification(_window.Handle, 0 /* NOTIFY_FOR_THIS_SESSION */);
        var guid = DisplayState;
        _displayNotify = RegisterPowerSettingNotification(_window.Handle, ref guid, 0 /* DEVICE_NOTIFY_WINDOW_HANDLE */);
        _window.AddHook(Hook);
    }

    public static void Stop()
    {
        if (_window is null) return;
        if (_shellHook) DeregisterShellHookWindow(_window.Handle);
        if (_clipboard) RemoveClipboardFormatListener(_window.Handle);
        if (_sessions) WTSUnRegisterSessionNotification(_window.Handle);
        if (_displayNotify != IntPtr.Zero) UnregisterPowerSettingNotification(_displayNotify);
        EffectHotkeys.Unregister();
        _window.Dispose();
        _window = null;
    }

    private static IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_CLIPBOARDUPDATE)
        {
            foreach (var d in App.Devices)
                if (d.Live is { } live && d.Settings.Live.ClipboardAlert) live.ClipboardCopied();
        }
        else if (msg == WM_WTSSESSION_CHANGE && wParam.ToInt64() is WTS_SESSION_LOCK or WTS_SESSION_UNLOCK)
        {
            bool locked = wParam.ToInt64() == WTS_SESSION_LOCK;
            foreach (var d in App.Devices)
                if (d.Live is { } live) live.Locked = locked;
        }
        else if (msg == WM_POWERBROADCAST && wParam.ToInt64() == PBT_POWERSETTINGCHANGE && lParam != IntPtr.Zero)
        {
            // POWERBROADCAST_SETTING: the setting's GUID, the data length, then the data (a DWORD here).
            var setting = Marshal.PtrToStructure<Guid>(lParam);
            if (setting == DisplayState)
            {
                bool off = Marshal.ReadInt32(lParam, 20) == 0;
                foreach (var d in App.Devices)
                    if (d.Live is { } live) live.DisplayOff = off;
            }
        }
        else if (msg == WM_HOTKEY)
        {
            EffectHotkeys.Pressed(wParam.ToInt32());
        }
        else if (msg == _shellMessage && (wParam.ToInt64() & 0xFFFF) == (HSHELL_FLASH & 0xFFFF))
        {
            OnFlash(lParam);
        }
        return IntPtr.Zero;
    }

    private static void OnFlash(IntPtr window)
    {
        // Apps blink repeatedly until you look; pulse once per window, then wait a while.
        var now = DateTime.Now;
        if (LastPulse.TryGetValue(window, out var last) && now - last < PerWindowCooldown) return;
        GetWindowThreadProcessId(window, out uint pid);
        if (pid == (uint)Environment.ProcessId) return;
        LastPulse[window] = now;
        foreach (var stale in LastPulse.Where(kv => now - kv.Value > TimeSpan.FromMinutes(5)).Select(kv => kv.Key).ToList()) LastPulse.Remove(stale);
        string? app = AppName(pid);
        foreach (var d in App.Devices)
        {
            if (d.Live is not { } live || !d.Settings.Live.AttentionAlert) continue;
            live.Attention(ColorFor(d.Settings.Live, app));
        }
    }

    /// <summary>The pulse color for an app (by program name), or null for the default color.</summary>
    internal static string? ColorFor(LiveSettings s, string? app) =>
        app is null || s.AttentionColors is null ? null
            : s.AttentionColors.FirstOrDefault(kv => string.Equals(kv.Key, app, StringComparison.OrdinalIgnoreCase)).Value;

    private static string? AppName(uint pid)
    {
        try
        {
            using var p = Process.GetProcessById((int)pid);
            return AutoSwitcher.NormalizeApp(p.ProcessName);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string message);

    [DllImport("user32.dll")]
    private static extern bool RegisterShellHookWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool DeregisterShellHookWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    [DllImport("wtsapi32.dll")]
    private static extern bool WTSRegisterSessionNotification(IntPtr hwnd, int flags);

    [DllImport("wtsapi32.dll")]
    private static extern bool WTSUnRegisterSessionNotification(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr RegisterPowerSettingNotification(IntPtr recipient, ref Guid setting, int flags);

    [DllImport("user32.dll")]
    private static extern bool UnregisterPowerSettingNotification(IntPtr handle);
}
