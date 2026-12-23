using System.Runtime.InteropServices;
using Sonix.Keyboard;

namespace KeyboardStudio.Services.Layers;

/// <summary>Turns layer outputs into SendInput calls: keys (with modifiers), mouse buttons and wheel, media keys, macros.</summary>
internal static class KeyOutput
{
    /// <summary>Marks our own key presses (dwExtraInfo), besides the injected flag every hook already sees.</summary>
    public static readonly IntPtr Marker = new(0x4B474C59); // "KGLY"
    /// <summary>Marks real key presses the layers held back and sent again (<see cref="RawKey"/>).</summary>
    public static readonly IntPtr RawMarker = new(0x4B474C5A);

    private static readonly Dictionary<byte, int> VkOf = BuildVk();

    private static Dictionary<byte, int> BuildVk()
    {
        var d = new Dictionary<byte, int>();
        for (int vk = 1; vk < 0xFF; vk++)
        {
            byte code = HidKeys.FromVirtualKey(vk);
            if (code != 0 && !d.ContainsKey(code)) d[code] = vk;
        }
        d[0x58] = 0x0D; // Num Enter: an extended Enter
        return d;
    }

    /// <summary>Keys Windows expects with the extended flag (the ones the old XT keyboards had twice).</summary>
    private static bool IsExtended(byte code) => code is (>= 0x49 and <= 0x52) or 0x54 or 0x58 or 0x46 or 0x53 or 0x65
        or 0xE3 or 0xE4 or 0xE6 or 0xE7;

