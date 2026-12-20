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

    /// <summary>W A S D, the arrows, Space, left Shift, left Ctrl, Esc (by HID code, as the quick fill).</summary>
    internal static readonly HashSet<int> HotKeys = [0x1A, 0x04, 0x16, 0x07, 0x52, 0x51, 0x50, 0x4F, 0x2C, 0xE1, 0xE0, 0x29];

    /// <summary>Colors for every key (by LED): <paramref name="colors"/> as "#RRGGBB", painted in <paramref name="pattern"/>.</summary>
    public static Dictionary<int, string> Paint(IReadOnlyList<LayoutKey> keys, IReadOnlyList<string> colors, Pattern pattern, int seed = 0)
    {
        var c = colors.Count > 0 ? colors : ["#FFFFFF"];
        var rows = keys.Select(k => (k.Y + k.H / 2) / 20).Distinct().OrderBy(y => y).ToList();
        var random = new Random(seed);
        var result = new Dictionary<int, string>();
        foreach (var k in keys)
            result[k.Led] = pattern switch
            {
                Pattern.GradientX => Blend(c, Math.Clamp((k.X + k.W / 2.0 - 24) / 752.0, 0, 1)),
                Pattern.GradientY => Blend(c, Math.Clamp((k.Y + k.H / 2.0 - 40) / 240.0, 0, 1)),
                Pattern.Highlight => HotKeys.Contains(k.Code) ? c[Math.Min(1, c.Count - 1)] : c[0],
                Pattern.Zones => c[Zone(k.Code) % c.Count],
                Pattern.Rows => c[rows.IndexOf((k.Y + k.H / 2) / 20) % c.Count],
                _ => c[random.Next(c.Count)],
            };
        return result;
    }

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

    /// <summary>A palette from colors on the keyboard: its most used ones (not black), up to eight.</summary>
    public static List<string> FromKeys(IEnumerable<string> colors) =>
        colors.Select(h => h.ToUpperInvariant()).Where(h => h != "#000000")
            .GroupBy(h => h).OrderByDescending(g => g.Count()).Take(8).Select(g => g.Key).ToList();
}
