using System.Runtime.InteropServices;

namespace KeyboardStudio.Services.Live;

/// <summary>
/// The main screen shrunk to a tiny image (<see cref="W"/> × <see cref="H"/>) about 20 times a second, for the screen
/// glow effect. GDI does the shrinking (StretchBlt with HALFTONE averages the pixels), on a background thread; nothing is
/// stored. Games in exclusive fullscreen and protected video can come out black: Windows doesn't let GDI see those.
/// </summary>
internal sealed class ScreenSampler
{
    public const int W = 48, H = 14;

    private readonly object _lock = new();
    private Rgb[] _image = new Rgb[W * H];
    private readonly Rgb[] _shown = new Rgb[W * H];
    private long _wantedTicks;
    private Thread? _thread;

    /// <summary>Call every frame while the effect shows; the sampler stops a few seconds after the last call.</summary>
    public void Wanted()
    {
        Interlocked.Exchange(ref _wantedTicks, DateTime.Now.Ticks);
        if (_thread is { IsAlive: true }) return;
        _thread = new Thread(Run) { IsBackground = true, Name = "Screen glow" };
        _thread.Start();
    }

    /// <summary>The color at (<paramref name="x"/>, <paramref name="y"/>), 0..1 each, eased toward the screen and a bit more vivid.</summary>
    public Rgb At(double x, double y)
    {
        double fx = Math.Clamp(x, 0, 1) * (W - 1), fy = Math.Clamp(y, 0, 1) * (H - 1);
        int x0 = (int)fx, y0 = (int)fy, x1 = Math.Min(x0 + 1, W - 1), y1 = Math.Min(y0 + 1, H - 1);
        Rgb P(int px, int py) => _shown[py * W + px];
        var top = Rgb.Lerp(P(x0, y0), P(x1, y0), fx - x0);
        var bottom = Rgb.Lerp(P(x0, y1), P(x1, y1), fx - x0);
        return Vivid(Rgb.Lerp(top, bottom, fy - y0));
    }

    /// <summary>Eases the shown image toward the latest capture; call once per frame before <see cref="At"/>.</summary>
    public void Step(double amount)
    {
        lock (_lock)
            for (int i = 0; i < _shown.Length; i++) _shown[i] = Rgb.Lerp(_shown[i], _image[i], amount);
    }

    /// <summary>LEDs wash colors out: push saturation up and lift dim colors a little so dark scenes still glow.</summary>
    internal static Rgb Vivid(Rgb c)
    {
        double max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
        if (max <= 0.001) return c;
        double gray = (max + min) / 2;
        Rgb boosted = new(Math.Clamp(gray + (c.R - gray) * 1.6, 0, 1), Math.Clamp(gray + (c.G - gray) * 1.6, 0, 1), Math.Clamp(gray + (c.B - gray) * 1.6, 0, 1));
        // Brightness max^0.6 instead of max: 10% becomes 25%, 50% becomes 66%, full stays full.
        return boosted * Math.Min(3, Math.Pow(max, 0.6) / max);
    }

    private void Run()
    {
        IntPtr screen = GetDC(IntPtr.Zero);
        IntPtr mem = CreateCompatibleDC(screen);
        var info = new BITMAPINFO { biSize = 40, biWidth = W, biHeight = -H, biPlanes = 1, biBitCount = 32 };
        IntPtr bitmap = CreateDIBSection(screen, ref info, 0, out IntPtr bits, IntPtr.Zero, 0);
        IntPtr old = SelectObject(mem, bitmap);
        SetStretchBltMode(mem, 4 /* HALFTONE */);
        SetBrushOrgEx(mem, 0, 0, IntPtr.Zero);
        var pixels = new byte[W * H * 4];
        try
        {
            while (DateTime.Now.Ticks - Interlocked.Read(ref _wantedTicks) < TimeSpan.TicksPerSecond * 3)
            {
                int sw = GetSystemMetrics(0), sh = GetSystemMetrics(1);
                if (StretchBlt(mem, 0, 0, W, H, screen, 0, 0, sw, sh, 0x00CC0020 /* SRCCOPY */))
                {
                    GdiFlush();
                    Marshal.Copy(bits, pixels, 0, pixels.Length);
                    var image = new Rgb[W * H];
                    for (int i = 0; i < image.Length; i++)
                        image[i] = new Rgb(pixels[i * 4 + 2] / 255.0, pixels[i * 4 + 1] / 255.0, pixels[i * 4] / 255.0);
                    lock (_lock) _image = image;
                }
                Thread.Sleep(50);
            }
        }
        finally
        {
            SelectObject(mem, old);
            DeleteObject(bitmap);
            DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public int biSize, biWidth, biHeight;
        public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        public int bmiColors;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] private static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr point);
    [DllImport("gdi32.dll")] private static extern bool StretchBlt(IntPtr dest, int dx, int dy, int dw, int dh, IntPtr src, int sx, int sy, int sw, int sh, uint rop);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
}
