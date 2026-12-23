using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace KeyboardStudio.Services;

public sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private Action? _balloonClick;

    public TrayIcon(Action show, Action exit)
    {
        var menu = new Forms.ContextMenuStrip();
        // Rebuilt each time it opens, so the profile list and the active profile are current.
        menu.Opening += (_, _) => BuildMenu(menu, show, exit);
        BuildMenu(menu, show, exit);
        menu.Renderer = new Forms.ToolStripProfessionalRenderer(new DarkMenuColors());
        menu.ForeColor = Color.FromArgb(0xEC, 0xEE, 0xF3);

        _icon = new Forms.NotifyIcon
        {
            Icon = AppIcon.CreateIcon(32),
            Text = "FlayKey Studio",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) show(); };
        _icon.BalloonTipClicked += (_, _) => _balloonClick?.Invoke();
    }

    private void BuildMenu(Forms.ContextMenuStrip menu, Action show, Action exit)
    {
        menu.Items.Clear();
        menu.Items.Add("Open FlayKey Studio", null, (_, _) => show());
        foreach (var d in App.Devices)
        {
            var device = d;
            if (d.Settings.Profiles.Count > 0)
            {
                var sub = new Forms.ToolStripMenuItem($"{d.Model.ShortName} profile");
                foreach (var p in d.Settings.Profiles.OrderBy(p => p.Kind))
                {
                    var profile = p;
                    string label = p.Kind == ProfileKind.General ? p.Name : $"{p.Name} ({Profile.KindName(p.Kind)})";
                    var item = new Forms.ToolStripMenuItem(label) { Checked = d.Settings.IsActive(p) };
                    item.Click += async (_, _) =>
                    {
                        // Macro changes not saved yet are kept in the profile being left rather than lost.
                        if (profile.Kind != ProfileKind.Lighting && device.Settings.MacrosUnsaved) device.Settings.SaveMacros();
                        if (profile.Kind != ProfileKind.Keys && device.Settings.Unsaved(SetupSection.Lighting)) device.Settings.SaveSection(SetupSection.Lighting);
                        var result = await ProfileManager.SwitchAsync(device, profile);
                        if (!result.Sent)
                            Notify($"{device.Model.ShortName}: {profile.Name}", result.Message);
                    };
                    sub.DropDownItems.Add(item);
                }
                sub.DropDown.Renderer = menu.Renderer;
                sub.DropDown.ForeColor = menu.ForeColor;
                menu.Items.Add(sub);
            }
            if (d.Live is { } live)
            {
                var item = new Forms.ToolStripMenuItem(live.EffectOn
                    ? $"Stop {d.Model.ShortName} live lighting"
                    : $"Start {d.Model.ShortName} live lighting ({Live.LiveEngine.Describe(d.Settings.Live with { Effect = d.Settings.Live.Effect == Live.LiveEffect.Off ? Live.LiveEffect.Music : d.Settings.Live.Effect })})");
                item.Click += (_, _) =>
                {
                    if (d.Settings.Live.Effect == Live.LiveEffect.Off) live.Settings = d.Settings.Live = d.Settings.Live with { Effect = Live.LiveEffect.Music };
                    live.EffectOn = !live.EffectOn;
                };
                menu.Items.Add(item);
            }
            menu.Items.Add($"Sync {d.Model.ShortName} screen clock", null, async (_, _) => await device.Service.SyncClockAsync());
        }
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => exit());
    }

    /// <summary>Tray tooltip text (Windows caps it at 127 characters).</summary>
    public void SetText(string text) => _icon.Text = text.Length > 127 ? text[..127] : text;

    /// <param name="click">What a click on the notification does, if anything.</param>
    public void Notify(string title, string text, bool warning = false, Action? click = null)
    {
        _balloonClick = click;
        _icon.ShowBalloonTip(8000, title, text, warning ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }

    private sealed class DarkMenuColors : Forms.ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Color.FromArgb(0x1C, 0x1F, 0x26);
        public override Color ImageMarginGradientBegin => Color.FromArgb(0x1C, 0x1F, 0x26);
        public override Color ImageMarginGradientMiddle => Color.FromArgb(0x1C, 0x1F, 0x26);
        public override Color ImageMarginGradientEnd => Color.FromArgb(0x1C, 0x1F, 0x26);
        public override Color MenuItemSelected => Color.FromArgb(0x33, 0xB4, 0x8C, 0xFF);
        public override Color MenuItemBorder => Color.FromArgb(0xB4, 0x8C, 0xFF);
        public override Color MenuBorder => Color.FromArgb(0x2F, 0x34, 0x40);
        public override Color SeparatorDark => Color.FromArgb(0x2F, 0x34, 0x40);
    }
}

