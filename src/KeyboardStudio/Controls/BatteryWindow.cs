using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using KeyboardStudio.Services;

namespace KeyboardStudio.Controls;

/// <summary>The last 7 days of battery readings as a line, with the time-left estimate.</summary>
public static class BatteryWindow
{
    private const double W = 560, H = 200;
    private static readonly TimeSpan Range = TimeSpan.FromDays(7);

    public static void Show(Window? owner, DeviceContext d)
    {
        var readings = d.Service.BatteryLog.Readings;
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = $"{d.Model.Name} battery", FontWeight = FontWeights.SemiBold, FontSize = 15 });

        var estimate = BatteryHistory.Estimate(readings);
        string summary = d.Service.BatteryPercent is int pct
            ? $"{pct}% ({BatteryFormat.Age(d.Service)}). " + (estimate is { } left ? $"At the recent rate it lasts {BatteryHistory.Describe(left)} more." : "Not enough readings yet to estimate how long it lasts.")
            : "No reading yet.";
        panel.Children.Add(Hint(summary, new Thickness(0, 4, 0, 14)));

        var now = DateTime.Now;
        var shown = readings.Where(r => r.Time >= now - Range).ToList();
        panel.Children.Add(shown.Count >= 2 ? Chart(shown, now) : Hint("The graph fills in as readings come in.", new Thickness(0, 0, 0, 8)));
        panel.Children.Add(Hint("The keyboard only reports its battery in 2.4G mode, while Keyboard Studio runs (Settings → Battery sets how often it asks). Gaps are times it was on the cable, off, or the app was closed.",
            new Thickness(0, 12, 0, 0), wrap: true));

        var close = new Button { Content = "Close", IsCancel = true, IsDefault = true, MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        panel.Children.Add(close);

        var w = new Window
        {
            Title = "Keyboard Studio", Content = panel, Owner = owner, SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        w.SetResourceReference(Window.BackgroundProperty, "Bg1");
        w.SetResourceReference(Window.ForegroundProperty, "Fg0");
        w.FontFamily = (FontFamily)Application.Current.FindResource("UiFont");
        w.SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(w, App.Settings.Theme != "Light");
        close.Click += (_, _) => w.Close();
        w.ShowDialog();
    }

    private static TextBlock Hint(string text, Thickness margin, bool wrap = false)
    {
        var t = new TextBlock { Text = text, Margin = margin, MaxWidth = W + 40, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Fg1");
        return t;
    }

    private static UIElement Chart(List<(DateTime Time, int Percent)> readings, DateTime now)
    {
        var canvas = new Canvas { Width = W + 40, Height = H + 24 };
        double X(DateTime t) => 40 + (t - (now - Range)).TotalSeconds / Range.TotalSeconds * W;
        double Y(double pct) => H - pct / 100 * H;

        foreach (var level in new[] { 0, 25, 50, 75, 100 })
        {
            var grid = new Line { X1 = 40, X2 = 40 + W, Y1 = Y(level), Y2 = Y(level), StrokeThickness = 1 };
            grid.SetResourceReference(Shape.StrokeProperty, "Bg3");
            canvas.Children.Add(grid);
            var label = new TextBlock { Text = $"{level}%", FontSize = 10 };
            label.SetResourceReference(TextBlock.ForegroundProperty, "Fg2");
            Canvas.SetLeft(label, 0);
            Canvas.SetTop(label, Y(level) - 7);
            canvas.Children.Add(label);
        }
        for (int day = 0; day <= 7; day++)
        {
            var t = now.Date.AddDays(-day);
            if (t < now - Range) break;
            var label = new TextBlock { Text = day == 0 ? "today" : t.ToString("ddd"), FontSize = 10 };
            label.SetResourceReference(TextBlock.ForegroundProperty, "Fg2");
            Canvas.SetLeft(label, X(t) - 8);
            Canvas.SetTop(label, H + 6);
            canvas.Children.Add(label);
        }

        // One line per stretch of readings; a gap of more than an hour breaks the line instead of drawing across it.
        var points = new PointCollection();
        void Flush()
        {
            if (points.Count >= 2)
            {
                var line = new Polyline { Points = points, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
                line.SetResourceReference(Shape.StrokeProperty, "Accent");
                canvas.Children.Add(line);
            }
            points = new PointCollection();
        }
        for (int i = 0; i < readings.Count; i++)
        {
            if (i > 0 && readings[i].Time - readings[i - 1].Time > TimeSpan.FromHours(1)) Flush();
            points.Add(new Point(X(readings[i].Time), Y(readings[i].Percent)));
        }
        Flush();
        return canvas;
    }
}
