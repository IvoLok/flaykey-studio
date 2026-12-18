namespace KeyboardStudio.Services.Live;

/// <summary>Which modifier keys are held, as the shortcut helper groups them.</summary>
public enum ModifierGroup { None, Ctrl, CtrlShift, Win, WinShift, Alt }

/// <param name="Code">HID usage of the key (the layout's key code).</param>
public sealed record Shortcut(int Code, string Key, string Action);

/// <summary>
/// The common Windows shortcuts the shortcut helper lights up while a modifier is held, and the legend on the Live
/// lighting page lists. Keys by HID usage, so they land on the right keys of every layout.
/// </summary>
public static class Shortcuts
{
    public const int LeftCtrl = 0xE0, LeftShift = 0xE1, LeftAlt = 0xE2, LeftWin = 0xE3, RightCtrl = 0xE4, RightShift = 0xE5, RightAlt = 0xE6, RightWin = 0xE7;

    private static int Letter(char c) => 0x04 + (char.ToUpperInvariant(c) - 'A');

    public static readonly IReadOnlyDictionary<ModifierGroup, IReadOnlyList<Shortcut>> Groups = new Dictionary<ModifierGroup, IReadOnlyList<Shortcut>>
    {
        [ModifierGroup.Ctrl] =
        [
            new(Letter('C'), "C", "Copy"),
            new(Letter('V'), "V", "Paste"),
            new(Letter('X'), "X", "Cut"),
            new(Letter('Z'), "Z", "Undo"),
            new(Letter('Y'), "Y", "Redo"),
            new(Letter('A'), "A", "Select all"),
            new(Letter('S'), "S", "Save"),
            new(Letter('F'), "F", "Find"),
            new(Letter('P'), "P", "Print"),
            new(Letter('N'), "N", "New window or file"),
            new(Letter('T'), "T", "New tab"),
            new(Letter('W'), "W", "Close tab"),
            new(Letter('R'), "R", "Reload the page"),
            new(0x2A, "Backspace", "Delete the previous word"),
        ],
        [ModifierGroup.CtrlShift] =
        [
            new(Letter('T'), "T", "Reopen the closed tab"),
            new(Letter('N'), "N", "New folder / private window"),
            new(Letter('V'), "V", "Paste without formatting (most apps)"),
            new(0x29, "Esc", "Task Manager"),
        ],
        [ModifierGroup.Win] =
        [
            new(Letter('D'), "D", "Show the desktop"),
            new(Letter('E'), "E", "File Explorer"),
            new(Letter('L'), "L", "Lock the PC"),
            new(Letter('V'), "V", "Clipboard history"),
            new(Letter('I'), "I", "Settings"),
            new(Letter('R'), "R", "Run"),
            new(Letter('S'), "S", "Search"),
            new(Letter('A'), "A", "Quick settings"),
            new(Letter('N'), "N", "Notifications"),
            new(0x2B, "Tab", "Task view"),
            new(0x2C, "Space", "Switch language"),
            new(0x37, ".", "Emoji"),
            new(0x46, "PrtSc", "Save a screenshot"),
            new(0x50, "←", "Snap window left"),
            new(0x4F, "→", "Snap window right"),
            new(0x52, "↑", "Maximize"),
            new(0x51, "↓", "Minimize"),
        ],
        [ModifierGroup.WinShift] =
        [
            new(Letter('S'), "S", "Screenshot of an area"),
            new(0x50, "←", "Move window to the left screen"),
            new(0x4F, "→", "Move window to the right screen"),
        ],
        [ModifierGroup.Alt] =
        [
            new(0x2B, "Tab", "Switch apps"),
            new(0x3D, "F4", "Close the app"),
            new(0x50, "←", "Back (browser)"),
            new(0x4F, "→", "Forward (browser)"),
            new(0x2C, "Space", "Window menu"),
        ],
    };

    /// <summary>The held modifier keys of a group (they light up too).</summary>
    public static IReadOnlyList<int> ModifierKeys(ModifierGroup g) => g switch
    {
        ModifierGroup.Ctrl => [LeftCtrl, RightCtrl],
        ModifierGroup.CtrlShift => [LeftCtrl, RightCtrl, LeftShift, RightShift],
        ModifierGroup.Win => [LeftWin, RightWin],
        ModifierGroup.WinShift => [LeftWin, RightWin, LeftShift, RightShift],
        ModifierGroup.Alt => [LeftAlt, RightAlt],
        _ => [],
    };

    /// <summary>
    /// The group for the held keys. Ctrl+Alt is AltGr (typing accented letters), so it shows nothing; Alt+Shift is the
    /// language switch, also nothing.
    /// </summary>
    public static ModifierGroup Group(bool ctrl, bool shift, bool alt, bool win) => (ctrl, shift, alt, win) switch
    {
        (_, _, _, true) when !ctrl && !alt => shift ? ModifierGroup.WinShift : ModifierGroup.Win,
        (true, _, false, false) => shift ? ModifierGroup.CtrlShift : ModifierGroup.Ctrl,
        (false, false, true, false) => ModifierGroup.Alt,
        _ => ModifierGroup.None,
    };

    /// <summary>A stable name for one shortcut, for the list of hidden ones ("Ctrl:6" is Ctrl+C).</summary>
    public static string Id(ModifierGroup g, Shortcut s) => $"{g}:{s.Code}";

    /// <summary>The shortcuts of a group that light up (all but the hidden ones).</summary>
    public static IEnumerable<Shortcut> Shown(ModifierGroup g, IReadOnlyCollection<string>? hidden) =>
        Groups.TryGetValue(g, out var list) ? list.Where(s => hidden is null || !hidden.Contains(Id(g, s))) : [];

    public static string Title(ModifierGroup g) => g switch
    {
        ModifierGroup.Ctrl => "Ctrl +",
        ModifierGroup.CtrlShift => "Ctrl + Shift +",
        ModifierGroup.Win => "Win +",
        ModifierGroup.WinShift => "Win + Shift +",
        ModifierGroup.Alt => "Alt +",
        _ => "",
    };
}
