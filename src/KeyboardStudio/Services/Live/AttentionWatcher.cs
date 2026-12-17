using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace KeyboardStudio.Services.Live;

/// <summary>
/// Notices when an app asks for attention: its taskbar button starts blinking (FlashWindowEx), which is what chat apps,
/// finished downloads and installers waiting for input do. Windows reports it to shell-hook windows as HSHELL_FLASH.
/// (Toast notifications themselves can only be read by packaged apps.) Runs on the UI thread.
/// </summary>
public static class AttentionWatcher
{
    private const int HSHELL_FLASH = 0x8006; // HSHELL_REDRAW | HSHELL_HIGHBIT
    private static readonly TimeSpan PerWindowCooldown = TimeSpan.FromSeconds(15);
    private static readonly Dictionary<IntPtr, DateTime> LastPulse = new();
    private static HwndSource? _window;
    private static int _shellMessage;

    public static void Start()
    {
        if (_window is not null) return;
        // A hidden top-level window (never shown, kept off Alt+Tab): message-only windows don't get shell-hook messages.
        _window = new HwndSource(new HwndSourceParameters("Keyboard Studio attention") { WindowStyle = unchecked((int)0x80000000) /* WS_POPUP */, ExtendedWindowStyle = 0x80 /* WS_EX_TOOLWINDOW */, Width = 0, Height = 0 });
        _shellMessage = RegisterWindowMessage("SHELLHOOK");
        if (_shellMessage == 0 || !RegisterShellHookWindow(_window.Handle)) return;
        _window.AddHook(Hook);
    }

    public static void Stop()
    {
        if (_window is null) return;
        DeregisterShellHookWindow(_window.Handle);
        _window.Dispose();
        _window = null;
    }

    private static IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != _shellMessage || (wParam.ToInt64() & 0xFFFF) != (HSHELL_FLASH & 0xFFFF)) return IntPtr.Zero;
        // Apps blink repeatedly until you look; pulse once per window, then wait a while.
        var now = DateTime.Now;
        if (LastPulse.TryGetValue(lParam, out var last) && now - last < PerWindowCooldown) return IntPtr.Zero;
        GetWindowThreadProcessId(lParam, out uint pid);
        if (pid == (uint)Environment.ProcessId) return IntPtr.Zero;
        LastPulse[lParam] = now;
        foreach (var stale in LastPulse.Where(kv => now - kv.Value > TimeSpan.FromMinutes(5)).Select(kv => kv.Key).ToList()) LastPulse.Remove(stale);
        foreach (var d in App.Devices)
            if (d.Live is { } live && d.Settings.Live.AttentionAlert) live.Attention();
        return IntPtr.Zero;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string message);

    [DllImport("user32.dll")]
    private static extern bool RegisterShellHookWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool DeregisterShellHookWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
}
