using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using KeyboardStudio.Services;

namespace KeyboardStudio.Controls;

/// <summary>Picks the color of the language-switch keys for each input language.</summary>
public static class LanguageColorsDialog
{
    public sealed record Result(Dictionary<string, string> Colors, string Default);

    public static Result? Ask(Window? owner, IReadOnlyList<CultureInfo> languages, string? mainLanguage, IReadOnlyDictionary<string, string> current, string defaultColor)
    {
        static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        var rows = new StackPanel();
        var buttons = new List<(string Culture, ColorButton Color)>();
        var others = languages.Where(c => !string.Equals(c.Name, mainLanguage, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var lang in others)
        {
            string hex = current.FirstOrDefault(kv => string.Equals(kv.Key, lang.Name, StringComparison.OrdinalIgnoreCase)).Value ?? defaultColor;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            row.Children.Add(new TextBlock { Text = lang.DisplayName, Width = 220, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var color = new ColorButton { Color = ThemeManager.ParseColor(hex, Colors.HotPink) };
            row.Children.Add(color);
            rows.Children.Add(row);
            buttons.Add((lang.Name, color));
        }
        if (others.Count == 0)
            rows.Children.Add(DialogWindow.Hint("Only your main language is installed. Add another one in Windows Settings → Time & language → Language & region.", new Thickness(0, 0, 0, 6), 340));

        var fallback = new ColorButton { Color = ThemeManager.ParseColor(defaultColor, Colors.HotPink) };
        var fallbackRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        fallbackRow.Children.Add(new TextBlock { Text = "Languages added later", Width = 220, VerticalAlignment = VerticalAlignment.Center });
        fallbackRow.Children.Add(fallback);

        var ok = new Button { Content = "OK", IsDefault = true, Style = (Style)Application.Current.FindResource("Primary"), Margin = new Thickness(8, 0, 0, 0), MinWidth = 80 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        bar.Children.Add(cancel);
        bar.Children.Add(ok);

        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "Language colors", FontWeight = FontWeights.SemiBold, FontSize = 15 });
        panel.Children.Add(DialogWindow.Hint("While you type in one of these languages, the keys that switch language light up in its color.", new Thickness(0, 4, 0, 12), 340));
        panel.Children.Add(rows);
        panel.Children.Add(fallbackRow);
        panel.Children.Add(bar);

        var w = DialogWindow.Create(owner, panel);
        ok.Click += (_, _) => w.DialogResult = true;
        if (w.ShowDialog() != true) return null;
        // Keep colors of languages that aren't installed now (they come back if the language does).
        var colors = new Dictionary<string, string>(current, StringComparer.OrdinalIgnoreCase);
        foreach (var (culture, color) in buttons) colors[culture] = Hex(color.Color);
        return new Result(colors, Hex(fallback.Color));
    }
}
