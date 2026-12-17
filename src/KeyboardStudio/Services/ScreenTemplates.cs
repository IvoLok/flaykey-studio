using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using Sonix.Keyboard.Lcd;

namespace KeyboardStudio.Services;

public enum BannerSpeed { Slow, Normal, Fast }

/// <summary>Text on the screen: scrolling across like a ticker, or standing still (wrapped and sized to fit).</summary>
public sealed record BannerSpec(string Text, Color Fore, Color Back, bool Scroll = true, BannerSpeed Speed = BannerSpeed.Normal);

/// <summary>
/// Builds screen animations from text or a set of pictures, as ready-to-show 240×135 frames for a library frame
/// folder. The screen holds a limited number of frames (<see cref="LcdGeometry.MaxFrames"/>) shown for at most
/// <see cref="LcdAnimation.MaxDelayMs"/> each, so long scrolls take bigger steps and pictures that stay up
/// longer repeat their frame.
/// </summary>
public static class ScreenTemplates
{
    public const float ScrollFontPx = 64;
    private const string FontName = "Segoe UI Semibold";

    /// <summary>Hold time per frame for slideshows; a picture shown for 3 s is 6 frames of 500 ms.</summary>
    public const int SlideFrameMs = 500;

    public sealed record Result(List<(Bitmap Image, int DelayMs)> Frames, string? Note) : IDisposable
    {
        public void Dispose()
        {
            foreach (var f in Frames) f.Image.Dispose();
        }
    }

    private static int PxPerSecond(BannerSpeed s) => s switch { BannerSpeed.Slow => 60, BannerSpeed.Fast => 150, _ => 100 };

    public static Result Banner(BannerSpec spec, LcdGeometry g)
    {
        string text = spec.Text.Trim();
        if (text.Length == 0) text = " ";
        return spec.Scroll ? Scrolling(spec with { Text = text.ReplaceLineEndings(" ") }, g) : Still(spec with { Text = text }, g);
    }

    private static Result Scrolling(BannerSpec spec, LcdGeometry g)
    {
        using var font = new Font(FontName, ScrollFontPx, FontStyle.Regular, GraphicsUnit.Pixel);
        float textWidth;
        using (var probe = new Bitmap(1, 1))
        using (var pg = Graphics.FromImage(probe))
        {
            textWidth = pg.MeasureString(spec.Text, font, PointF.Empty, StringFormat.GenericTypographic).Width;
        }
        float travel = g.Width + textWidth;
        double speed = PxPerSecond(spec.Speed);
        // Aim for 25 frames a second; take bigger steps when the whole pass wouldn't fit in the screen's frames.
        double step = Math.Max(speed * 0.04, travel / g.MaxFrames);
        int count = Math.Min(g.MaxFrames, (int)Math.Ceiling(travel / step - 1e-6));
        int delay = Math.Clamp((int)Math.Round(step / speed * 1000 / 2) * 2, 20, LcdAnimation.MaxDelayMs);

        var frames = new List<(Bitmap, int)>(count);
        for (int i = 0; i < count; i++)
        {
            var bmp = NewFrame(g, spec.Back, out var gr);
            using (gr)
            using (var brush = new SolidBrush(spec.Fore))
            {
                float y = (g.Height - font.GetHeight(gr)) / 2;
                // The loop starts with the text just inside the left edge, so the first frame (the thumbnail and the
                // still preview) shows it; it then leaves on the left and comes back in from the right.
                double x = g.Width - (g.Width - 8 + i * step) % travel;
                gr.DrawString(spec.Text, font, brush, new PointF((float)x, y), StringFormat.GenericTypographic);
            }
            frames.Add((bmp, delay));
        }
        string? note = step > 16
            ? "This text is long for one pass, so it moves in bigger jumps. Shorter text scrolls more smoothly."
            : null;
        return new Result(frames, note);
    }

