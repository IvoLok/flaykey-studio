using System.Diagnostics;
using Sonix.Keyboard;
using Sonix.Keyboard.Layout;

namespace KeyboardStudio.Services.Live;

// The keyboard's own colors as the base under flares, and the shared drawing helpers (bars, meters, the stats pad).
public sealed partial class LiveEngine
{
    /// <summary>
    /// The keyboard's own colors (read back from it, already at its brightness) and the app's lighting settings at the
    /// time, or null if not read yet. A reading is trusted only while those settings are unchanged.
    /// </summary>
    private Dictionary<int, Rgb>? _ownColors;
    private string? _ownColorsFor;
    private int _ownColorsWrites = -1;

    /// <summary>How long after a settings write before reading the colors back: until then they can still be the old ones.</summary>
    private static readonly TimeSpan AfterWrite = TimeSpan.FromSeconds(5);

    /// <summary>When the last frame was sent. The keyboard keeps showing a streamed frame for a few seconds.</summary>
    private DateTime _lastStreamed = DateTime.MinValue;

    /// <summary>After this long without frames the keyboard surely shows its own lighting again, so it can be read.</summary>
    private static readonly TimeSpan OwnLightingBack = TimeSpan.FromSeconds(8);

    private DateTime _nextOwnCheck = DateTime.MinValue;
    private string _lighting = "";
    private DateTime _lightingSince = DateTime.MinValue;

    /// <summary>The app's lighting settings as one string, refreshed at most once a second.</summary>
    private string Lighting()
    {
        if (DateTime.Now < _nextOwnCheck && _lighting.Length > 0) return _lighting;
        var s = _device.Settings;
        string now = $"{s.ActiveLighting}|{s.Light}|{s.PerKeyBrightness}|" +
                     string.Join(",", s.PerKeyColors.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}:{kv.Value}"));
        if (now != _lighting)
        {
            _lighting = now;
            _lightingSince = DateTime.Now;
        }
        _nextOwnCheck = DateTime.Now.AddSeconds(1);
        return _lighting;
    }

    /// <summary>A reading holds until the lighting settings change or anything is written to the keyboard (a profile switch).</summary>
    private bool OwnColorsValid => _ownColors is not null && _ownColorsWrites == _device.Service.Writes && _ownColorsFor == Lighting();

    /// <summary>Whether the keyboard's own colors are known (read back, or saved per-key colors), not just guessed.</summary>
    private bool BaseKnown => OwnColorsValid || _device.Settings.ActiveLighting == LightingKind.PerKey;

    /// <summary>
    /// Reads the keyboard's own colors while nothing is being shown: never right before an alert, because frames sent
    /// just after a read-back don't show. Only when an alert is on (that is what needs them), when the app's lighting
    /// settings changed since the last reading (and then held still for 3 s), and 8 s after the last frame.
    /// </summary>
    private void ReadOwnColorsWhenIdle(LiveSettings cfg)
    {
        if (!cfg.AnyAlert && _timerEnd is null) return;
        if (OwnColorsValid || DateTime.Now - _lastStreamed < OwnLightingBack || DateTime.Now - _lightingSince < TimeSpan.FromSeconds(3)) return;
        if (DateTime.Now < _nextOwnRead || !_device.Service.IsConnected || _device.Service.IsBusy) return;
        // Odd while a write is running; right after one the keyboard may still show the previous colors.
        int writes = _device.Service.Writes;
        if (writes % 2 == 1 || DateTime.Now - _device.Service.LastWriteAt < AfterWrite) return;
        string forLighting = Lighting();
        var read = _device.Service.ReadLiveColors(out var error);
        if (read is null)
        {
            _nextOwnRead = DateTime.Now.AddSeconds(30);
            LiveLog.Write($"reading the keyboard's own colors failed{(error is null ? "" : ": " + error)}; trying again in 30 s");
            return;
        }
        _ownColors = read.ToDictionary(kv => kv.Key, kv => new Rgb(kv.Value.R / 255.0, kv.Value.G / 255.0, kv.Value.B / 255.0));
        _ownColorsFor = forLighting;
        _ownColorsWrites = writes;
        LiveLog.Write("read the keyboard's own colors");
    }

