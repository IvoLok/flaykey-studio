using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace KeyboardStudio.Pages;

/// <summary>
/// Everything about how the keyboard looks, in one place: Live effects (drawn by the app, nothing written), Per-key
/// colors, and the keyboard's Built-in effects (they work without the app). The Live effects tab borrows the one
/// Live lighting page, which the Flares page also shows (see <see cref="LivePage.ShowSection"/>).
/// </summary>
public sealed class LightingHubPage : UserControl
{
    public enum Tab { Live, PerKey, BuiltIn }

    /// <summary>The tab last open, kept while the app runs (also across keyboard switches).</summary>
    private static Tab _last = Tab.Live;

    private readonly Func<LivePage> _live;
    private readonly bool _hasLive;
    private readonly ContentControl _host = new() { Focusable = false };
    private readonly Dictionary<Tab, RadioButton> _tabs = new();
    private PerKeyPage? _perKey;
    private LightingPage? _builtIn;
    private Tab _tab;

    public LightingHubPage(Func<LivePage> live, bool hasLive)
    {
        _live = live;
        _hasLive = hasLive;
        var title = new TextBlock { Text = "Lighting" };
        title.SetResourceReference(StyleProperty, "H1");
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 14, 0, 6) };
        foreach (var (tab, name, id) in new[] { (Tab.Live, "Live effects", "lighting-tab-live"), (Tab.PerKey, "Per-key colors", "lighting-tab-perkey"), (Tab.BuiltIn, "Built-in effects", "lighting-tab-builtin") })
        {
            if (tab == Tab.Live && !hasLive) continue;
            var rb = new RadioButton { Content = name, GroupName = "lighting-tab", Tag = tab };
            rb.SetResourceReference(StyleProperty, "Tab");
            AutomationProperties.SetAutomationId(rb, id);
            AutomationProperties.SetName(rb, name);
            rb.Checked += (_, _) => Open((Tab)rb.Tag);
            _tabs[tab] = rb;
            bar.Children.Add(rb);
        }

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());
        Grid.SetRow(bar, 1);
        Grid.SetRow(_host, 2);
        grid.Children.Add(title);
        grid.Children.Add(bar);
        grid.Children.Add(_host);
        Content = grid;

        // The Live page may have been shown on the Flares page meanwhile: take it back when this page shows again.
        Loaded += (_, _) => Open(_tab);
        ShowTab(_last == Tab.Live && !hasLive ? Tab.PerKey : _last);
    }

    /// <summary>Opens a tab (also from other pages and the old page names: "perkey", "live", "effects").</summary>
    public void ShowTab(Tab tab)
    {
        if (tab == Tab.Live && !_hasLive) tab = Tab.PerKey;
        if (_tabs[tab].IsChecked == true) Open(tab);
        else _tabs[tab].IsChecked = true;
    }

    private void Open(Tab tab)
    {
        _tab = _last = tab;
        UIElement page;
        switch (tab)
        {
            case Tab.Live:
                var live = _live();
                live.ShowSection(LivePage.Section.Effects);
                page = live;
                break;
            case Tab.PerKey:
                if (_perKey is null) { _perKey = new PerKeyPage(); _perKey.HideTitle(); }
                page = _perKey;
                break;
            default:
                if (_builtIn is null) { _builtIn = new LightingPage(); _builtIn.HideTitle(); }
                page = _builtIn;
                break;
        }
        if (ReferenceEquals(_host.Content, page)) return;
        Detach(page);
        _host.Content = page;
    }

    /// <summary>Takes a page out of the place it was shown before (a page can only be in one place).</summary>
    internal static void Detach(UIElement page)
    {
        if (page is FrameworkElement { Parent: ContentControl owner }) owner.Content = null;
    }
}
