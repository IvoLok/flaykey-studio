using System.Windows;
using System.Windows.Controls;
using KeyboardStudio.Services.Live;

namespace KeyboardStudio.Controls;

/// <summary>
/// The shortcuts the shortcut helper can light up, each with a box to choose whether it does. It isn't modal and takes
/// nothing from the keyboard, so it can stay open while you use the shortcuts.
/// </summary>
public static class ShortcutLegendWindow
{
    private static Window? _open;

    /// <param name="hidden">Ids (<see cref="Shortcuts.Id"/>) of the shortcuts that don't light up now.</param>
    /// <param name="setShown">Called when a box changes: the shortcut's id and whether it lights up.</param>
    public static void Show(Window? owner, IReadOnlyCollection<string> hidden, Action<string, bool> setShown)
    {
        if (_open is not null)
        {
            _open.Activate();
            return;
        }
        var columns = new WrapPanel { Orientation = Orientation.Horizontal, MaxWidth = 960 };
        foreach (var (group, shortcuts) in Shortcuts.Groups)
        {
            var col = new StackPanel { Margin = new Thickness(0, 0, 28, 18), MinWidth = 280 };
            col.Children.Add(new TextBlock { Text = Shortcuts.Title(group), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
            foreach (var s in shortcuts)
            {
                string id = Shortcuts.Id(group, s);
                var key = new Border { Padding = new Thickness(6, 1, 6, 1), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), MinWidth = 24, Margin = new Thickness(0, 0, 10, 0), Child = new TextBlock { Text = s.Key, HorizontalAlignment = HorizontalAlignment.Center } };
                key.SetResourceReference(Border.BorderBrushProperty, "Line");
                key.SetResourceReference(Border.BackgroundProperty, "Bg2");
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(key);
                row.Children.Add(new TextBlock { Text = s.Action, VerticalAlignment = VerticalAlignment.Center });
                var box = new CheckBox { Content = row, IsChecked = !hidden.Contains(id), Margin = new Thickness(0, 2, 0, 2) };
                System.Windows.Automation.AutomationProperties.SetAutomationId(box, $"shortcut-{id}");
                box.Click += (_, _) => setShown(id, box.IsChecked == true);
                col.Children.Add(box);
            }
            columns.Children.Add(col);
        }

        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "Shortcuts", FontWeight = FontWeights.SemiBold, FontSize = 15 });
        panel.Children.Add(DialogWindow.Hint("Hold Ctrl, Win or Alt (add Shift for more) for half a second and the ticked keys light up. A quick shortcut doesn't light anything. Ctrl+Alt is left alone: it types accented letters on many layouts. Changes apply right away.",
            new Thickness(0, 4, 0, 14), 800));
        panel.Children.Add(columns);
        var close = new Button { Content = "Close", IsCancel = true, MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right };
        panel.Children.Add(close);

        var w = DialogWindow.Create(owner, new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, resizable: true);
        w.MaxHeight = SystemParameters.WorkArea.Height - 40;
        close.Click += (_, _) => w.Close();
        w.Closed += (_, _) => _open = null;
        _open = w;
        w.Show();
    }
}
