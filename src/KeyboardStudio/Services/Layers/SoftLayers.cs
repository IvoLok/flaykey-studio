using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Sonix.Keyboard;

namespace KeyboardStudio.Services.Layers;

/// <summary>
/// Runs the software layers: a low-level keyboard hook on its own thread (so a busy window never slows typing), fed
/// through <see cref="LayerCore"/>, with the results sent by <see cref="KeyOutput"/>. The hook is installed only while
/// layers are on, a supported keyboard is connected (USB or 2.4G) and (if chosen) no anti-cheat is running. Everything else here runs
/// on the UI thread.
/// </summary>
public static class SoftLayers
{
    /// <summary>Process names of anti-cheats (and games whose anti-cheat runs all the time) that pause the layers.</summary>
    private static readonly string[] AntiCheats =
    [
        "EasyAntiCheat", "EasyAntiCheat_EOS", "BEService", "BEService_x64", "EAAntiCheat.GameServiceLauncher",
        "EAAntiCheat.GameService", "VALORANT-Win64-Shipping", "faceit", "FACEITService", "GameGuard", "GameMon",
        "GameMon64", "xcoronahost.xem", "nProtect", "PnkBstrA", "ACE-Tray", "SGuard64",
    ];

    /// <summary>
    /// Made in <see cref="Start"/>, on the UI thread: the live engine reads this class from its own thread, maybe before
    /// that, and a timer made there would never tick (layers would stay paused).
    /// </summary>
    private static DispatcherTimer? _watch;
    private static Dispatcher? _hookThread;
    private static DispatcherTimer? _coreTimer;
    private static LayerCore? _core;
    private static HookProc? _proc;
    private static IntPtr _hook;
    /// <summary>See <see cref="KeyboardHook.NextOrder"/>.</summary>
    internal static int HookOrder { get; private set; }
    /// <summary>Knob keys whose press was kept from Windows: their release is kept too (hook thread only).</summary>
    private static readonly HashSet<uint> KnobHeld = new();
    /// <summary>The knob has another job right now, so its volume keys don't change the volume (read by the volume alert).</summary>
    public static bool KnobTaken => _knobTaken;
    private static volatile bool _knobTaken;

    /// <summary>Hook thread: after anything that can change the layer or its knob job.</summary>
    private static void NoteKnob() => _knobTaken = _hook != IntPtr.Zero && _core?.KnobJob is not null;
    private static int _ticks;
    private static string? _antiCheat;
    /// <summary>
    /// The keyboard answered over the dongle since it was last on USB. It stays set while the dongle is plugged in, because
    /// a sleeping keyboard doesn't answer, and the key that wakes it should already work.
    /// </summary>
    private static bool _wireless;
    /// <summary>Releases sent while Windows was locked don't arrive; they're sent again after unlocking (hook thread only).</summary>
    private static readonly List<LayerOutput> LostReleases = new();

    /// <summary>Raised on the UI thread when <see cref="Status"/> or <see cref="ActiveLayer"/> changes.</summary>
    public static event Action? Changed;

    public static bool Running { get; private set; }
    public static int ActiveLayer { get; private set; }
    public static string Status { get; private set; } = "Off";

    public static LayerSettings Settings => App.Settings.Layers;

    public static void Start()
    {
        Settings.Normalize();
        _watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _watch.Tick += (_, _) => Check();
        _watch.Start();
        Check();
    }

    /// <summary>Call after the layer settings changed: saves them and hands a copy to the hook thread.</summary>
    public static void Apply()
    {
        Settings.Normalize();
        App.Settings.Save();
        var copy = Settings.Clone();
        _hookThread?.BeginInvoke(() => { if (_core is not null) _core.Settings = copy; NoteKnob(); });
        _ticks = 0; // check anti-cheats again right away
        Check();
    }

    public static void Stop()
    {
        _watch?.Stop();
        SetHook(false);
        _hookThread?.InvokeShutdown();
    }

    /// <summary>
    /// The PC locked, was unlocked or woke up: forgets every held key, because Windows didn't report their releases.
    /// </summary>
    public static void LetGo(bool unlocked)
    {
        _hookThread?.BeginInvoke(() =>
        {
            if (_core is null) return;
            int before = _core.ActiveLayer;
            _coreTimer?.Stop();
            KnobHeld.Clear();
            var outs = _core.ReleaseAll();
            KeyOutput.Send([.. LostReleases, .. outs]);
            if (unlocked) LostReleases.Clear();
            else LostReleases.AddRange(outs.Where(o => o is ActionKey { Down: false }));
            NoteKnob();
            if (_core.ActiveLayer != before) Report(_core.ActiveLayer);
        });
    }

    /// <summary>Whether layers can work with this keyboard now: on USB, or in 2.4G through its dongle.</summary>
    private static bool Reachable()
    {
        if (App.Devices.Any(d => d.Service.IsConnected))
        {
            _wireless = false;
            return true;
        }
        if (App.Devices.Any(d => d.Service.IsWireless)) _wireless = true;
        else if (!App.Devices.Any(d => d.Service.DonglePresent)) _wireless = false;
        return _wireless;
    }

    private static void Check()
    {
        var s = Settings;
        if (s.Enabled && s.PauseForAntiCheat && _ticks++ % 3 == 0) _antiCheat = FindAntiCheat();
        else if (!s.Enabled || !s.PauseForAntiCheat) _antiCheat = null;

        bool connected = Reachable();
        string status = !s.Enabled ? "Off"
            : !connected ? "Paused: the keyboard isn't on USB or 2.4G"
            : _antiCheat is not null ? $"Paused while an anti-cheat runs ({_antiCheat})"
            : "On";
        SetHook(status == "On");
        if (Running) RefreshMacros();
        if (status != Status)
        {
            Status = status;
            Changed?.Invoke();
        }
    }