    private DateTime _nextOwnRead = DateTime.MinValue;

    private static Rgb ColorOr(string? hex, Rgb fallback) =>
        hex is not null && KeyboardSetup.TryParseColor(hex, out _) ? Rgb.Parse(hex) : fallback;

    /// <summary>The language-switch keys' color while typing in <paramref name="culture"/>.</summary>
    internal static string? LanguageColorFor(LiveSettings s, string? culture) =>
        (culture is null ? null : s.LanguageColors?.FirstOrDefault(kv => string.Equals(kv.Key, culture, StringComparison.OrdinalIgnoreCase)).Value) ?? s.LanguageColor;

    /// <summary>
    /// Alerts drawn without an effect start from what the keyboard shows on its own: the colors read from it, or the
    /// saved per-key colors, or a dim base for effects the app can't draw.
    /// </summary>
    /// <param name="onKeyboard">For handing back to the keyboard: its colors as read, as long as nothing was written since,
    /// even if the app's lighting changed meanwhile (an app profile whose colors were held back, see AutoSwitcher).</param>
    /// <summary>
    /// The per-key colors of the lighting profile that has WoW as its app, if automatic switching would turn it on and it
    /// isn't active yet: so the keybinds come in on WoW's colors at once, not on yours until the switcher catches up.
    /// </summary>
    private bool WowProfileBase(Dictionary<int, Rgb> colors)
    {
        var s = _device.Settings;
        if (colors.Count > 0 || !s.AutoSwitchProfiles) return false;
        try
        {
            var p = s.ProfilesOf(ProfileKind.Lighting).FirstOrDefault(p => p.Apps.Any(a => a.StartsWith("wow", StringComparison.OrdinalIgnoreCase)));
            if (p is null || s.IsActive(p)) return false; // active: the settings hold its colors already
            var l = Profile.Part(s.SetupOf(p), ProfileKind.Lighting);
            if (l.Lighting != LightingKind.PerKey || l.PerKeyColors is not { } perKey) return false;
            double level = Math.Clamp(l.PerKeyBrightness ?? LightSettings.MaxLevel, 0, LightSettings.MaxLevel) / (double)LightSettings.MaxLevel;
            foreach (var k in _keys)
                colors[k.Led] = perKey.TryGetValue(k.Led, out var hex) && KeyboardSetup.TryParseColor(hex, out var c)
                    ? new Rgb(c.R / 255.0, c.G / 255.0, c.B / 255.0) * level
                    : new Rgb(0.08, 0.08, 0.1);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false; // the profile list changed under us (UI thread); the next frame tries again
        }
    }

    private DateTime _previewChecked = DateTime.MinValue;
    private bool _preview;

    /// <summary>
    /// Per-key colors in the app that differ from what was written (being painted, a layout loaded, not saved yet):
    /// drawn live so the keyboard shows them right away; Save writes them. Checked a few times a second.
    /// </summary>
    private bool PreviewWanted()
    {
        if (DateTime.Now - _previewChecked < TimeSpan.FromMilliseconds(250)) return _preview;
        _previewChecked = DateTime.Now;
        try
        {
            var s = _device.Settings;
            // Painting not written yet, or live-only lighting: the app draws the per-key colors.
            _preview = s.ActiveLighting == LightingKind.PerKey && (AppLighting || s.LiveOnlyLighting || s.StateOf(SetupSection.Lighting) == SectionState.NotSent);
        }
        catch (InvalidOperationException)
        {
            // The colors were being replaced on the UI thread; the next check sees them.
        }
        return _preview;
    }

    /// <summary>What the keyboard shows by itself, as far as the app knows: the per-key colors stored on it, or a reading of it. Null if neither.</summary>
    private Dictionary<int, (byte R, byte G, byte B)>? StoredColors()
    {
        if (StoredColors(_device.Settings.OnKeyboard, _keys.Select(k => k.Led)) is { } stored) return stored;
        return OwnColorsValid ? _keys.Select(k => k.Led).Distinct().ToDictionary(led => led, led => _ownColors!.GetValueOrDefault(led).ToBytes()) : null;
    }

