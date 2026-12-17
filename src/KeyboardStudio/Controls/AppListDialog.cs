using System.Windows;
using System.Windows.Controls;
using KeyboardStudio.Services;

namespace KeyboardStudio.Controls;

/// <summary>Edits the list of apps (process names) that switch to a profile.</summary>
public static class AppListDialog
{
    public static List<string>? Ask(Window? owner, string profileName, IEnumerable<string> current)
    {
        var box = new TextBox
        {
            Text = string.Join(Environment.NewLine, current), AcceptsReturn = true, MinWidth = 320, Height = 140,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        var running = new ComboBox { MinWidth = 220, ItemsSource = AutoSwitcher.WindowedApps() };
        if (running.Items.Count > 0) running.SelectedIndex = 0;
        var add = new Button { Content = "Add", Margin = new Thickness(8, 0, 0, 0), MinWidth = 70 };
        add.Click += (_, _) =>
        {
            if (running.SelectedItem is not string app) return;
            var lines = Parse(box.Text);
            if (!lines.Contains(app)) lines.Add(app);
            box.Text = string.Join(Environment.NewLine, lines);
        };
        var pick = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        pick.Children.Add(running);
        pick.Children.Add(add);

        var ok = new Button { Content = "OK", IsDefault = true, Style = (Style)Application.Current.FindResource("Primary"), Margin = new Thickness(8, 0, 0, 0), MinWidth = 80 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);

        var hint = new TextBlock
        {
            Text = "One app per line, by its program name (\"cs2\" or \"cs2.exe\"). Pick from the apps that are open now:",
            TextWrapping = TextWrapping.Wrap, MaxWidth = 340, Margin = new Thickness(0, 0, 0, 8),
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Fg1");

        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = $"Apps that switch to \"{profileName}\"", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
        panel.Children.Add(hint);
        panel.Children.Add(pick);
        panel.Children.Add(box);
        panel.Children.Add(buttons);

        var w = new Window
        {
            Title = "Keyboard Studio", Content = panel, Owner = owner, SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        w.SetResourceReference(Window.BackgroundProperty, "Bg1");
        w.SetResourceReference(Window.ForegroundProperty, "Fg0");
        w.FontFamily = (System.Windows.Media.FontFamily)Application.Current.FindResource("UiFont");
        w.SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(w, App.Settings.Theme != "Light");
        ok.Click += (_, _) => w.DialogResult = true;
        return w.ShowDialog() == true ? Parse(box.Text) : null;
    }

    private static List<string> Parse(string text) =>
        text.Split(['\r', '\n', ','], StringSplitOptions.RemoveEmptyEntries)
            .Select(AutoSwitcher.NormalizeApp).Where(a => a.Length > 0).Distinct().ToList();
}
