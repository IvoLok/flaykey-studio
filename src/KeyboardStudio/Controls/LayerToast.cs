using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace KeyboardStudio.Controls;

/// <summary>
/// A small "Layer 2 · Gaming" popup near the bottom of the screen for a second when the layer changes. It never takes
/// focus and clicks go through it, so it can't get in the way of a game or of typing.
/// </summary>
public sealed class LayerToast : Window
{
    private static LayerToast? _current;
    private readonly TextBlock _text = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
    private readonly DispatcherTimer _hide = new() { Interval = TimeSpan.FromMilliseconds(1300) };

    private LayerToast()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        var label = new TextBlock { Text = "LAYER", FontSize = 10, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(label);
        row.Children.Add(_text);
        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x20, 0x20, 0x26)),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(18, 10, 18, 10),
            Child = row,
        };
        _hide.Tick += (_, _) => { _hide.Stop(); Hide(); };
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            SetWindowLong(h, GWL_EXSTYLE, GetWindowLong(h, GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW);
        };
    }

    public static void Show(string text) => Show(text, 1.3);

    public static void Show(string text, double seconds)
    {
        _current ??= new LayerToast();
        var t = _current;
        t._text.Text = text;
        t.Opacity = 1;
        if (!t.IsVisible) t.Show();
        t.UpdateLayout();
        var area = SystemParameters.WorkArea;
        t.Left = area.Left + (area.Width - t.ActualWidth) / 2;
        t.Top = area.Bottom - t.ActualHeight - 60;
        t._hide.Stop();
        t._hide.Interval = TimeSpan.FromSeconds(seconds);
        t._hide.Start();
    }

    private const int GWL_EXSTYLE = -20, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int index, int value);
}
