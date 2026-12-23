using System.Diagnostics;
using System.Runtime.InteropServices;

namespace KeyboardStudio.Services;

/// <summary>
/// A low-level keyboard hook (WH_KEYBOARD_LL) for the key tester: sees every key, including Win, Print Screen and the
/// difference between left and right modifiers or Enter and Num Enter. Install it on the UI thread (it needs a message
/// loop); the callback runs there too. Keys pass on to Windows unless <see cref="Swallow"/> says otherwise, and a key's
/// release is only swallowed if its press was, so no key is ever left stuck down.
/// </summary>
public sealed class KeyboardHook : IDisposable
{
    /// <summary>(virtual key, scan code, extended, down, time in ms). Called for real key events, not for injected ones (keys the layers sent again count as real).</summary>
    public event Action<int, int, bool, bool, uint>? Key;

    /// <summary>
    /// Volume up (true) or down (false) went down. Raised for injected presses too: Windows injects the volume keys of
    /// a keyboard's knob or media keys itself. Not for the app's own output (layers mark theirs).
    /// </summary>
    public event Action<bool>? VolumeKey;

    /// <summary>Asked for each real key press: true keeps it from Windows (and its release too).</summary>
    public Func<bool>? Swallow { get; set; }

    private readonly HookProc _proc; // kept alive: the hook calls it
    private IntPtr _hook;
    private readonly HashSet<int> _swallowed = new();
    private readonly int _order;
    private static int _installs;

    /// <summary>Counts keyboard hooks: Windows asks the newest first, so a lower number sees keys after a higher one.</summary>
    internal static int NextOrder() => Interlocked.Increment(ref _installs);

    public KeyboardHook()
    {
        _proc = Callback;
        using var module = Process.GetCurrentProcess().MainModule;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(module?.ModuleName), 0);
        if (_hook == IntPtr.Zero) throw new InvalidOperationException($"Couldn't watch the keyboard (error {Marshal.GetLastWin32Error()}).");
        _order = NextOrder();
    }

    private IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            bool injected = (k.flags & LLKHF_INJECTED) != 0
                // A key the layers held back and sent again: real, unless this hook already saw the press itself.
                && !(k.dwExtraInfo == Layers.KeyOutput.RawMarker && _order < Layers.SoftLayers.HookOrder);
            int msg = wParam.ToInt32();
            bool down = msg is WM_KEYDOWN or WM_SYSKEYDOWN;
            bool up = msg is WM_KEYUP or WM_SYSKEYUP;
            // AltGr sends a fake Left Ctrl with scan code 0x21D before Right Alt; that isn't a key.
            bool fakeCtrl = k.vkCode == 0xA2 && k.scanCode == 0x21D;
            if (down && k.vkCode is 0xAE or 0xAF && k.dwExtraInfo != Layers.KeyOutput.Marker)
            {
                try { VolumeKey?.Invoke(k.vkCode == 0xAF); }
                catch (Exception) { }
            }
            if (!injected && !fakeCtrl && (down || up))
            {
                try
                {
                    Key?.Invoke((int)k.vkCode, (int)k.scanCode, (k.flags & LLKHF_EXTENDED) != 0, down, k.time);
                }
                catch (Exception)
                {
                    // Never let the page break typing for the whole PC.
                }
                if (down && (_swallowed.Contains((int)k.vkCode) || Swallow?.Invoke() == true))
                {
                    _swallowed.Add((int)k.vkCode);
                    return (IntPtr)1;
                }
                if (up && _swallowed.Remove((int)k.vkCode)) return (IntPtr)1;
            }
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
    }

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
