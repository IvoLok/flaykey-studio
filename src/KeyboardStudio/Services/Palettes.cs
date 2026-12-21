using Sonix.Keyboard.Layout;

namespace KeyboardStudio.Services;

/// <summary>A named set of colors for the per-key patterns: the first is the base, the second the accent.</summary>
public sealed record ColorPalette(string Name, List<string> Colors);

/// <summary>Built-in palettes (well-known open color schemes and mood sets) and the patterns that paint with them.</summary>
public static class Palettes
{
    public static readonly IReadOnlyList<ColorPalette> BuiltIn =
    [
        new("Nord", ["#5E81AC", "#88C0D0", "#81A1C1", "#BF616A", "#D08770", "#EBCB8B", "#A3BE8C", "#B48EAD"]),
        new("Dracula", ["#BD93F9", "#FF79C6", "#8BE9FD", "#50FA7B", "#FFB86C", "#FF5555", "#F1FA8C"]),
        new("Gruvbox", ["#D79921", "#FB4934", "#B8BB26", "#83A598", "#D3869B", "#8EC07C", "#FE8019"]),
        new("Catppuccin", ["#CBA6F7", "#F38BA8", "#FAB387", "#F9E2AF", "#A6E3A1", "#94E2D5", "#89B4FA"]),
        new("Solarized", ["#268BD2", "#CB4B16", "#B58900", "#DC322F", "#D33682", "#6C71C4", "#2AA198", "#859900"]),
        new("Tokyo Night", ["#7AA2F7", "#F7768E", "#BB9AF7", "#7DCFFF", "#9ECE6A", "#E0AF68"]),
        new("One Dark", ["#61AFEF", "#E06C75", "#C678DD", "#56B6C2", "#98C379", "#E5C07B"]),
        new("Monokai", ["#66D9EF", "#F92672", "#A6E22E", "#FD971F", "#E6DB74", "#AE81FF"]),
        new("Synthwave", ["#6A00F4", "#FF2E97", "#F72585", "#00F0FF", "#FFB000"]),
        new("Sunset", ["#C2185B", "#FEB47B", "#FF7E5F", "#FF5E62", "#7B1FA2"]),
        new("Ocean", ["#0077B6", "#00F5D4", "#0096C7", "#48CAE4", "#90E0EF", "#023E8A"]),
        new("Forest", ["#2D6A4F", "#D4A373", "#40916C", "#52B788", "#95D5B2", "#1B4332"]),
        new("Lava", ["#D00000", "#FFBA08", "#E85D04", "#F48C06", "#9D0208"]),
        new("Ice", ["#A2D2FF", "#FFFFFF", "#BDE0FE", "#CDB4DB", "#72EFDD", "#4EA8DE"]),
        new("Cyberpunk neon", ["#00FF9F", "#FF00C8", "#00B8FF", "#FCEE0C", "#8000FF"]),
        new("Pastel", ["#CDB4DB", "#FFAFCC", "#FFC8DD", "#BDE0FE", "#A2D2FF", "#CAFFBF"]),
    ];

    public enum Pattern { GradientX, GradientY, Highlight, Zones, Rows, Scatter }

    /// <summary>Ways to split the keyboard into zones for <see cref="Pattern.Zones"/>.</summary>
    public enum ZoneStyle { Classic, Gaming, TouchTyping, Halves, HomeRow }

    public static readonly IReadOnlyList<(ZoneStyle Style, string Name)> ZoneStyles =
    [
        (ZoneStyle.Classic, "Classic"), (ZoneStyle.Gaming, "Gaming"), (ZoneStyle.TouchTyping, "Touch typing"),
        (ZoneStyle.Halves, "Halves"), (ZoneStyle.HomeRow, "Home row"),
    ];

    /// <summary>What each zone of a style is called, in order (shown under the palette colors).</summary>
    public static IReadOnlyList<string> ZoneNames(ZoneStyle style) => style switch
    {
        ZoneStyle.Gaming => ["WASD + arrows", "Around WASD", "1–5", "Everything else"],
        ZoneStyle.TouchTyping => ["Left pinky", "Left ring", "Left middle", "Left index", "Right index", "Right middle", "Right ring", "Right pinky", "Thumbs", "Other"],
        ZoneStyle.Halves => ["Left half", "Right half", "Navigation", "Number pad"],
        ZoneStyle.HomeRow => ["Home row", "Other letters", "Everything else"],
        _ => ["F-row", "Letters", "Numbers + symbols", "Modifiers", "Navigation", "Number pad"],
    };