    /// <summary>The per-key colors of <paramref name="onKeyboard"/> at their brightness (keys without one are dark), or null if it holds an effect.</summary>
    internal static Dictionary<int, (byte R, byte G, byte B)>? StoredColors(KeyboardSetup onKeyboard, IEnumerable<int> leds)
    {
        if (onKeyboard is not { Lighting: LightingKind.PerKey, PerKeyColors: { } colors }) return null;
        double level = Math.Clamp(onKeyboard.PerKeyBrightness ?? LightSettings.MaxLevel, 0, LightSettings.MaxLevel) / (double)LightSettings.MaxLevel;
        return leds.Distinct().ToDictionary(led => led, led =>
            colors.TryGetValue(led, out var hex) && KeyboardSetup.TryParseColor(hex, out var c)
                ? (new Rgb(c.R / 255.0, c.G / 255.0, c.B / 255.0) * level).ToBytes() : ((byte)0, (byte)0, (byte)0));
    }

    private void EnsureBase(Dictionary<int, Rgb> colors, bool onKeyboard = false)
    {
        if (colors.Count > 0) return;
        // Colors read back from the keyboard, unless the app draws the lighting itself (then those are the stored ones, not these).
        if (!AppLighting && !PreviewWanted() && (OwnColorsValid || onKeyboard && _ownColors is not null && _ownColorsWrites == _device.Service.Writes))
        {
            foreach (var k in _keys) colors[k.Led] = _ownColors!.GetValueOrDefault(k.Led);
            return;
        }
        var s = _device.Settings;
        var perKey = s.ActiveLighting == LightingKind.PerKey ? s.PerKeyColors : null;
        // At the profile's per-key brightness, as the keyboard would show them.
        double level = Math.Clamp(s.PerKeyBrightness, 0, LightSettings.MaxLevel) / (double)LightSettings.MaxLevel;
        foreach (var k in _keys)
            colors[k.Led] = perKey is not null && perKey.TryGetValue(k.Led, out var hex) && KeyboardSetup.TryParseColor(hex, out var c)
                ? new Rgb(c.R / 255.0, c.G / 255.0, c.B / 255.0) * level
                : new Rgb(0.08, 0.08, 0.1);
    }

    private SystemMeters? _meters;
    private readonly LimitWatch _tempWatch = new(), _voltWatch = new();
    private DateTime _sensorNext = DateTime.MinValue, _sensorWarnUntil = DateTime.MinValue;

    /// <summary>Number-pad columns, bottom to top: CPU (1 4 7 Num), GPU (2 5 8 /), RAM (3 6 9 *).</summary>
    internal static readonly byte[][] PadColumns = [[0x59, 0x5C, 0x5F, 0x53], [0x5A, 0x5D, 0x60, 0x54], [0x5B, 0x5E, 0x61, 0x55]];

    /// <summary>
    /// One key of a number-pad meter: key <paramref name="index"/> (0 at the bottom) of 4 lights as the load passes
    /// its quarter, the top lit key partly, in a color from <paramref name="low"/> to <paramref name="high"/> with the load.
    /// </summary>
    internal static Rgb PadMeterKey(Rgb low, Rgb high, double load, int index, int count = 4)
    {
        double level = Math.Clamp(load, 0, 1);
        double fill = Math.Clamp(level * count - index, 0, 1);
        return Rgb.Lerp(low * 0.06, Rgb.Lerp(low, high, level), fill);
    }

