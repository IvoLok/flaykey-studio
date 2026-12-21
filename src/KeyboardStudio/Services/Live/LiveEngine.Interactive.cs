using System.Collections.Concurrent;
using System.Diagnostics;

namespace KeyboardStudio.Services.Live;

/// <summary>Effects that follow the screen or your typing.</summary>
public sealed partial class LiveEngine
{
    public static bool IsTyping(LiveEffect e) => e is LiveEffect.TypingGlow or LiveEffect.TypingRipple or LiveEffect.TypingSplash
        or LiveEffect.TypingSpeed or LiveEffect.TypingHeat;

    /// <summary>Whether a typing effect is playing, so <see cref="TypingWatcher"/> should report key presses.</summary>
    public bool WantsTyping => _effectOn && IsTyping(_cfg.Effect);

    /// <summary>A key went down (HID usage), from the UI thread. Only which key, never kept beyond the effect.</summary>
    public void KeyPressed(int code)
    {
        if (_presses.Count < 256) _presses.Enqueue((code, _since.Elapsed.TotalSeconds));
    }

    private readonly Stopwatch _since = Stopwatch.StartNew();
    private readonly ConcurrentQueue<(int Code, double T)> _presses = new();
    private readonly List<Press> _recent = [];
    private readonly Dictionary<int, double> _heat = new();
    private readonly Queue<double> _typed = new();
    private Dictionary<int, LayoutKeyInfo>? _info;
    private double _lastInteractiveT, _wpm, _hue;
    private ScreenSampler? _screen;

    private readonly record struct Press(int Led, double X, double Y, double T, double Hue);

    /// <summary>A key's center in key widths (so distances are in keys) and its LED.</summary>
    private readonly record struct LayoutKeyInfo(int Led, double X, double Y);

    /// <summary>Draws the screen and typing effects; false for the others.</summary>
    private bool RenderInteractive(LiveSettings cfg, Dictionary<int, Rgb> colors)
    {
        if (cfg.Effect == LiveEffect.Ambient)
        {
            _screen ??= new ScreenSampler();
            _screen.Wanted();
            // Speed: how quickly the keys follow the screen (higher is snappier, lower is calmer).
            _screen.Step(Math.Clamp(cfg.Speed, 1, 10) / 20.0);
            foreach (var k in _keys)
            {
                double x = (k.X + k.W / 2.0 - _minX) / Math.Max(1, _maxX - _minX);
                double y = (k.Y + k.H / 2.0 - _minY) / Math.Max(1, _maxY - _minY);
                colors[k.Led] = _screen.At(x, y);
            }
            return true;
        }
        if (!IsTyping(cfg.Effect)) return false;

        double now = _since.Elapsed.TotalSeconds;
        double dt = Math.Clamp(now - _lastInteractiveT, 0, 0.25);
        _lastInteractiveT = now;
        double speed = Math.Clamp(cfg.Speed, 1, 10) / 5.0;
        var c1 = Rgb.Parse(cfg.Color1);
        var c2 = Rgb.Parse(cfg.Color2);
        TakePresses(cfg, now);

        switch (cfg.Effect)
        {
            case LiveEffect.TypingGlow:
            {
                double fade = 0.6 / speed; // seconds to fade most of the way
                var last = new Dictionary<int, double>();
                foreach (var p in _recent) last[p.Led] = p.T;
                foreach (var k in _keys)
                    colors[k.Led] = Rgb.Lerp(c2 * 0.1, c1, last.TryGetValue(k.Led, out var t) ? GlowLevel(now - t, fade) : 0);
                break;
            }
            case LiveEffect.TypingRipple:
                foreach (var k in _keys)
                {
                    var me = _info![k.Led];
                    double light = 0;
                    foreach (var p in _recent) light = Math.Max(light, RippleLevel(Distance(me, p), now - p.T, speed));
                    colors[k.Led] = Rgb.Lerp(c2 * 0.1, c1, light);
                }
                break;
            case LiveEffect.TypingSplash:
                foreach (var k in _keys)
                {
                    var me = _info![k.Led];
                    var color = new Rgb(0, 0, 0);
                    foreach (var p in _recent)
                    {
                        double level = SplashLevel(Distance(me, p), now - p.T, speed);
                        if (level > 0) color = Rgb.Lerp(color, Rgb.FromHue(p.Hue), level);
                    }
                    colors[k.Led] = color;
                }
                break;
            case LiveEffect.TypingSpeed:
            {
                double level = Math.Clamp(_wpm / 100, 0, 1);
                var mood = Rgb.Lerp(c1, c2, level) * (0.25 + 0.75 * level);
                foreach (var k in _keys) colors[k.Led] = mood;
                var row = FRow();
                for (int i = 0; i < row.Count; i++) colors[row[i].Led] = BarKey(c2, level, i, row.Count);
                break;
            }
            case LiveEffect.TypingHeat:
            {
                double cooling = Math.Exp(-dt * speed / 20); // about 20 s to cool at the middle speed
                foreach (var led in _heat.Keys.ToList())
                {
                    _heat[led] *= cooling;
                    if (_heat[led] < 0.005) _heat.Remove(led);
                }
                foreach (var k in _keys) colors[k.Led] = HeatColor(_heat.GetValueOrDefault(k.Led));
                break;
            }
        }
        return true;
    }