    /// <summary>A rainbow as a palette (the gradient patterns blend through it).</summary>
    public static readonly ColorPalette Rainbow = new("Rainbow", ["#FF0000", "#FF8000", "#FFFF00", "#00FF00", "#00FFFF", "#0000FF", "#8000FF", "#FF00FF"]);

    /// <summary>W A S D, the arrows, Space, left Shift, left Ctrl, Esc (by HID code, as the quick fill).</summary>
    internal static readonly HashSet<int> HotKeys = [0x1A, 0x04, 0x16, 0x07, 0x52, 0x51, 0x50, 0x4F, 0x2C, 0xE1, 0xE0, 0x29];

    /// <summary>Colors for every key (by LED): <paramref name="colors"/> as "#RRGGBB", painted in <paramref name="pattern"/>.</summary>
    public static Dictionary<int, string> Paint(IReadOnlyList<LayoutKey> keys, IReadOnlyList<string> colors, Pattern pattern, int seed = 0, ZoneStyle zones = ZoneStyle.Classic, IReadOnlyDictionary<int, int>? layoutZones = null)
    {
        var c = colors.Count > 0 ? colors : ["#FFFFFF"];
        var rows = keys.Select(k => (k.Y + k.H / 2) / 20).Distinct().OrderBy(y => y).ToList();
        double split = Split(keys);
        var random = new Random(seed);
        var result = new Dictionary<int, string>();
        foreach (var k in keys)
            result[k.Led] = pattern switch
            {
                Pattern.GradientX => Blend(c, Math.Clamp((k.X + k.W / 2.0 - 24) / 752.0, 0, 1)),
                Pattern.GradientY => Blend(c, Math.Clamp((k.Y + k.H / 2.0 - 40) / 240.0, 0, 1)),
                Pattern.Highlight => HotKeys.Contains(k.Code) ? c[Math.Min(1, c.Count - 1)] : c[0],
                Pattern.Zones => c[(layoutZones?.GetValueOrDefault(k.Led) ?? ZoneOf(zones, k, split)) % c.Count],
                Pattern.Rows => c[rows.IndexOf((k.Y + k.H / 2) / 20) % c.Count],
                _ => c[random.Next(c.Count)],
            };
        return result;
    }

    /// <summary>Where the left half ends: between G and H (or a guess for layouts without them).</summary>
    private static double Split(IReadOnlyList<LayoutKey> keys)
    {
        var g = keys.FirstOrDefault(k => k.Code == 0x0A);
        var h = keys.FirstOrDefault(k => k.Code == 0x0B);
        return g is not null && h is not null ? (g.X + g.W + h.X) / 2.0 : 300;
    }

    /// <summary>The zone a key is in for a style (see <see cref="ZoneNames"/>).</summary>
    internal static int ZoneOf(ZoneStyle style, LayoutKey k, double split) => style switch
    {
        ZoneStyle.Gaming => k.Code switch
        {
            0x1A or 0x04 or 0x16 or 0x07 or (>= 0x4F and <= 0x52) => 0,
            0x14 or 0x08 or 0x15 or 0x09 or 0x1D or 0x1B or 0x06 or 0xE1 or 0xE0 or 0xE2 or 0x2C or 0x2B => 1,
            >= 0x1E and <= 0x22 => 2,
            _ => 3,
        },
        ZoneStyle.TouchTyping => k.Code switch
        {
            0x35 or 0x1E or 0x14 or 0x04 or 0x1D or 0x2B or 0x39 or 0xE1 or 0xE0 => 0,
            0x1F or 0x1A or 0x16 or 0x1B => 1,
            0x20 or 0x08 or 0x07 or 0x06 => 2,
            0x21 or 0x22 or 0x15 or 0x17 or 0x09 or 0x0A or 0x19 or 0x05 => 3,
            0x23 or 0x24 or 0x1C or 0x18 or 0x0B or 0x0D or 0x11 or 0x10 => 4,
            0x25 or 0x0C or 0x0E or 0x36 => 5,
            0x26 or 0x12 or 0x0F or 0x37 => 6,
            0x27 or 0x2D or 0x2E or 0x13 or 0x2F or 0x30 or 0x31 or 0x33 or 0x34 or 0x38 or 0x28 or 0x2A or 0xE5 => 7,
            0x2C or 0xE2 or 0xE6 => 8,
            _ => 9,
        },
        ZoneStyle.Halves => k.Code switch
        {
            (>= 0x46 and <= 0x52) => 2,
            (>= 0x53 and <= 0x63) => 3,
            _ => k.X + k.W / 2.0 < split ? 0 : 1,
        },
        ZoneStyle.HomeRow => k.Code switch
        {
            0x04 or 0x16 or 0x07 or 0x09 or 0x0D or 0x0E or 0x0F or 0x33 => 0,
            >= 0x04 and <= 0x1D => 1,
            _ => 2,
        },
        _ => Zone(k.Code),
    };

