using Sonix.Keyboard;

namespace KeyboardStudio.Services;

/// <summary>A press that came too soon after the same key was released: the switch bounced (chatter).</summary>
public sealed record ChatterEvent(int Code, int GapMs);

/// <summary>
/// The key tester's bookkeeping: which keys were pressed, how often, which are held, and presses that came within
/// <see cref="ChatterMs"/> of the same key's release. Times are milliseconds from the keyboard hook. No Windows calls,
/// so the tests can drive it.
/// </summary>
public sealed class KeyTester
{
    private readonly Dictionary<int, int> _counts = new();
    private readonly Dictionary<int, uint> _downAt = new();
    private readonly Dictionary<int, uint> _upAt = new();
    private readonly List<ChatterEvent> _chatter = [];

    /// <summary>A new press within this many ms of the same key's release counts as chatter.</summary>
    public int ChatterMs { get; set; } = 30;

    public IReadOnlyDictionary<int, int> Counts => _counts;
    public IReadOnlyCollection<int> Held => _downAt.Keys;
    public IReadOnlyList<ChatterEvent> Chatter => _chatter;
    public bool Chattered(int code) => _chatter.Any(c => c.Code == code);

    /// <summary>The last key released and how long it was held.</summary>
    public (int Code, int HeldMs)? Last { get; private set; }

    /// <summary>A key went down. Windows repeats key-down while a key is held; those are ignored. Returns a chatter event or null.</summary>
    public ChatterEvent? Down(int code, uint timeMs)
    {
        if (_downAt.ContainsKey(code)) return null; // auto-repeat
        _downAt[code] = timeMs;
        _counts[code] = _counts.GetValueOrDefault(code) + 1;
        if (_upAt.TryGetValue(code, out var up))
        {
            int gap = unchecked((int)(timeMs - up));
            if (gap >= 0 && gap < ChatterMs)
            {
                var e = new ChatterEvent(code, gap);
                _chatter.Add(e);
                return e;
            }
        }
        return null;
    }

    public void Up(int code, uint timeMs)
    {
        if (_downAt.Remove(code, out var down)) Last = (code, unchecked((int)(timeMs - down)));
        _upAt[code] = timeMs;
    }

    public void Reset()
    {
        _counts.Clear();
        _downAt.Clear();
        _upAt.Clear();
        _chatter.Clear();
        Last = null;
    }

    /// <summary>
    /// The HID usage of a key from the low-level keyboard hook (virtual key, scan code, extended flag), or 0 for keys
    /// that aren't on the layout (media keys). Unlike <see cref="HidKeys.FromVirtualKey"/> it tells the number pad
    /// apart: Num Enter is an extended Enter, and with Num Lock off the pad sends Home, arrows and so on without the
    /// extended flag.
    /// </summary>
    public static int CodeFromHook(int vk, int scan, bool extended)
    {
        if (vk == 0x0D && extended) return 0x58; // Num Enter
        if (!extended)
        {
            switch (vk)
            {
                case 0x2D: return 0x62; // Num 0 (Insert)
                case 0x2E: return 0x63; // Num . (Delete)
                case 0x23: return 0x59; // Num 1 (End)
                case 0x28: return 0x5A; // Num 2 (Down)
                case 0x22: return 0x5B; // Num 3 (PgDn)
                case 0x25: return 0x5C; // Num 4 (Left)
                case 0x0C: return 0x5D; // Num 5 (Clear)
                case 0x27: return 0x5E; // Num 6 (Right)
                case 0x24: return 0x5F; // Num 7 (Home)
                case 0x26: return 0x60; // Num 8 (Up)
                case 0x21: return 0x61; // Num 9 (PgUp)
            }
        }
        // Num / is an extended '/' on some layouts, but Windows already reports VK_DIVIDE for it.
        return HidKeys.FromVirtualKey(vk);
    }

    /// <summary>Names for keys that aren't on the layout but are worth showing (the knob and media keys).</summary>
    public static string? OtherKeyName(int vk) => vk switch
    {
        0xAD => "Mute", 0xAE => "Volume down", 0xAF => "Volume up",
        0xB0 => "Next track", 0xB1 => "Previous track", 0xB2 => "Stop", 0xB3 => "Play/Pause",
        0xA6 => "Browser back", 0xA7 => "Browser forward", 0xA8 => "Refresh", 0xAA => "Search", 0xAC => "Browser home",
        0xB4 => "Mail", 0xB5 => "Media player", 0xB6 => "Launch app 1", 0xB7 => "Calculator",
        _ => null,
    };
}
