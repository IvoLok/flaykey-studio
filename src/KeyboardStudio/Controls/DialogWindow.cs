using System.Windows;
using System.Windows.Media;
using KeyboardStudio.Services;

namespace KeyboardStudio.Controls;

internal static class DialogWindow
{
    /// <summary>A small window in the app's theme around <paramref name="content"/>.</summary>
    public static Window Create(Window? owner, UIElement content, bool resizable = false)
    {
        var w = new Window
        {
            Title = "Keyboard Studio", Content = content, Owner = owner, SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = resizable ? ResizeMode.CanResize : ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        w.SetResourceReference(Window.BackgroundProperty, "Bg1");
        w.SetResourceReference(Window.ForegroundProperty, "Fg0");
        w.FontFamily = (FontFamily)Application.Current.FindResource("UiFont");
        w.SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(w, App.Settings.Theme != "Light");
        return w;
    }

    public static System.Windows.Controls.TextBlock Hint(string text, Thickness margin, double maxWidth = 420)
    {
        var t = new System.Windows.Controls.TextBlock { Text = text, Margin = margin, MaxWidth = maxWidth, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Left };
        t.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "Fg1");
        return t;
    }
}