    /// <summary>Moves new presses into the effect's state and drops old ones.</summary>
    private void TakePresses(LiveSettings cfg, double now)
    {
        _info ??= _keys.ToDictionary(k => k.Led, k => new LayoutKeyInfo(k.Led, (k.X + k.W / 2.0) / KeyUnit, (k.Y + k.H / 2.0) / KeyUnit));
        var byCode = _byCode ??= _keys.GroupBy(k => k.Code).ToDictionary(g => g.Key, g => g.First().Led);
        while (_presses.TryDequeue(out var press))
        {
            _typed.Enqueue(press.T);
            if (!byCode.TryGetValue(press.Code, out int led) || !_info.TryGetValue(led, out var at)) continue;
            _hue = (_hue + 47) % 360; // a well-spread new hue each press
            _recent.Add(new Press(led, at.X, at.Y, press.T, _hue));
            if (cfg.Effect == LiveEffect.TypingHeat)
                foreach (var k in _info.Values)
                {
                    double d = Math.Sqrt(Math.Pow(k.X - at.X, 2) + Math.Pow(k.Y - at.Y, 2));
                    double add = d < 0.1 ? 0.3 : d < 1.3 ? 0.06 : 0;
                    if (add > 0) _heat[k.Led] = Math.Min(1, _heat.GetValueOrDefault(k.Led) + add);
                }
        }
        _recent.RemoveAll(p => now - p.T > 3);
        if (_recent.Count > 60) _recent.RemoveRange(0, _recent.Count - 60);
        while (_typed.Count > 0 && now - _typed.Peek() > TypingWindow) _typed.Dequeue();
        _wpm += (Wpm(_typed.Count, TypingWindow) - _wpm) * 0.08;
    }

    private Dictionary<int, int>? _byCode;

    /// <summary>The usual key pitch in layout units (a plain letter key and the gap next to it).</summary>
    private const double KeyUnit = 33.5;

    /// <summary>Typing speed is counted over this many seconds.</summary>
    private const double TypingWindow = 6;

    private static double Distance(LayoutKeyInfo k, Press p) => Math.Sqrt(Math.Pow(k.X - p.X, 2) + Math.Pow(k.Y - p.Y, 2));

    /// <summary>Words per minute from key presses in a window (a word is 5 keys, the usual measure).</summary>
    internal static double Wpm(int presses, double seconds) => seconds <= 0 ? 0 : presses / seconds * 60 / 5;

    /// <summary>A pressed key's glow: full at once, then fading over about <paramref name="fade"/> seconds.</summary>
    internal static double GlowLevel(double age, double fade) => age < 0 ? 0 : Math.Exp(-age / Math.Max(0.05, fade) * 2.3);

    /// <summary>
    /// A ring from a press: it travels about 14 keys a second at the middle speed, is a key and a half thick, and fades
    /// over a second and a half. <paramref name="distance"/> is in keys.
    /// </summary>
    internal static double RippleLevel(double distance, double age, double speed)
    {
        if (age < 0) return 0;
        double radius = age * 14 * speed;
        double ring = Math.Exp(-Math.Pow((distance - radius) / 0.75, 2));
        double fade = Math.Max(0, 1 - age * speed / 1.5);
        return ring * fade;
    }

