using System.Diagnostics;
using Sonix.Keyboard;
using Sonix.Keyboard.Layout;

namespace KeyboardStudio.Services.Live;

// The live effects (rainbow, breathing, starlight, ripples, music, CPU load).
public sealed partial class LiveEngine
{
    // ------------------------------------------------------------------ effects

    private readonly Random _rng = new();
    private readonly Dictionary<int, double> _stars = new();
    private double _lastStarT;

    private readonly CpuMeter _cpu = new();

    /// <summary>
    /// CPU load as a meter across the keyboard: keys fill from the left, shading from the idle color to the busy
    /// color, the rest stays dim. The width follows the square root of the load, so the usual light load (a few to
    /// twenty percent) is visible and moves: 4% fills a fifth, 25% half, 100% all of it.
    /// </summary>
    internal static Rgb CpuMeterKey(Rgb idle, Rgb busy, double load, double x)
    {
        double level = Math.Sqrt(Math.Clamp(load, 0, 1));
        // A soft edge about a key wide, placed so that idle lights nothing and full load lights the last key fully.
        double edge = Math.Clamp((level * (1 + 1 / 12.0) - x) * 12, 0, 1);
        var lit = Rgb.Lerp(idle, busy, x);
        return Rgb.Lerp(idle * 0.08, lit, edge);
    }

    private void RenderEffect(LiveSettings cfg, double t, Dictionary<int, Rgb> colors, Spectrum? spectrum)
    {
        if (cfg.Effect == LiveEffect.CpuLoad && spectrum is not null) _cpu.Update(); // not for snapshots
        if (RenderInteractive(cfg, colors)) return;
        var c1 = Rgb.Parse(cfg.Color1);
        var c2 = Rgb.Parse(cfg.Color2);
        double speed = Math.Clamp(cfg.Speed, 1, 10) / 5.0;
        foreach (var k in _keys)
        {
            double x = (k.X + k.W / 2.0 - _minX) / Math.Max(1, _maxX - _minX); // 0 left .. 1 right
            double y = (k.Y + k.H / 2.0 - _minY) / Math.Max(1, _maxY - _minY); // 0 top .. 1 bottom
            colors[k.Led] = cfg.Effect switch
            {
                LiveEffect.RainbowWave => Rgb.FromHue((x * 360 - t * 90 * speed) % 360),
                LiveEffect.Breathing => c1 * (0.5 - 0.5 * Math.Cos(t * Math.PI * 0.5 * speed)),
                LiveEffect.Ripples => Ripple(c1, c2, x, y, t, speed),
                LiveEffect.CpuLoad => CpuMeterKey(c1, c2, _cpu.Load, x),
                LiveEffect.WindowsAccent => Accent(),
                LiveEffect.Music when spectrum is not null => cfg.Style switch
                {
                    MusicStyle.Pulse => Pulse(c1, c2, spectrum, x),
                    MusicStyle.Color => Rgb.Lerp(c1, c2, spectrum.Level),
                    MusicStyle.BarsColor => VolumeBar(c1, c2, spectrum, x, y),
                    MusicStyle.Wave => Wave(c1, c2, spectrum, x, y),
                    _ => Bar(c1, c2, spectrum, x, y),
                },
                _ => c2 * 0.15,
            };
        }
        if (cfg.Effect == LiveEffect.Starlight) Starlight(c1, c2, t, speed, colors);
    }

    private static Rgb Ripple(Rgb c1, Rgb c2, double x, double y, double t, double speed)
    {
        // Rings spreading from the middle of the keyboard (the layout is about 3.5 times wider than tall).
        double d = Math.Sqrt(Math.Pow((x - 0.5) * 3.5, 2) + Math.Pow(y - 0.5, 2));
        double wave = 0.5 + 0.5 * Math.Cos((d * 3.2 - t * speed * 1.6) * Math.PI * 2);
        return Rgb.Lerp(c2 * 0.25, c1, Math.Pow(wave, 3));
    }

    private void Starlight(Rgb c1, Rgb c2, double t, double speed, Dictionary<int, Rgb> colors)
    {
        double dt = Math.Clamp(t - _lastStarT, 0, 0.2);
        _lastStarT = t;
        // New stars: about 6 per second at speed 5.
        double expected = dt * 6 * speed;
        while (_rng.NextDouble() < expected)
        {
            _stars[_keys[_rng.Next(_keys.Count)].Led] = 1;
            expected -= 1;
        }
        foreach (var led in _stars.Keys.ToList())
        {
            _stars[led] -= dt * 0.9 * speed;
            if (_stars[led] <= 0) _stars.Remove(led);
        }
        foreach (var k in _keys)
            colors[k.Led] = Rgb.Lerp(c2 * 0.12, c1, _stars.TryGetValue(k.Led, out var v) ? v * v : 0);
    }

    private static Rgb Bar(Rgb c1, Rgb c2, Spectrum s, double x, double y)
    {
        double level = s.Band(x);
        double height = 1 - y; // bottom row is 0
        if (height > level + 0.04) return c2 * 0.05;
        return Rgb.Lerp(c1, c2, height);
    }

    /// <summary>Bars in one color for the whole keyboard, from the quiet color to the loud color with the volume.</summary>
    private static Rgb VolumeBar(Rgb quiet, Rgb loud, Spectrum s, double x, double y)
    {
        var color = Rgb.Lerp(quiet, loud, s.Level);
        double height = 1 - y;
        return height > s.Band(x) + 0.04 ? color * 0.05 : color;
    }

    /// <summary>Loudness scrolling right to left: the right column is now; each column fills from the bottom row.</summary>
    private static Rgb Wave(Rgb c1, Rgb c2, Spectrum s, double x, double y)
    {
        double level = s.LevelAgo(1 - x);
        double height = 1 - y; // bottom row is 0
        if (height > level + 0.04) return c2 * 0.05;
        return Rgb.Lerp(c1, c2, height);
    }

    private static Rgb Pulse(Rgb c1, Rgb c2, Spectrum s, double x)
    {
        double bass = s.Bass, treble = s.Treble;
        return Rgb.Lerp(c2 * 0.08, Rgb.Lerp(c1, c2, Math.Clamp(treble * 1.2, 0, 1)), Math.Clamp(bass, 0, 1)) * (0.85 + 0.15 * Math.Sin(x * Math.PI));
    }
}
