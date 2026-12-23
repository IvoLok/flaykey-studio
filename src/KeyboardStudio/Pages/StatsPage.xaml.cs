using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using KeyboardStudio.Services;
using KeyboardStudio.Services.Live;

namespace KeyboardStudio.Pages;

/// <summary>Typing stats: presses per key over a range of days as a heatmap on the keyboard, the top keys and the busiest days.</summary>
public partial class StatsPage : UserControl
{
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private int? _days = 1;
    private (int Version, DateTime Day) _shown;

    public StatsPage()
    {
        InitializeComponent();
        CountBox.IsChecked = App.Settings.CountKeys;
        var legend = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        for (int i = 0; i <= 10; i++) legend.GradientStops.Add(new GradientStop(ToColor(Level(i / 10.0)), i / 10.0));
        Legend.Background = legend;
        _refresh.Tick += (_, _) =>
        {
            // Only drawing stops here: the presses are counted by TypingWatcher whether or not this page shows.
            if (Window.GetWindow(this)?.WindowState == WindowState.Minimized) return;
            if (_shown != (KeyStats.Version, DateTime.Today)) Refresh();
        };
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) { _refresh.Stop(); return; }
            Refresh();
            _refresh.Start();
        };
    }

    /// <summary>The heat color of a key at <paramref name="share"/> (0..1) of the busiest key; even a few presses show.</summary>
    internal static (byte R, byte G, byte B) Level(double share) =>
        LiveEngine.HeatColor(0.12 + 0.88 * Math.Sqrt(Math.Clamp(share, 0, 1))).ToBytes();

    private static Color ToColor((byte R, byte G, byte B) c) => Color.FromRgb(c.R, c.G, c.B);

    private void Refresh()
    {
        _shown = (KeyStats.Version, DateTime.Today);
        bool on = App.Settings.CountKeys;
        CountHint.Text = on ? "Counting. Turn it off any time; the counts stay until you clear them."
                            : "Off. Turn it on to start counting.";
        var totals = KeyStats.Totals(_days, DateTime.Now);
        foreach (var k in Board.Layout.Keys) Board.SetDetail(k.Led, null);
        var names = Board.Layout.Keys.GroupBy(k => k.Code).ToDictionary(g => g.Key, g => g.First());
        int max = totals.Count == 0 ? 0 : totals.Values.Max();
        var colors = new Dictionary<int, (byte, byte, byte)>();
        foreach (var (code, count) in totals)
            if (names.TryGetValue(code, out var key) && count > 0)
            {
                colors[key.Led] = Level((double)count / max);
                Board.SetDetail(key.Led, null, $"{key.Name}: {count:N0} presses");
            }
        Board.SetColors(colors);

        long sum = totals.Values.Sum(v => (long)v);
        var perDay = KeyStats.PerDay(_days, DateTime.Now);
        string range = _days switch { 1 => "today", 7 => "in the last 7 days", 30 => "in the last 30 days", _ => "in total" };
        Summary.Text = sum == 0 ? $"No key presses counted {range}."
            : _days == 1 ? $"{sum:N0} key presses today"
            : $"{sum:N0} key presses {range}, {sum / Math.Max(1, perDay.Count):N0} a day on the days you typed";

        TopKeys.Text = sum == 0 ? "Nothing yet."
            : string.Join("\n", totals.OrderByDescending(kv => kv.Value).Take(10).Select((kv, i) =>
                $"{i + 1,2}. {(names.TryGetValue(kv.Key, out var k) ? k.Name : $"key {kv.Key:X2}"),-10} {kv.Value,8:N0}  {100.0 * kv.Value / sum,4:0}%"));
        Days.Text = perDay.Count == 0 ? "Nothing yet."
            : string.Join("\n", perDay.AsEnumerable().Reverse().Take(14).Select(d =>
                $"{DateTime.ParseExact(d.Day, "yyyy-MM-dd", CultureInfo.InvariantCulture):ddd d MMM}  {d.Presses,8:N0}"));
    }

    private void Count_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.CountKeys = CountBox.IsChecked == true;
        App.Settings.Save();
        if (!App.Settings.CountKeys) KeyStats.Save();
        TypingWatcher.Check();
        Refresh();
    }

    private void Range_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tag }) return;
        _days = tag == "0" ? null : int.Parse(tag, CultureInfo.InvariantCulture);
        if (IsLoaded) Refresh();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(Window.GetWindow(this), "Delete all key counts? This can't be undone.", "FlayKey Studio",
                MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        KeyStats.Clear();
        foreach (var key in Board.Layout.Keys) Board.SetDetail(key.Led, null);
        Refresh();
    }
}
