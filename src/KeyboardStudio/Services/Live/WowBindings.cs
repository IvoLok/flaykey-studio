using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace KeyboardStudio.Services.Live;

/// <summary>Modifier keys as World of Warcraft combines them in its bindings ("ALT-CTRL-SHIFT-Q").</summary>
[Flags]
public enum WowMods { None = 0, Shift = 1, Ctrl = 2, Alt = 4 }

/// <summary>
/// The action-bar keys of World of Warcraft, read from its key-binding file (WTF\Account\...\bindings-cache.wtf, a
/// plain text file the game writes). Only reads the file; the game itself is never touched.
/// </summary>
public static class WowBindings
{
    /// <summary>Action bars 1..8 as the game's Edit Mode numbers them, then 9 for other spells (stance, pet, extra, bound spells and macros).</summary>
    public const int Bars = 9;

    /// <summary>
    /// The file stores only the bindings that differ from the game's defaults. Of those defaults only the main action
    /// bar matters here: 1..0, -, = are action buttons 1..12.
    /// </summary>
    private static readonly string[] DefaultBar = ["1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-", "="];

    /// <summary>The bar (1..9) an action belongs to, or 0 for anything that isn't a spell button (movement, menus, NONE).</summary>
    internal static int BarOf(string action)
    {
        action = action.Trim();
        if (action.StartsWith("ACTIONBUTTON", StringComparison.OrdinalIgnoreCase)) return 1;
        if (action.StartsWith("MULTIACTIONBAR", StringComparison.OrdinalIgnoreCase) && action.Length > 14 && char.IsDigit(action[14]))
        {
            int n = action[14] - '0';
            return n is >= 1 and <= 7 ? n + 1 : 0;
        }
        foreach (var other in (string[])["SHAPESHIFTBUTTON", "BONUSACTIONBUTTON", "EXTRAACTIONBUTTON", "SPELL ", "MACRO ", "ITEM ", "CLICK "])
            if (action.StartsWith(other, StringComparison.OrdinalIgnoreCase)) return 9;
        return 0;
    }

    /// <summary>Splits "ALT-CTRL-Q" into modifiers and key; "CTRL--" is Ctrl and the minus key.</summary>
    internal static (WowMods Mods, string Key) SplitKey(string binding)
    {
        var mods = WowMods.None;
        string rest = binding.Trim();
        while (true)
        {
            if (rest.Length > 4 && rest.StartsWith("ALT-", StringComparison.OrdinalIgnoreCase)) { mods |= WowMods.Alt; rest = rest[4..]; }
            else if (rest.Length > 5 && rest.StartsWith("CTRL-", StringComparison.OrdinalIgnoreCase)) { mods |= WowMods.Ctrl; rest = rest[5..]; }
            else if (rest.Length > 6 && rest.StartsWith("SHIFT-", StringComparison.OrdinalIgnoreCase)) { mods |= WowMods.Shift; rest = rest[6..]; }
            else break;
        }
        return (mods, rest.ToUpperInvariant());
    }

    /// <summary>The HID usage (the layout's key code) of a key as the game names it, or 0 for mouse and gamepad buttons.</summary>
    internal static int CodeOf(string key)
    {
        if (key.Length == 1)
        {
            char c = key[0];
            if (c is >= 'A' and <= 'Z') return 0x04 + (c - 'A');
            if (c is >= '1' and <= '9') return 0x1E + (c - '1');
            if (c == '0') return 0x27;
            return c switch
            {
                '-' => 0x2D, '=' => 0x2E, '[' => 0x2F, ']' => 0x30, '\\' => 0x31, ';' => 0x33, '\'' => 0x34,
                '`' => 0x35, ',' => 0x36, '.' => 0x37, '/' => 0x38, _ => 0,
            };
        }
        if (key.Length is 2 or 3 && key[0] == 'F' && int.TryParse(key[1..], out int f) && f is >= 1 and <= 12) return 0x3A + f - 1;
        if (key.StartsWith("NUMPAD") && key.Length == 7 && char.IsDigit(key[6])) return key[6] == '0' ? 0x62 : 0x59 + (key[6] - '1');
        return key switch
        {
            "ENTER" => 0x28, "ESCAPE" => 0x29, "BACKSPACE" => 0x2A, "TAB" => 0x2B, "SPACE" => 0x2C, "CAPSLOCK" => 0x39,
            "PRINTSCREEN" => 0x46, "SCROLLLOCK" => 0x47, "PAUSE" => 0x48, "INSERT" => 0x49, "HOME" => 0x4A, "PAGEUP" => 0x4B,
            "DELETE" => 0x4C, "END" => 0x4D, "PAGEDOWN" => 0x4E, "RIGHT" => 0x4F, "LEFT" => 0x50, "DOWN" => 0x51, "UP" => 0x52,
            "NUMLOCK" => 0x53, "NUMPADDIVIDE" => 0x54, "NUMPADMULTIPLY" => 0x55, "NUMPADMINUS" => 0x56, "NUMPADPLUS" => 0x57,
            "NUMPADDECIMAL" => 0x63,
            _ => 0,
        };
    }