    /// <summary>A splash: a spot that grows to about 2.5 keys in a third of a second and fades over a second.</summary>
    internal static double SplashLevel(double distance, double age, double speed)
    {
        if (age < 0) return 0;
        double radius = 0.6 + 1.9 * Math.Min(1, age * speed * 3);
        double edge = Math.Clamp(radius - distance, 0, 1);
        double fade = Math.Max(0, 1 - age * speed);
        return edge * fade;
    }

    // ------------------------------------------------------------------ Windows accent color

    private Rgb _accent = new(0, 0.47, 0.84);
    private DateTime _accentNext = DateTime.MinValue;

    /// <summary>Windows' accent color, looked up every 2 s so a change shows almost at once.</summary>
    private Rgb Accent()
    {
        if (DateTime.Now >= _accentNext)
        {
            _accentNext = DateTime.Now.AddSeconds(2);
            if (SystemSignals.AccentColor() is var (r, g, b)) _accent = new Rgb(r / 255.0, g / 255.0, b / 255.0);
        }
        return _accent;
    }

    // ------------------------------------------------------------------ Discord voice on the number pad

    /// <summary>Voice levels of the last frames, newest last: the pad's columns show it at different ages, so it scrolls.</summary>
    private readonly Queue<double> _voice = new();

    /// <summary>Frames between neighboring columns (40 ms each), so a word travels across the pad in about a third of a second.</summary>
    private const int VoiceColumnLag = 3;

    private const int VoiceColumns = 4;

    /// <summary>Your own voice's levels, like <see cref="_voice"/> (Me and Both).</summary>
    private readonly Queue<double> _myVoice = new();

    /// <summary>Adds this frame's levels; true while any of the shown levels is above zero (someone talks, or just stopped).</summary>
    private bool VoiceHistory(double level, double mine = 0)
    {
        _voice.Enqueue(level);
        _myVoice.Enqueue(mine);
        while (_voice.Count > VoiceColumnLag * (VoiceColumns - 1) + 1) _voice.Dequeue();
        while (_myVoice.Count > VoiceColumnLag * (VoiceColumns - 1) + 1) _myVoice.Dequeue();
        return _voice.Any(v => v > 0) || _myVoice.Any(v => v > 0);
    }

    /// <summary>
    /// The number pad as a level meter: each column fills from the bottom with the voice level, the right column now and
    /// each column to its left a little older; unlit pad keys go dark. Your own voice is drawn in <paramref name="mine"/>'s
    /// color; where both fill a key, it shows whoever is louder there (mixed when close).
    /// </summary>
    /// <param name="pitch">Equalizer bars instead (low voices left, high right), when the Discord-only capture gives them.</param>
    private void DrawVoicePad(Dictionary<int, Rgb> colors, Rgb bottom, Rgb top, bool pitch = false, Rgb? mine = null)
    {
        var pad = _pad ??= _keys.Where(k => k.Code is >= 0x53 and <= 0x63).ToList();
        if (pad.Count == 0) return;
        double minX = pad.Min(k => k.X), maxX = pad.Max(k => k.X + k.W);
        double minY = pad.Min(k => k.Y), maxY = pad.Max(k => k.Y + k.H);
        var history = _voice.ToArray();
        var myHistory = _myVoice.ToArray();
        // Without the Discord-only capture (older Windows), the scrolling meter instead.
        var bands = pitch && DiscordPings.PitchWorks ? DiscordPings.VoicePitch : null;
        foreach (var k in pad)
        {
            // Column from the key's center (the wide 0 counts as its left column), height 0 at the bottom row.
            int column = Math.Clamp((int)((k.X + k.W / 4.0 - minX) / (maxX - minX) * VoiceColumns), 0, VoiceColumns - 1);
            double height = 1 - (k.Y + k.H / 2.0 - minY) / (maxY - minY);
            int age = (VoiceColumns - 1 - column) * VoiceColumnLag;
            double level = bands is not null ? bands[Math.Min(column, bands.Length - 1)] : history.Length > age ? history[history.Length - 1 - age] : 0;
            // Your voice has no pitch (only the microphone's level): it scrolls, also with pitch bars.
            double my = myHistory.Length > age ? myHistory[myHistory.Length - 1 - age] : 0;
            var color = Rgb.Lerp(bottom, top, height);
            double theirs = VoiceKeyFill(level, height), own = mine is null ? 0 : VoiceKeyFill(my, height);
            if (own > 0) color = Rgb.Lerp(color, mine!.Value, own / (theirs + own));
            colors[k.Led] = Rgb.Lerp(color * 0.06, color, Math.Max(theirs, own));
        }
    }