    private static Result Still(BannerSpec spec, LcdGeometry g)
    {
        var bmp = NewFrame(g, spec.Back, out var gr);
        using (gr)
        using (var brush = new SolidBrush(spec.Fore))
        using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        {
            var box = new RectangleF(8, 6, g.Width - 16, g.Height - 12);
            // The biggest size at which the wrapped text fits, without breaking a word across lines.
            Font? font = null;
            for (float size = 80; size >= 10; size -= 2)
            {
                font?.Dispose();
                font = new Font(FontName, size, FontStyle.Regular, GraphicsUnit.Pixel);
                var need = gr.MeasureString(spec.Text, font, new SizeF(box.Width, 10000), format, out int chars, out _);
                bool wordsFit = spec.Text.Split([' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries)
                    .All(w => gr.MeasureString(w, font).Width <= box.Width + 4);
                if (chars >= spec.Text.Length && need.Height <= box.Height && wordsFit) break;
            }
            gr.DrawString(spec.Text, font!, brush, box, format);
            font!.Dispose();
        }
        return new Result([(bmp, LcdAnimation.MaxDelayMs)], null);
    }

    /// <summary>How many frames a slideshow of <paramref name="pictures"/> needs at <paramref name="secondsEach"/>.</summary>
    public static int SlideFrames(int pictures, double secondsEach) => pictures * FramesPerSlide(secondsEach);

    private static int FramesPerSlide(double secondsEach) => Math.Max(1, (int)Math.Ceiling(secondsEach * 1000 / SlideFrameMs));

    /// <summary>Most seconds per picture that still fit <paramref name="pictures"/> into the screen's frames.</summary>
    public static double MaxSecondsEach(int pictures, LcdGeometry g) =>
        pictures == 0 ? 0 : g.MaxFrames / pictures * SlideFrameMs / 1000.0;

    /// <summary>
    /// The pictures in order, each shown for <paramref name="secondsEach"/> (the first frame of a GIF), scaled to
    /// show all of it (<paramref name="fill"/> false, with bars of <paramref name="back"/>) or to fill the screen.
    /// Pictures that don't fit into the frame limit are left out, which the note says.
    /// </summary>
    public static Result Slideshow(IReadOnlyList<string> files, double secondsEach, bool fill, Color back, LcdGeometry g)
    {
        // One picture needs no repeats: a single frame looks the same and uploads in a fraction of the time.
        int per = files.Count == 1 ? 1 : FramesPerSlide(secondsEach);
        int delay = Math.Clamp((int)Math.Round(secondsEach * 1000 / per / 2) * 2, 20, LcdAnimation.MaxDelayMs);
        int fits = Math.Min(files.Count, g.MaxFrames / per);
        var frames = new List<(Bitmap, int)>(fits * per);
        for (int i = 0; i < fits; i++)
        {
            using var img = Image.FromFile(files[i]);
            var bmp = NewFrame(g, back, out var gr);
            using (gr)
            {
                double scale = fill ? Math.Max((double)g.Width / img.Width, (double)g.Height / img.Height)
                                    : Math.Min((double)g.Width / img.Width, (double)g.Height / img.Height);
                float w = (float)(img.Width * scale), h = (float)(img.Height * scale);
                gr.DrawImage(img, (g.Width - w) / 2, (g.Height - h) / 2, w, h);
            }
            frames.Add((bmp, delay));
            for (int k = 1; k < per; k++) frames.Add(((Bitmap)bmp.Clone(), delay));
        }
        string? note = fits < files.Count
            ? $"Only the first {fits} of {files.Count} pictures fit at {secondsEach:0.#} s each (the screen holds {g.MaxFrames} frames, about {g.MaxFrames * SlideFrameMs / 1000} s)."
            : null;
        return new Result(frames, note);
    }

    private static Bitmap NewFrame(LcdGeometry g, Color back, out Graphics gr)
    {
        var bmp = new Bitmap(g.Width, g.Height);
        gr = Graphics.FromImage(bmp);
        gr.Clear(back);
        gr.SmoothingMode = SmoothingMode.AntiAlias;
        gr.InterpolationMode = InterpolationMode.HighQualityBicubic;
        gr.PixelOffsetMode = PixelOffsetMode.HighQuality;
        gr.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        return bmp;
    }
}