/// <summary>
/// FlayKey Studio's icon, drawn in code: a keycap on a dark rounded square, glowing in the accent color from below.
/// The window and tray use the user's accent; app.ico (the program file, Start menu, Settings > Apps) is the default
/// accent, made from <see cref="Draw(int, Color)"/> at each size.
/// </summary>
public static class AppIcon
{
    public static readonly Color DefaultAccent = Color.FromArgb(0xB4, 0x8C, 0xFF);

    public static Bitmap Draw(int size)
    {
        var a = ThemeManager.ParseColor(App.Settings.Accent, System.Windows.Media.Color.FromRgb(0xB4, 0x8C, 0xFF));
        return Draw(size, Color.FromArgb(a.R, a.G, a.B));
    }

    /// <summary>Drawn four times larger and scaled down, so small sizes stay smooth.</summary>
    public static Bitmap Draw(int size, Color accent)
    {
        int big = size * 4;
        using var hi = new Bitmap(big, big);
        using (var g = Graphics.FromImage(hi))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            float u = big;
            RectangleF R(float x0, float y0, float x1, float y1) => new(x0 * u, y0 * u, (x1 - x0) * u, (y1 - y0) * u);
            Color Mix(Color a, Color b, float t) => Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
            var light = Mix(accent, Color.White, 0.55f);

            // Background: a dark rounded square.
            var bgRect = R(0.02f, 0.02f, 0.98f, 0.98f);
            using (var bg = Rounded(bgRect, 0.22f * u))
            using (var bgBrush = new LinearGradientBrush(bgRect, Color.FromArgb(0x2A, 0x2B, 0x36), Color.FromArgb(0x10, 0x11, 0x16), 90f))
                g.FillPath(bgBrush, bg);

            // The glow under the key: a wide soft one and a brighter core.
            using (var clip = Rounded(bgRect, 0.22f * u))
            {
                g.SetClip(clip);
                foreach (var (x0, y0, x1, y1, alpha) in new[] { (-0.1f, 0.42f, 1.1f, 1.12f, 255), (0.12f, 0.58f, 0.88f, 0.92f, 255) })
                {
                    using var glowPath = new GraphicsPath();
                    glowPath.AddEllipse(R(x0, y0, x1, y1));
                    using var glow = new PathGradientBrush(glowPath)
                    {
                        CenterColor = Color.FromArgb(alpha, alpha == 255 && y0 > 0.5f ? light : accent),
                        SurroundColors = [Color.FromArgb(0, accent)],
                        CenterPoint = new PointF(0.5f * u, 0.76f * u),
                    };
                    g.FillPath(glow, glowPath);
                }
                g.ResetClip();
            }

            // Keycap skirt: narrower at the top like a real keycap, rounded with a round-join outline in the same
            // brush, lit by the glow from below.
            var skirt = new[] { new PointF(0.29f * u, 0.20f * u), new PointF(0.71f * u, 0.20f * u), new PointF(0.77f * u, 0.70f * u), new PointF(0.23f * u, 0.70f * u) };
            var skirtRect = R(0.2f, 0.14f, 0.8f, 0.78f);
            using (var outline = new Pen(Color.FromArgb(170, 0x12, 0x11, 0x18), 0.17f * u) { LineJoin = LineJoin.Round })
                g.DrawPolygon(outline, skirt);
            using (var skirtBrush = new LinearGradientBrush(skirtRect, Color.FromArgb(0x2E, 0x2B, 0x3C), Mix(Color.FromArgb(0x2E, 0x2B, 0x3C), accent, 0.62f), 90f))
            {
                g.FillPolygon(skirtBrush, skirt);
                using var round = new Pen(skirtBrush, 0.12f * u) { LineJoin = LineJoin.Round };
                g.DrawPolygon(round, skirt);
            }
            // Top face, set toward the back of the key.
            var topRect = R(0.30f, 0.17f, 0.70f, 0.53f);
            using (var top = Rounded(topRect, 0.07f * u))
            using (var topBrush = new LinearGradientBrush(topRect, Mix(Color.FromArgb(0x55, 0x50, 0x70), accent, 0.15f), Color.FromArgb(0x3A, 0x36, 0x4C), 90f))
                g.FillPath(topBrush, top);

            // Where the light comes out under the key.
            using (var edge = Rounded(R(0.20f, 0.745f, 0.80f, 0.795f), 0.025f * u))
            using (var edgeBrush = new SolidBrush(light))
                g.FillPath(edgeBrush, edge);
        }