    /// <summary>
    /// The spell keys from a bindings file: for each modifier combination, key code → bar (1..9). The defaults of the
    /// main bar come first and the file's lines override them ("bind 5 NONE" unbinds 5).
    /// </summary>
    public static Dictionary<WowMods, Dictionary<int, int>> Parse(string text)
    {
        var byKey = new Dictionary<(WowMods, string), int>();
        for (int i = 0; i < DefaultBar.Length; i++) byKey[(WowMods.None, DefaultBar[i])] = 1;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith("bind ", StringComparison.OrdinalIgnoreCase)) continue;
            int space = line.IndexOf(' ', 5);
            if (space < 0) continue;
            var key = SplitKey(line[5..space]);
            byKey[key] = BarOf(line[(space + 1)..]);
        }
        var result = new Dictionary<WowMods, Dictionary<int, int>>();
        foreach (var ((mods, key), bar) in byKey)
        {
            int code = CodeOf(key);
            if (bar == 0 || code == 0) continue;
            if (!result.TryGetValue(mods, out var keys)) result[mods] = keys = new();
            keys[code] = bar;
        }
        return result;
    }

    /// <summary>The newest bindings file of the game folder (the account's, or a character's when it has its own).</summary>
    internal static string? FindFile(string gameFolder)
    {
        var account = Path.Combine(gameFolder, "WTF", "Account");
        if (!Directory.Exists(account)) return null;
        try
        {
            return Directory.EnumerateFiles(account, "bindings-cache.wtf", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true })
                .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Whether a program is the game (Wow.exe, WowClassic.exe, ...), not its voice helper.</summary>
    internal static bool IsGameExe(string path)
    {
        string name = Path.GetFileName(path);
        return name.StartsWith("Wow", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
               && !name.StartsWith("WowVoiceProxy", StringComparison.OrdinalIgnoreCase)
               && Directory.Exists(Path.Combine(Path.GetDirectoryName(path) ?? "", "WTF"));
    }

    // ------------------------------------------------------------------ the game in front

    private static readonly Dictionary<WowMods, Dictionary<int, int>> Defaults = Parse("");
    private static string? _file;
    private static DateTime _fileTime;
    private static Dictionary<WowMods, Dictionary<int, int>>? _binds;
    private static DateTime _nextLook = DateTime.MinValue;
    private static string? _gameFolder;
    private static IntPtr _lastWindow;

    /// <summary>
    /// The spell keys when the game is the window in front, else null. Looks at the foreground window at most twice a
    /// second and at the file every few seconds (the game rewrites it when you change a binding). Engine thread only.
    /// </summary>
    public static Dictionary<WowMods, Dictionary<int, int>>? InFront()
    {
        var fg = GetForegroundWindow();
        if (fg != _lastWindow)
        {
            _lastWindow = fg;
            _gameFolder = GameFolderOf(fg);
            _nextLook = DateTime.MinValue;
        }
        if (_gameFolder is null) return null;
        if (DateTime.Now >= _nextLook)
        {
            _nextLook = DateTime.Now.AddSeconds(3);
            var file = FindFile(_gameFolder);
            if (file is null)
            {
                _binds = null;
                _file = null;
            }
            else
            {
                var time = File.GetLastWriteTimeUtc(file);
                if (file != _file || time != _fileTime || _binds is null)
                {
                    try
                    {
                        _binds = Parse(File.ReadAllText(file));
                        _file = file;
                        _fileTime = time;
                        LiveLog.Write($"WoW keybinds: read {_binds.Values.Sum(k => k.Count)} spell keys");
                    }
                    catch (IOException)
                    {
                        // The game is writing it; try again shortly.
                    }
                }
            }
        }
        // No file yet (a new account): the default bar still applies.
        return _binds ?? Defaults;
    }

    /// <summary>Last state for the page: whether the game was in front and which file was read.</summary>
    public static string? LastFile => _file;

    private static string? GameFolderOf(IntPtr window)
    {
        if (window == IntPtr.Zero) return null;
        GetWindowThreadProcessId(window, out uint pid);
        var path = ProcessPath(pid);
        return path is not null && IsGameExe(path) ? Path.GetDirectoryName(path) : null;
    }

    internal static string? ProcessPath(uint pid)
    {
        IntPtr handle = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var buffer = new StringBuilder(1024);
            int size = buffer.Capacity;
            return QueryFullProcessImageName(handle, 0, buffer, ref size) ? buffer.ToString(0, size) : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(int access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);
}
