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
    private const int WM_POWERBROADCAST = 0x0218, PBT_POWERSETTINGCHANGE = 0x8013, PBT_APMRESUMEAUTOMATIC = 0x12, WM_HOTKEY = 0x0312;
    /// <summary>GUID_CONSOLE_DISPLAY_STATE: the screen went off (0), on (1) or dimmed (2).</summary>
    private static readonly Guid DisplayState = new("6FE69556-704A-47A0-8F24-C28D936FDA47");
    private static IntPtr _displayNotify;

    /// <summary>The hidden window, for hotkeys (zero before <see cref="Start"/>).</summary>
    internal static IntPtr Handle => _window?.Handle ?? IntPtr.Zero;

    public static void Start()
    {
        if (_window is not null) return;
        // A hidden top-level window (never shown, kept off Alt+Tab): message-only windows don't get shell-hook messages.
        _window = new HwndSource(new HwndSourceParameters("FlayKey Studio attention") { WindowStyle = unchecked((int)0x80000000) /* WS_POPUP */, ExtendedWindowStyle = 0x80 /* WS_EX_TOOLWINDOW */, Width = 0, Height = 0 });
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
            Layers.SoftLayers.LetGo(unlocked: !locked);
            TypingWatcher.LetGo();
        }
        else if (msg == WM_POWERBROADCAST && wParam.ToInt64() == PBT_APMRESUMEAUTOMATIC)
        {
            Layers.SoftLayers.LetGo(unlocked: false); // maybe still locked: that sends its own message
            TypingWatcher.LetGo();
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
        if (App.Devices.Any(d => d.Live is not null && d.Settings.Live.AttentionAlert)) LiveLog.Write($"notification pulse: {app ?? "unknown app"} asked for attention");
        PulseFor(app, discord: false);
        Remind(app, discord: false, window, pid);
    }


    // ------------------------------------------------------------ reminders

    /// <summary>An app that asked for attention and wasn't opened yet: its pulse repeats (AttentionRepeatSeconds).</summary>
    private sealed record Reminder(string? App, bool Discord, DateTime Since, IntPtr Window, uint Pid)
    {
        public DateTime Last { get; set; } = Since;
    }

    private static readonly Dictionary<string, Reminder> Reminders = new();
    private static System.Windows.Threading.DispatcherTimer? _reminderTimer;

    /// <summary>Reminders give up after this long without the app being opened.</summary>
    private static readonly TimeSpan RemindFor = TimeSpan.FromMinutes(30);

    private static void PulseFor(string? app, bool discord)
    {
        foreach (var d in App.Devices)
            if (d.Live is { } live && (discord ? d.Settings.Live.DiscordSoundAlert : d.Settings.Live.AttentionAlert))
                live.Attention(ColorFor(d.Settings.Live, discord ? "discord" : app));
    }

    /// <summary>Starts (or restarts) the reminder for an app that just asked for attention (UI thread).</summary>
    internal static void Remind(string? app, bool discord, IntPtr window = default, uint pid = 0)
    {
        // Discord pings are heard on a background thread: the timer only ticks on the UI thread.
        var ui = System.Windows.Application.Current?.Dispatcher;
        if (ui is not null && !ui.CheckAccess())
        {
            ui.BeginInvoke(() => Remind(app, discord, window, pid));
            return;
        }
        if (Repeat(discord) is null) return;
        string key = discord ? "discord" : app ?? "?";
        Reminders[key] = new Reminder(app, discord, DateTime.Now, window, pid);
        if (_reminderTimer is null)
        {
            _reminderTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _reminderTimer.Tick += (_, _) => RemindTick();
        }
        _reminderTimer.Start();
    }

    /// <summary>The shortest repeat time among keyboards with that alert on, or null when none repeats.</summary>
    private static TimeSpan? Repeat(bool discord)
    {
        var seconds = App.Devices.Where(d => d.Live is not null && (discord ? d.Settings.Live.DiscordSoundAlert : d.Settings.Live.AttentionAlert))
            .Select(d => d.Settings.Live.AttentionRepeatSeconds).Where(s => s > 0).DefaultIfEmpty(0).Min();
        return seconds > 0 ? TimeSpan.FromSeconds(Math.Max(seconds, 5)) : null;
    }

    private static void RemindTick()
    {
        var now = DateTime.Now;
        GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
        string? front = pid == 0 ? null : AppName(pid);
        foreach (var (key, r) in Reminders.ToList())
        {
            // Opened (seen), closed, turned off, or forgotten: no more reminding.
            bool opened = front is not null && (r.Discord ? front.StartsWith("discord") : front == r.App);
            if (opened || Gone(r) || Repeat(r.Discord) is not { } every || now - r.Since > RemindFor)
            {
                Reminders.Remove(key);
                continue;
            }
            if (now - r.Last < every) continue;
            r.Last = now;
            PulseFor(r.App, r.Discord);
        }
        if (Reminders.Count == 0) _reminderTimer?.Stop();
    }

    /// <summary>Whether the window that blinked was closed or hidden (to the tray). Minimized still counts as there. Discord's sounds have no window to check.</summary>
    private static bool Gone(Reminder r)
    {
        if (r.Window == IntPtr.Zero) return false;
        if (!IsWindow(r.Window) || !IsWindowVisible(r.Window)) return true;
        GetWindowThreadProcessId(r.Window, out uint owner);
        return owner != r.Pid; // Windows gave the handle to another app's window
    }

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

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
