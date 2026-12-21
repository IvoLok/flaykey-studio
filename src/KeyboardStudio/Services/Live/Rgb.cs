using System.Diagnostics;
using Sonix.Keyboard;
using Sonix.Keyboard.Layout;

namespace KeyboardStudio.Services.Live;

/// <summary>A color with 0..1 channels.</summary>
internal readonly record struct Rgb(double R, double G, double B)
{
    public static readonly Rgb White = new(1, 1, 1);

    public static Rgb operator *(Rgb c, double k) => new(c.R * k, c.G * k, c.B * k);

    public static Rgb Lerp(Rgb a, Rgb b, double t) => new(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);

    public static Rgb Parse(string hex) =>
        KeyboardSetup.TryParseColor(hex, out var c) ? new Rgb(c.R / 255.0, c.G / 255.0, c.B / 255.0) : White;

    public static Rgb FromHue(double hue)
    {
        hue = (hue % 360 + 360) % 360 / 60;
        double x = 1 - Math.Abs(hue % 2 - 1);
        return (int)hue switch
        {
            0 => new(1, x, 0),
            1 => new(x, 1, 0),
            2 => new(0, 1, x),
            3 => new(0, x, 1),
            4 => new(x, 0, 1),
            _ => new(1, 0, x),
        };
    }

    public (byte R, byte G, byte B) ToBytes() =>
        ((byte)Math.Round(Math.Clamp(R, 0, 1) * 255), (byte)Math.Round(Math.Clamp(G, 0, 1) * 255), (byte)Math.Round(Math.Clamp(B, 0, 1) * 255));
}