    /// <summary>The connected keyboard's macros, for macro keys on layers (copied: the hook thread plays them).</summary>
    private static void RefreshMacros()
    {
        var device = (App.Devices.FirstOrDefault(d => d.Service.IsConnected) ?? App.Devices.FirstOrDefault(d => d.Service.IsWireless))?.Settings ?? App.Device;
        MacroPlayer.Macros = device.Macros.Select(m => new Macro { Name = m.Name, Steps = m.Steps.ToList() }).ToList();
    }

    private static string? FindAntiCheat()
    {
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                if (AntiCheats.Any(a => a.Equals(p.ProcessName, StringComparison.OrdinalIgnoreCase))) return p.ProcessName;
            }
        }
        return null;
    }

    private static void SetHook(bool on)
    {
        if (on == Running) return;
        Running = on;
        if (on)
        {
            EnsureThread();
            var copy = Settings.Clone();
            _hookThread!.Invoke(() =>
            {
                _core ??= new LayerCore(copy);
                _core.Settings = copy;
                _proc ??= Callback;
                using var module = Process.GetCurrentProcess().MainModule;
                _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(module?.ModuleName), 0);
                HookOrder = KeyboardHook.NextOrder();
                NoteKnob();
                if (_hook == IntPtr.Zero) LiveLogWrite($"layers: couldn't watch the keyboard (error {Marshal.GetLastWin32Error()})");
            });
        }
        else if (_hookThread is not null)
        {
            _hookThread.Invoke(() =>
            {
                if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
                _hook = IntPtr.Zero;
                NoteKnob();
                _coreTimer?.Stop();
                if (_core is not null) KeyOutput.Send(_core.ReleaseAll());
            });
            MacroPlayer.StopAll();
            Report(_core?.ActiveLayer ?? 0);
        }
    }

    private static void EnsureThread()
    {
        if (_hookThread is not null) return;
        using var ready = new ManualResetEventSlim();
        var t = new Thread(() =>
        {
            _hookThread = Dispatcher.CurrentDispatcher;
            _coreTimer = new DispatcherTimer(DispatcherPriority.Send);
            _coreTimer.Tick += (_, _) =>
            {
                _coreTimer.Stop();
                if (_core is null) return;
                int before = _core.ActiveLayer;
                KeyOutput.Send(_core.OnTimer(unchecked((uint)Environment.TickCount)));
                NoteKnob();
                Schedule();
                if (_core.ActiveLayer != before) Report(_core.ActiveLayer);
            };
            ready.Set();
            Dispatcher.Run();
        })
        { IsBackground = true, Name = "Layer keys", Priority = ThreadPriority.AboveNormal };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        ready.Wait();
    }

    /// <summary>Hook thread: sets the timer for the core's next deadline.</summary>
    private static void Schedule()
    {
        if (_core?.TimerDue is not uint due || _coreTimer is null) return;
        int wait = unchecked((int)(due - (uint)Environment.TickCount));
        _coreTimer.Stop();
        _coreTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, wait + 1));
        _coreTimer.Start();
    }

    private static IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && _core is not null)
        {
            try
            {
                var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                int msg = wParam.ToInt32();
                bool down = msg is WM_KEYDOWN or WM_SYSKEYDOWN, up = msg is WM_KEYUP or WM_SYSKEYUP;
                // The volume knob: Windows injects its volume keys itself, so they're caught before the injected check
                // (never the app's own, which carry the marker). Only while a layer gives the knob a job.
                if ((down || up) && k.dwExtraInfo != KeyOutput.Marker && Knob.MoveOf((int)k.vkCode) is int move)
                {
                    if (down && _core.KnobJob is { } job)
                    {
                        KeyOutput.Send(Knob.Move(job, move));
                        KnobHeld.Add(k.vkCode);
                        return (IntPtr)1;
                    }
                    if (up && KnobHeld.Remove(k.vkCode)) return (IntPtr)1;
                }
                if ((k.flags & LLKHF_INJECTED) == 0 && (down || up))
                {
                    bool ext = (k.flags & LLKHF_EXTENDED) != 0;
                    int before = _core.ActiveLayer;
                    var d = _core.OnKey(new LayerKeyEvent((int)k.vkCode, (int)k.scanCode, ext, down,
                        KeyTester.CodeFromHook((int)k.vkCode, (int)k.scanCode, ext), k.time));
                    NoteKnob();
                    KeyOutput.Send(d.Outputs);
                    Schedule();
                    if (_core.ActiveLayer != before) Report(_core.ActiveLayer);
                    if (d.Swallow) return (IntPtr)1;
                }
            }
            catch (Exception)
            {
                // Never let a layer bug break typing for the whole PC: the key goes through as it is.
            }
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    private static void Report(int layer)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (layer == ActiveLayer) return;
            ActiveLayer = layer;
            if (Settings.ShowPopup && Running) Controls.LayerToast.Show(layer == 0 ? "Normal" : $"{layer} · {Settings.LayerName(layer)}");
            Changed?.Invoke();
        });
    }

    /// <summary>Sets the layer that stays on (the Layers page's buttons).</summary>
    public static void Lock(int layer)
    {
        _hookThread?.BeginInvoke(() => { _core?.SetLocked(layer); NoteKnob(); Report(_core?.ActiveLayer ?? 0); });
        if (_hookThread is null) ActiveLayer = 0;
    }

    private static void LiveLogWrite(string text) => Live.LiveLog.Write(text);

    private const int WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;
    private const uint LLKHF_EXTENDED = 0x01, LLKHF_INJECTED = 0x10;

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode, scanCode, flags, time;
        public IntPtr dwExtraInfo;
    }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint threadId);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
}