    /// <summary>The meter's bottom and top colors for the chosen coloring (the same color twice for one color).</summary>
    internal static (Rgb Bottom, Rgb Top) VoiceMeterColors(LiveSettings cfg)
    {
        var discord = new Rgb(0x58 / 255.0, 0x65 / 255.0, 0xF2 / 255.0);
        switch (cfg.DiscordVoiceColors)
        {
            case VoiceColors.Two:
                return (ColorOr(cfg.DiscordVoiceColor, discord), ColorOr(cfg.DiscordVoiceColor2, discord));
            case VoiceColors.One:
                var one = ColorOr(cfg.DiscordVoiceColor, discord);
                return (one, one);
            default:
                var app = ColorOr(AttentionWatcher.ColorFor(cfg, "discord") ?? cfg.AttentionColor, discord);
                return (app, app);
        }
    }

    private List<Sonix.Keyboard.Layout.LayoutKey>? _pad;

    /// <summary>
    /// How lit a pad key at <paramref name="height"/> (0 bottom row .. 1 top row) is at a voice <paramref name="level"/>:
    /// the bottom row lights first, the top row only for the loudest; the edge row is partly lit.
    /// </summary>
    internal static double VoiceKeyFill(double level, double height) =>
        level <= 0 ? 0 : Math.Clamp(5 * Math.Clamp(level, 0, 1) - 4 * height, 0, 1);

    // ------------------------------------------------------------------ World of Warcraft keybinds

    private bool _wasAway;
    private static readonly object WowLock = new();

    /// <summary>The game's spell keys while it's in front (one lookup at a time: both keyboards' engines may ask).</summary>
    private static Dictionary<WowMods, Dictionary<int, int>>? WowInFront()
    {
        lock (WowLock) return WowBindings.InFront();
    }

    /// <summary>
    /// The spell keys for the held modifiers in their bar's color on a dimmed keyboard, the held modifier keys white.
    /// </summary>
    private void DrawWowKeys(LiveSettings cfg, Dictionary<int, Rgb> colors, Dictionary<WowMods, Dictionary<int, int>> binds, WowMods held)
    {
        double dim = Math.Clamp(cfg.WowDim, 0, 60) / 100.0;
        var bound = binds.GetValueOrDefault(held);
        var heldKeys = WowModifierKeys(held);
        foreach (var k in _keys)
        {
            if (bound is not null && bound.TryGetValue(k.Code, out int bar)) colors[k.Led] = ColorOr(cfg.WowColor(bar), Rgb.White);
            else if (heldKeys.Contains(k.Code)) colors[k.Led] = Rgb.White;
            else colors[k.Led] = colors[k.Led] * dim;
        }
    }

    /// <summary>The keys of the held modifiers, both sides.</summary>
    internal static HashSet<int> WowModifierKeys(WowMods held)
    {
        var keys = new HashSet<int>();
        if (held.HasFlag(WowMods.Shift)) keys.UnionWith([Shortcuts.LeftShift, Shortcuts.RightShift]);
        if (held.HasFlag(WowMods.Ctrl)) keys.UnionWith([Shortcuts.LeftCtrl, Shortcuts.RightCtrl]);
        if (held.HasFlag(WowMods.Alt)) keys.UnionWith([Shortcuts.LeftAlt, Shortcuts.RightAlt]);
        return keys;
    }

    /// <summary>Heat 0..1 as a thermal color: dark, blue, purple, red, orange, yellow, white.</summary>
    internal static Rgb HeatColor(double heat)
    {
        Rgb[] ramp = [new(0.02, 0.02, 0.06), new(0, 0.15, 1), new(0.6, 0, 0.9), new(1, 0, 0.1), new(1, 0.45, 0), new(1, 0.9, 0), new(1, 1, 1)];
        double h = Math.Clamp(heat, 0, 1) * (ramp.Length - 1);
        int i = Math.Min((int)h, ramp.Length - 2);
        return Rgb.Lerp(ramp[i], ramp[i + 1], h - i);
    }
}
