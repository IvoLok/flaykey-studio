using System.Windows;
using System.Windows.Controls;
using KeyboardStudio.Services.Live;

namespace KeyboardStudio.Controls;

/// <summary>
/// The list of shortcuts the shortcut helper lights up. Only for reading: it doesn't take the keyboard or change what
/// the keys do, and it can stay open (it isn't modal) while you use the shortcuts.
/// </summary>
public static class ShortcutLegendWindow
{
    private static Window? _open;

    public static void Show(Window? owner)
    {
        if (_open is not null)
        {
            _open.Activate();
            return;
        }
        var columns = new WrapPanel { Orientation = Orientation.Horizontal, MaxWidth = 900 };
        foreach (var (group, shortcuts) in Shortcuts.Groups)
        {
            var col = new StackPanel { Margin = new Thickness(0, 0, 28, 18), MinWidth = 250 };
            col.Children.Add(new TextBlock { Text = Shortcuts.Title(group), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            foreach (var s in shortcuts)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var key = new Border { Padding = new Thickness(6, 1, 6, 1), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 8, 2), Child = new TextBlock { Text = s.Key } };
                key.SetResourceReference(Border.BorderBrushProperty, "Line");
                key.SetResourceReference(Border.BackgroundProperty, "Bg2");
                var action = new TextBlock { Text = s.Action, VerticalAlignment = VerticalAlignment.Center };
                action.SetResourceReference(TextBlock.ForegroundProperty, "Fg1");
                Grid.SetRow(key, grid.RowDefinitions.Count - 1);
                Grid.SetRow(action, grid.RowDefinitions.Count - 1);
                Grid.SetColumn(action, 1);
                grid.Children.Add(key);
                grid.Children.Add(action);
            }
            col.Children.Add(grid);
            columns.Children.Add(col);
        }

        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "Shortcuts", FontWeight = FontWeights.SemiBold, FontSize = 15 });
        panel.Children.Add(DialogWindow.Hint("Hold Ctrl, Win or Alt (add Shift for more) for half a second and these keys light up green on the keyboard. A quick shortcut doesn't light anything. Ctrl+Alt is left alone: it types accented letters on many layouts.",
            new Thickness(0, 4, 0, 14), 760));
        panel.Children.Add(columns);
        var close = new Button { Content = "Close", IsCancel = true, MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right };
        panel.Children.Add(close);

        var w = DialogWindow.Create(owner, new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, resizable: true);
        w.ShowActivated = true;
        w.MaxHeight = SystemParameters.WorkArea.Height - 40;
        close.Click += (_, _) => w.Close();
        w.Closed += (_, _) => _open = null;
        _open = w;
        w.Show();
    }
}