    /// <summary>Key groups: 0 F-row and Esc, 1 letters, 2 number row and symbols, 3 modifiers and big keys, 4 navigation and arrows, 5 number pad.</summary>
    internal static int Zone(int code) => code switch
    {
        0x29 or (>= 0x3A and <= 0x48) => 0,
        >= 0x04 and <= 0x1D => 1,
        0x28 or 0x2A or 0x2B or 0x2C or 0x39 or 0x65 or (>= 0xE0 and <= 0xE7) => 3,
        >= 0x49 and <= 0x52 => 4,
        >= 0x53 and <= 0x63 => 5,
        _ => 2,
    };

    /// <summary>A point <paramref name="t"/> (0..1) along the colors, blended smoothly between neighbours.</summary>
    internal static string Blend(IReadOnlyList<string> colors, double t)
    {
        if (colors.Count == 1) return colors[0];
        double at = t * (colors.Count - 1);
        int i = Math.Min((int)at, colors.Count - 2);
        double f = at - i;
        var (a, b) = (Parse(colors[i]), Parse(colors[i + 1]));
        byte Mix(int x, int y) => (byte)Math.Round(x + (y - x) * f);
        return $"#{Mix(a.R, b.R):X2}{Mix(a.G, b.G):X2}{Mix(a.B, b.B):X2}";
    }

    private static (int R, int G, int B) Parse(string hex) =>
        KeyboardSetup.TryParseColor(hex, out var c) ? (c.R, c.G, c.B) : (255, 255, 255);

    /// <summary>
    /// A palette from colors on the keyboard, in zone order (Classic): the color most used in each zone, so Zones puts
    /// every color back where it was; then other often used colors, up to eight. Black is left out.
    /// </summary>
    public static List<string> FromKeys(IReadOnlyList<LayoutKey> keys, IReadOnlyDictionary<int, string> colors)
    {
        static string? Top(IEnumerable<string> hexes) =>
            hexes.Select(h => h.ToUpperInvariant()).Where(h => h != "#000000").GroupBy(h => h)
                .OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
        var list = new List<string>();
        int zones = ZoneNames(ZoneStyle.Classic).Count;
        for (int z = 0; z < zones; z++)
            if (Top(keys.Where(k => Zone(k.Code) == z && colors.ContainsKey(k.Led)).Select(k => colors[k.Led])) is { } hex && !list.Contains(hex))
                list.Add(hex);
        foreach (var hex in colors.Values.Select(h => h.ToUpperInvariant()).Where(h => h != "#000000")
                     .GroupBy(h => h).OrderByDescending(g => g.Count()).Select(g => g.Key))
            if (list.Count < 8 && !list.Contains(hex)) list.Add(hex);
        return list;
    }

    /// <summary>
    /// A saved layout as a zone shape: keys that share a color form one zone. Zones are in the order a palette taken
    /// from that layout lists its colors (see <see cref="FromKeys"/>), black (unlit) keys last, so painting the layout's
    /// own palette gives the layout back. Returns each key's zone (by LED) and a short name per zone.
    /// </summary>
    public static (Dictionary<int, int> ZoneOf, List<string> Names) ZonesFromLayout(IReadOnlyList<LayoutKey> keys, IReadOnlyDictionary<int, string> colors)
    {
        var order = FromKeys(keys, colors);
        foreach (var hex in colors.Values.Select(h => h.ToUpperInvariant()).GroupBy(h => h).OrderByDescending(g => g.Count()).Select(g => g.Key))
            if (!order.Contains(hex)) order.Add(hex);
        var zoneOf = new Dictionary<int, int>();
        foreach (var k in keys)
            zoneOf[k.Led] = colors.TryGetValue(k.Led, out var hex) ? Math.Max(0, order.IndexOf(hex.ToUpperInvariant())) : order.Count;
        var names = order.Select((hex, i) => hex == "#000000" ? "unlit keys" : $"zone {i + 1}").ToList();
        return (zoneOf, names);
    }
}