        var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(hi, new Rectangle(0, 0, size, size));
        }
        return bmp;
    }

    /// <summary>A Windows .ico with PNG images at the given sizes (how app.ico is made).</summary>
    public static void WriteIco(string path, Color accent, params int[] sizes)
    {
        var images = sizes.Select(s =>
        {
            using var bmp = Draw(s, accent);
            using var ms = new System.IO.MemoryStream();
            bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
            return (Size: s, Png: ms.ToArray());
        }).ToList();
        using var f = new System.IO.BinaryWriter(System.IO.File.Create(path));
        f.Write((short)0);
        f.Write((short)1);
        f.Write((short)images.Count);
        int offset = 6 + 16 * images.Count;
        foreach (var (s, png) in images)
        {
            f.Write((byte)(s >= 256 ? 0 : s));
            f.Write((byte)(s >= 256 ? 0 : s));
            f.Write((byte)0);
            f.Write((byte)0);
            f.Write((short)1);
            f.Write((short)32);
            f.Write(png.Length);
            f.Write(offset);
            offset += png.Length;
        }
        foreach (var (_, png) in images) f.Write(png);
    }

    public static Icon CreateIcon(int size)
    {
        using var bmp = Draw(size);
        var h = bmp.GetHicon();
        var icon = (Icon)Icon.FromHandle(h).Clone();
        DestroyIcon(h);
        return icon;
    }

    public static BitmapSource CreateImageSource(int size)
    {
        using var bmp = Draw(size);
        var h = bmp.GetHbitmap();
        try
        {
            return System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(h, IntPtr.Zero, System.Windows.Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        }
        finally
        {
            DeleteObject(h);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr h);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr h);

    private static GraphicsPath Rounded(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, rad * 2, rad * 2, 180, 90);
        p.AddArc(r.Right - rad * 2, r.Y, rad * 2, rad * 2, 270, 90);
        p.AddArc(r.Right - rad * 2, r.Bottom - rad * 2, rad * 2, rad * 2, 0, 90);
        p.AddArc(r.X, r.Bottom - rad * 2, rad * 2, rad * 2, 90, 90);
        p.CloseFigure();
        return p;
    }
}

public static class Autostart
{
    private const string RunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "KeyboardStudio";

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (key is null) return;
        if (enabled)
            key.SetValue(Name, $"\"{Environment.ProcessPath}\" --minimized");
        else
            key.DeleteValue(Name, throwOnMissingValue: false);
    }

    /// <summary>
    /// On the first start after AK980 Studio or F108 Studio: start this app with Windows instead of those, so two apps
    /// never drive the same keyboard at login.
    /// </summary>
    public static void ReplaceLegacy()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (key is null) return;
        foreach (var old in Sonix.Keyboard.KeyboardModel.All.Select(m => m.LegacyAppFolder))
            key.DeleteValue(old, throwOnMissingValue: false);
        key.SetValue(Name, $"\"{Environment.ProcessPath}\" --minimized");
    }
}
