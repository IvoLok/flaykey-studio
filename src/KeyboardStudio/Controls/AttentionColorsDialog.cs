using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using KeyboardStudio.Services;

namespace KeyboardStudio.Controls;

/// <summary>Picks the pulse color for each app that asks for attention, and the color for all others.</summary>
public static class AttentionColorsDialog
{
    public sealed record Result(Dictionary<string, string> Colors, string Default);

    public static Result? Ask(Window? owner, IReadOnlyDictionary<string, string> current, string defaultColor)
    {
        var rows = new StackPanel();
        var entries = new List<(string App, ColorButton Color, UIElement Row)>();

        void AddRow(string app, string hex)
        {
            if (entries.Any(e => e.App == app)) return;
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var name = new TextBlock { Text = app, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var color = new ColorButton { Color = ThemeManager.ParseColor(hex, Colors.RoyalBlue) };
            var remove = new Button { Content = "Remove", Margin = new Thickness(14, 0, 0, 0), Padding = new Thickness(8, 2, 8, 2) };
            Grid.SetColumn(color, 1);
            Grid.SetColumn(remove, 2);
            grid.Children.Add(name);
            grid.Children.Add(color);
            grid.Children.Add(remove);
            rows.Children.Add(grid);
            var entry = (app, color, (UIElement)grid);
            entries.Add(entry);
            remove.Click += (_, _) => { rows.Children.Remove(grid); entries.Remove(entry); };
        }
        foreach (var (app, hex) in current.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)) AddRow(app, hex);

        var running = new ComboBox { MinWidth = 200, IsEditable = true, ItemsSource = GameFinder.OpenApps().Select(a => a.Processes[0]).Order().ToList() };
        System.Windows.Automation.AutomationProperties.SetName(running, "App to add");
        var add = new Button { Content = "Add", Margin = new Thickness(8, 0, 0, 0), MinWidth = 70 };
        add.Click += (_, _) =>
        {
            var app = AutoSwitcher.NormalizeApp(running.Text ?? "");
            if (app.Length == 0) return;
            AddRow(app, "#FFFFFF");
            running.Text = "";
        };
        var pick = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        pick.Children.Add(running);
        pick.Children.Add(add);

        var others = new ColorButton { Color = ThemeManager.ParseColor(defaultColor, Colors.RoyalBlue) };
        var othersRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
        othersRow.Children.Add(new TextBlock { Text = "Any other app", Width = 170, VerticalAlignment = VerticalAlignment.Center });
        othersRow.Children.Add(others);

        var ok = new Button { Content = "OK", IsDefault = true, Style = (Style)Application.Current.FindResource("Primary"), Margin = new Thickness(8, 0, 0, 0), MinWidth = 80 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);

        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "Attention pulse colors", FontWeight = FontWeights.SemiBold, FontSize = 15 });
        panel.Children.Add(DialogWindow.Hint("When an app's taskbar button starts blinking, the keyboard pulses in that app's color. Apps by program name; add one from the apps that are open now, or type its name.",
            new Thickness(0, 4, 0, 12), 380));
        panel.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        panel.Children.Add(pick);
        panel.Children.Add(othersRow);
        panel.Children.Add(buttons);

        var w = DialogWindow.Create(owner, panel);
        ok.Click += (_, _) => w.DialogResult = true;
        if (w.ShowDialog() != true) return null;
        static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        return new Result(entries.ToDictionary(e => e.App, e => Hex(e.Color.Color), StringComparer.OrdinalIgnoreCase), Hex(others.Color));
    }
}