    public static void Send(IReadOnlyList<LayerOutput> outputs)
    {
        if (outputs.Count == 0) return;
        var inputs = new List<INPUT>();
        foreach (var o in outputs)
        {
            switch (o)
            {
                case RawKey r:
                    inputs.Add(Key(r.Vk, r.Scan, r.Extended, !r.Down, RawMarker));
                    break;
                case FlareKey f:
                    // The hook thread must stay quick: the settings change and the popup happen on the UI thread.
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                    {
                        if (Live.FlareToggles.Toggle(f.Id) is { } text) Controls.LayerToast.Show(text);
                    });
                    break;
                case AppActionKey act:
                    // Windows and app changes, on the UI thread (the hook thread must stay quick).
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => AppActions.Run(act.Spec, act.Down));
                    break;
                case ActionKey a:
                    Add(inputs, a.Action, a.Down);
                    break;
            }
        }
        if (inputs.Count > 0) SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
    }

    private static readonly (KeyModifiers Flag, byte Code)[] Mods =
    [
        (KeyModifiers.Ctrl, 0xE0), (KeyModifiers.Shift, 0xE1), (KeyModifiers.Alt, 0xE2), (KeyModifiers.Win, 0xE3),
        (KeyModifiers.RightCtrl, 0xE4), (KeyModifiers.RightShift, 0xE5), (KeyModifiers.RightAlt, 0xE6), (KeyModifiers.RightWin, 0xE7),
    ];

    private static void Add(List<INPUT> inputs, KeyAction a, bool down)
    {
        switch (a.Kind)
        {
            case KeyActionKind.Key:
            {
                var codes = Mods.Where(m => a.Modifiers.HasFlag(m.Flag)).Select(m => m.Code).ToList();
                if (a.Code != 0) codes.Add(a.Code);
                if (!down) codes.Reverse();
                foreach (var c in codes) if (HidKey(c, !down) is { } i) inputs.Add(i);
                break;
            }
            case KeyActionKind.MultiKey:
            {
                var codes = a.Keys.Where(k => k != 0).ToList();
                if (!down) codes.Reverse();
                foreach (var c in codes) if (HidKey(c, !down) is { } i) inputs.Add(i);
                break;
            }
            case KeyActionKind.Media:
                if (MediaVk(a.Usage) is int vk) inputs.Add(Key(vk, 0, true, !down));
                break;
            case KeyActionKind.Mouse:
                AddMouse(inputs, a.Mouse, down);
                break;
            case KeyActionKind.Macro:
                MacroPlayer.OnKey(a, down); // played on its own thread
                break;
            // Default, Disabled: nothing.
        }
    }

    /// <summary>One key of a macro step (HID usage).</summary>
    public static void SendKey(byte code, bool down)
    {
        if (HidKey(code, !down) is { } i) SendInput(1, [i], Marshal.SizeOf<INPUT>());
    }

    /// <summary>One mouse button of a macro step: 1 left, 2 right, 4 middle.</summary>
    public static void SendButton(byte mask, bool down)
    {
        uint flags = mask switch { 1 => down ? 0x0002u : 0x0004u, 2 => down ? 0x0008u : 0x0010u, 4 => down ? 0x0020u : 0x0040u, _ => 0u };
        if (flags != 0) SendInput(1, [Mouse(flags)], Marshal.SizeOf<INPUT>());
    }

    private static INPUT? HidKey(byte code, bool up)
    {
        if (!VkOf.TryGetValue(code, out int vk)) return null;
        int scan = (int)MapVirtualKey((uint)vk, 0);
        return Key(vk, scan, IsExtended(code), up);
    }

    private static INPUT Key(int vk, int scan, bool extended, bool up, IntPtr? marker = null) => new()
    {
        type = INPUT_KEYBOARD,
        u = new InputUnion
        {
            ki = new KEYBDINPUT
            {
                wVk = (ushort)vk, wScan = (ushort)(scan & 0xFF),
                dwFlags = (extended ? KEYEVENTF_EXTENDEDKEY : 0) | (up ? KEYEVENTF_KEYUP : 0),
                dwExtraInfo = marker ?? Marker,
            },
        },
    };

    private static void AddMouse(List<INPUT> inputs, MouseFunction f, bool down)
    {
        uint Flag(bool d, uint downFlag, uint upFlag) => d ? downFlag : upFlag;
        switch (f)
        {
            case MouseFunction.LeftClick: inputs.Add(Mouse(Flag(down, 0x0002, 0x0004))); break;
            case MouseFunction.RightClick: inputs.Add(Mouse(Flag(down, 0x0008, 0x0010))); break;
            case MouseFunction.MiddleClick: inputs.Add(Mouse(Flag(down, 0x0020, 0x0040))); break;
            case MouseFunction.Button4: inputs.Add(Mouse(Flag(down, 0x0080, 0x0100), 1)); break; // XBUTTON1
            case MouseFunction.Button5: inputs.Add(Mouse(Flag(down, 0x0080, 0x0100), 2)); break; // XBUTTON2
            case MouseFunction.DoubleClick when down:
                for (int i = 0; i < 2; i++) { inputs.Add(Mouse(0x0002)); inputs.Add(Mouse(0x0004)); }
                break;
            case MouseFunction.WheelUp when down: inputs.Add(Mouse(0x0800, 120)); break;
            case MouseFunction.WheelDown when down: inputs.Add(Mouse(0x0800, unchecked((uint)-120))); break;
        }
    }

    private static INPUT Mouse(uint flags, uint data = 0) => new()
    {
        type = INPUT_MOUSE,
        u = new InputUnion { mi = new MOUSEINPUT { dwFlags = flags, mouseData = data, dwExtraInfo = Marker } },
    };

    /// <summary>Windows' virtual keys for the media and launcher usages the app offers.</summary>
    private static int? MediaVk(ushort usage) => usage switch
    {
        0xCD => 0xB3, 0xB7 => 0xB2, 0xB6 => 0xB1, 0xB5 => 0xB0, 0xE9 => 0xAF, 0xEA => 0xAE, 0xE2 => 0xAD,
        0x192 => 0xB7, 0x18A => 0xB4, 0x183 => 0xB5, 0x194 => 0xB6,
        0x223 => 0xAC, 0x227 => 0xA8, 0x226 => 0xA9, 0x224 => 0xA6, 0x225 => 0xA7, 0x22A => 0xAB, 0x221 => 0xAA,
        _ => null,
    };

    /// <summary>Media usages that can be sent from software (all of <see cref="MediaKeys.All"/>).</summary>
    public static bool CanSendMedia(ushort usage) => MediaVk(usage) is not null;

    private const uint INPUT_MOUSE = 0, INPUT_KEYBOARD = 1, KEYEVENTF_EXTENDEDKEY = 0x1, KEYEVENTF_KEYUP = 0x2;

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion u;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx, dy;
        public uint mouseData, dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk, wScan;
        public uint dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint mapType);
}
