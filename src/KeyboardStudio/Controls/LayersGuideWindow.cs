using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace KeyboardStudio.Controls;

/// <summary>"How layers work": a short picture guide in its own window, so it isn't in the way on the Layers page.</summary>
public static class LayersGuideWindow
{
    private static Window? _open;

    public static Border Cap(string text, bool accent = false)
    {
        var t = new TextBlock { Text = text, Style = (Style)Application.Current.FindResource("KbdText"), FontWeight = FontWeights.SemiBold };
        var b = new Border { Style = (Style)Application.Current.FindResource("Kbd"), Child = t, Margin = new Thickness(0, 2, 6, 2), MinWidth = 30 };
        if (accent)
        {
            b.SetResourceReference(Border.BorderBrushProperty, "Accent");
            t.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        }
        return b;
    }

    private static TextBlock Word(string text) =>
        new() { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 8, 0), Foreground = (Brush)Application.Current.FindResource("Fg1") };

    private static UIElement Step(int n, string title, string text, params object[] picture)
    {
        var num = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 12, 0) };
        num.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
        var numText = new TextBlock { Text = n.ToString(), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold };
        numText.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        num.Child = numText;

        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = title, Style = (Style)Application.Current.FindResource("RowTitle"), FontWeight = FontWeights.SemiBold });
        if (picture.Length > 0)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 4) };
            foreach (var p in picture) row.Children.Add(p as UIElement ?? Word(p.ToString()!));
            body.Children.Add(row);
        }
        body.Children.Add(new TextBlock { Text = text, Style = (Style)Application.Current.FindResource("RowHint"), TextWrapping = TextWrapping.Wrap });

        var dock = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        DockPanel.SetDock(num, Dock.Left);
        dock.Children.Add(num);
        dock.Children.Add(body);
        return dock;
    }

    public static void Show(Window? owner)
    {
        if (_open is not null)
        {
            _open.Activate();
            return;
        }
        var steps = new StackPanel { MaxWidth = 620 };
        int n = 1;
        steps.Children.Add(Step(n++, "A layer is a second job for your keys",
            "While you hold a key you picked, the other keys do something else. Let go and they're back to normal. It's like Fn, but you choose the key and the jobs.",
            Cap("~", true), "held  +", Cap("J"), "=", Cap("↓", true), "      let go:", Cap("J"), "=", Cap("j")));
        steps.Children.Add(Step(n++, "Pick the key you hold",
            "Click a layer tab (1–5), then '+ Add a key to hold' and press the key. Pick a key you rarely type with; you can add several keys, one per layer.",
            Cap("~"), Cap("Caps Lock"), Cap("Menu"), Cap("Right Alt")));
        steps.Children.Add(Step(n++, "Give keys a job on that layer",
            "Click a key on the picture and choose what it does there: another key, a shortcut like Ctrl+C, a mouse button or a media key. Keys you leave alone work as usual. Or start from one of the examples.",
            Cap("I"), "→", Cap("↑", true), Cap("J"), "→", Cap("←", true), Cap("K"), "→", Cap("↓", true), Cap("L"), "→", Cap("→", true)));
        steps.Children.Add(Step(n++, "Turn it on and try it",
            "Switch on 'Use layers' at the top of the page. Hold your key and press the others. Tapping the hold key on its own still types it (when you let go of it)."));
        steps.Children.Add(Step(n++, "Extras, if you want them (More options)",
            "Stay-on key: tap it, then 1–5, and the layer stays on without holding anything; tap it twice to go back. Fn + 1–5 does the same with Fn, after a one-time setup on the keyboard. And on the Normal tab any key can do one thing when tapped and another when held.",
            Cap("Menu"), "then", Cap("2"), "= Layer 2 stays on", "     ", Cap("Caps Lock"), "tap =", Cap("Esc", true), " hold =", Cap("Ctrl", true)));
        steps.Children.Add(Step(n, "Why not Fn on its own?",
            "The keyboard keeps Fn to itself and never tells Windows it's pressed, so the app can't see it. Holding Fn gives the keyboard's own Fn layer (Remap keys → While Fn is held).",
            Cap("Fn"), "held = the keyboard's own layer"));

        var panel = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        panel.Children.Add(new TextBlock { Text = "How layers work", FontWeight = FontWeights.SemiBold, FontSize = 16, Margin = new Thickness(0, 0, 0, 16) });
        panel.Children.Add(steps);
        var close = new Button { Content = "Got it", IsCancel = true, IsDefault = true, MinWidth = 90, HorizontalAlignment = HorizontalAlignment.Right, Style = (Style)Application.Current.FindResource("Primary") };
        panel.Children.Add(close);

        var w = DialogWindow.Create(owner, new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, resizable: true);
        w.Title = "How layers work";
        w.MaxHeight = SystemParameters.WorkArea.Height - 40;
        close.Click += (_, _) => w.Close();
        w.Closed += (_, _) => _open = null;
        _open = w;
        w.Show();
    }
}
