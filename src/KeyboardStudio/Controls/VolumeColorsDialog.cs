using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using KeyboardStudio.Services;
using KeyboardStudio.Services.Live;

namespace KeyboardStudio.Controls;

/// <summary>Picks each app's own volume colors: the level, and the flashes at max and min.</summary>
public static class VolumeColorsDialog
{
    public static Dictionary<string, AppVolumeColors>? Ask(Window? owner, LiveSettings s)
    {
        var entries = new List<Row>();
        var panel = Build(s, entries, out var ok);
        var w = DialogWindow.Create(owner, panel);
        ok.Click += (_, _) => w.DialogResult = true;
        return w.ShowDialog() == true ? Read(s, entries) : null;
    }

    internal sealed record Row(string App, ColorButton Level, ColorButton Max, ColorButton Min);

    /// <summary>What was picked; a flash color left as the one for every volume keeps following it (null).</summary>
    internal static Dictionary<string, AppVolumeColors> Read(LiveSettings s, IEnumerable<Row> entries)
    {
        static string Hex(ColorButton b) => $"#{b.Color.R:X2}{b.Color.G:X2}{b.Color.B:X2}";
        static string? Own(ColorButton b, string common) => string.Equals(Hex(b), common, StringComparison.OrdinalIgnoreCase) ? null : Hex(b);
        return entries.ToDictionary(e => e.App, e => new AppVolumeColors(Hex(e.Level), Own(e.Max, s.VolumeMaxColor), Own(e.Min, s.VolumeMinColor)), StringComparer.OrdinalIgnoreCase);
    }

    internal static StackPanel Build(LiveSettings s, List<Row> entries, out Button ok)
    {
        var rows = new StackPanel();
        Grid Line()
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            foreach (double width in new double[] { 170, 60, 60, 60 }) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            return grid;
        }
        void Put(Grid grid, UIElement e, int column)
        {
            Grid.SetColumn(e, column);
            grid.Children.Add(e);
        }

        var header = Line();
        string[] titles = ["Volume", "Max", "Min"];
        for (int i = 0; i < titles.Length; i++)
        {
            var title = new TextBlock { Text = titles[i], FontSize = 12 };
            title.SetResourceReference(TextBlock.ForegroundProperty, "Fg2");
            Put(header, title, i + 1);
        }
        void ShowHeader() => header.Visibility = entries.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        void AddRow(string app, AppVolumeColors? own)
        {
            if (entries.Any(e => string.Equals(e.App, app, StringComparison.OrdinalIgnoreCase))) return;
            ColorButton Swatch(string hex, string what)
            {
                var b = new ColorButton { Color = ThemeManager.ParseColor(hex, Colors.White), ShowHex = false, HorizontalAlignment = HorizontalAlignment.Left };
                AutomationProperties.SetName(b, $"{app}: {what}");
                return b;
            }
            var entry = new Row(app, Swatch(own?.Level ?? s.VolumeAppColor, "volume"), Swatch(own?.Max ?? s.VolumeMaxColor, "max"), Swatch(own?.Min ?? s.VolumeMinColor, "min"));
            var grid = Line();
            Put(grid, new TextBlock { Text = app, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 8, 0) }, 0);
            Put(grid, entry.Level, 1);
            Put(grid, entry.Max, 2);
            Put(grid, entry.Min, 3);
            var remove = new Button { Content = "Remove", Padding = new Thickness(8, 2, 8, 2) };
            Put(grid, remove, 4);
            rows.Children.Add(grid);
            entries.Add(entry);
            remove.Click += (_, _) => { rows.Children.Remove(grid); entries.Remove(entry); ShowHeader(); };
            ShowHeader();
        }
        foreach (var (app, own) in (s.VolumeApps ?? new()).OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)) AddRow(app, own);
        ShowHeader();

        var running = new ComboBox { MinWidth = 200, IsEditable = true, ItemsSource = GameFinder.OpenApps().Select(a => a.Processes[0]).Order().ToList() };
        AutomationProperties.SetName(running, "App to add");
        var add = new Button { Content = "Add", Margin = new Thickness(8, 0, 0, 0), MinWidth = 70 };
        add.Click += (_, _) =>
        {
            var app = AutoSwitcher.NormalizeApp(running.Text ?? "");
            if (app.Length == 0) return;
            AddRow(app, null);
            running.Text = "";
        };
        var pick = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        pick.Children.Add(running);
        pick.Children.Add(add);

        ok = new Button { Content = "OK", IsDefault = true, Style = (Style)Application.Current.FindResource("Primary"), Margin = new Thickness(8, 0, 0, 0), MinWidth = 80 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 });
        buttons.Children.Add(ok);

        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "App volume colors", FontWeight = FontWeights.SemiBold, FontSize = 15 });
        panel.Children.Add(DialogWindow.Hint("Shown on 1–0 when a key or the knob changes that app's volume. Add an app that's open now, or type its name.", new Thickness(0, 4, 0, 12), 420));
        panel.Children.Add(header);
        panel.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        panel.Children.Add(pick);
        panel.Children.Add(buttons);
        return panel;
    }
}
