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

    /// <summary>Heat 0..1 as a thermal color: dark, blue, purple, red, orange, yellow, white.</summary>
    internal static Rgb HeatColor(double heat)
    {
        Rgb[] ramp = [new(0.02, 0.02, 0.06), new(0, 0.15, 1), new(0.6, 0, 0.9), new(1, 0, 0.1), new(1, 0.45, 0), new(1, 0.9, 0), new(1, 1, 1)];
        double h = Math.Clamp(heat, 0, 1) * (ramp.Length - 1);
        int i = Math.Min((int)h, ramp.Length - 2);
        return Rgb.Lerp(ramp[i], ramp[i + 1], h - i);
    }
}