    /// <summary>The number pad as CPU, GPU and RAM meters; its other keys go dark and Scroll Lock shows it's on.</summary>
    private void DrawStatsPad(LiveSettings cfg, Dictionary<int, Rgb> colors)
    {
        _meters ??= new SystemMeters();
        _meters.Update();
        var low = ColorOr(cfg.StatsLowColor, new Rgb(0.2, 1, 0.3));
        var high = ColorOr(cfg.StatsHighColor, new Rgb(1, 0.23, 0.19));
        var byCode = _keys.GroupBy(k => k.Code).ToDictionary(g => g.Key, g => g.First());
        foreach (var k in _keys.Where(k => k.Code is >= 0x53 and <= 0x63)) colors[k.Led] = new Rgb(0, 0, 0);
        double[] loads = [_meters.Cpu, _meters.Gpu, _meters.Ram];
        for (int c = 0; c < PadColumns.Length; c++)
            for (int i = 0; i < 4; i++)
                if (byCode.TryGetValue(PadColumns[c][i], out var key)) colors[key.Led] = PadMeterKey(low, high, loads[c], i);
        if (byCode.TryGetValue(0x47, out var scrollLock)) colors[scrollLock.Led] = low;
        // With HWiNFO sharing: CPU temperature on the last column (Enter, +, -), 30 °C empty to the warning limit full.
        HwInfoMonitor.Want();
        if (HwInfoMonitor.Latest?.Temperature is { } temp)
        {
            double level = (temp.Value - 30) / Math.Max(1, cfg.TempLimit - 30);
            byte[] column = [0x58, 0x57, 0x56];
            for (int i = 0; i < column.Length; i++)
                if (byCode.TryGetValue(column[i], out var key)) colors[key.Led] = PadMeterKey(low, high, level, i, column.Length);
        }    }

    /// <summary>F1..F12, left to right.</summary>
    private List<LayoutKey> FRow() => _fRow ??= _keys.Where(k => k.Code is >= 0x3A and <= 0x45).OrderBy(k => k.X).ToList();

    /// <summary>1..0, left to right.</summary>
    private List<LayoutKey> NumberRow() => _numberRow ??= _keys.Where(k => k.Code is >= 0x1E and <= 0x27).OrderBy(k => k.X).ToList();

    private List<LayoutKey>? _fRow, _numberRow;

    /// <summary>Three flashes of F1–F12 in <paramref name="hex"/> (a Steam download finished).</summary>
    private void RowFlash(string hex)
    {
        _rowFlashColor = ColorOr(hex, new Rgb(0.2, 1, 0.3));
        _rowFlashUntil = DateTime.Now.AddSeconds(1.8);
    }

    /// <summary>A progress bar on F1–F12: <paramref name="fill"/> 0..1 lights keys from the left, the last one partly.</summary>
    private void DrawFRowBar(Dictionary<int, Rgb> colors, double fill, Rgb color)
    {
        var row = FRow();
        for (int i = 0; i < row.Count; i++) colors[row[i].Led] = BarKey(color, fill, i, row.Count);
    }

    /// <summary>Key <paramref name="i"/> of <paramref name="count"/> in a bar filled to <paramref name="fill"/>: lit, partly lit, or a dim trace of the color.</summary>
    internal static Rgb BarKey(Rgb color, double fill, int i, int count) =>
        Rgb.Lerp(color * 0.08, color, Math.Clamp(Math.Clamp(fill, 0, 1) * count - i, 0, 1));

    /// <summary>
    /// Volume as a bar on the number row 1..0, dark red when muted; <paramref name="flashLeft"/> (seconds) blinks the row
    /// in the color for the end of the scale it is at (<paramref name="end"/>: 1 top, -1 bottom).
    /// </summary>
    private void DrawVolume(Dictionary<int, Rgb> colors, (string Level, string Max, string Min) look, float level, bool muted, int end, double flashLeft)
    {
        var row = NumberRow();
        for (int i = 0; i < row.Count; i++) colors[row[i].Led] = VolumeKeyColor(look, level, muted, end, flashLeft, i, row.Count);
    }

    /// <summary>Key <paramref name="i"/> of <paramref name="count"/> in the volume bar.</summary>
    internal static Rgb VolumeKeyColor((string Level, string Max, string Min) look, float level, bool muted, int end, double flashLeft, int i, int count)
    {
        if (end != 0 && flashLeft > 0 && flashLeft % 0.3 > 0.15) return end > 0 ? ColorOr(look.Max, Rgb.White) : ColorOr(look.Min, new Rgb(1, 0, 0));
        if (muted) return new Rgb(0.6, 0, 0);
        return Rgb.Lerp(new Rgb(0.05, 0.05, 0.05), ColorOr(look.Level, new Rgb(0.2, 1, 0.4)), Math.Clamp(level * count - i, 0, 1));
    }

}
