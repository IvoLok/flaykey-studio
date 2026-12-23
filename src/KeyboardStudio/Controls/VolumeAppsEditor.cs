using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using KeyboardStudio.Services;
using KeyboardStudio.Services.Live;

namespace KeyboardStudio.Controls;

/// <summary>
/// The apps with their own volume colors, on the Volume flare: one row each (level, past max, past min) and a list that
/// adds an app at once. Every change is handed to <see cref="Changed"/> right away.
/// </summary>
public sealed class VolumeAppsEditor : StackPanel
{
    private readonly StackPanel _rows = new();
    private readonly ComboBox _add = new() { Width = 220, HorizontalAlignment = HorizontalAlignment.Left };
    private LiveSettings _settings = new();
    private bool _filling;

    /// <summary>The new list, after a color was picked or an app was added or removed.</summary>
    public event Action<Dictionary<string, AppVolumeColors>>? Changed;

    public VolumeAppsEditor()
    {
        AutomationProperties.SetName(_add, "Add an app");
        AutomationProperties.SetAutomationId(_add, "live-volume-add-app");
        Children.Add(_rows);
        Children.Add(_add);
        FillList([]);
        _add.DropDownOpened += (_, _) => FillList(GameFinder.OpenApps().Select(a => AutoSwitcher.NormalizeApp(a.Processes[0])).Concat(AppActions.SoundApps()));
        _add.SelectionChanged += (_, _) =>
        {
            if (_filling || _add.SelectedItem is not ComboBoxItem { Tag: string app }) return;
            var apps = Copy();
            apps[app] = new AppVolumeColors(_settings.VolumeAppColor);
            FillList([]);
            Store(apps);
        };
    }

    /// <summary>Shows the apps in <paramref name="s"/> (again, when the colors shared by all volumes changed).</summary>
    public void Show(LiveSettings s)
    {
        bool same = _rows.Children.Count > 0 && ReferenceEquals(s.VolumeApps, _settings.VolumeApps)
                    && s.VolumeMaxColor == _settings.VolumeMaxColor && s.VolumeMinColor == _settings.VolumeMinColor;
        _settings = s;
        if (!same) Build();
    }

    private Dictionary<string, AppVolumeColors> Copy() => new(_settings.VolumeApps ?? new(), StringComparer.OrdinalIgnoreCase);

    private void Store(Dictionary<string, AppVolumeColors> apps, bool rebuild = true)
    {
        _settings = _settings with { VolumeApps = apps };
        if (rebuild) Build();
        Changed?.Invoke(apps);
    }

    private void FillList(IEnumerable<string> apps)
    {
        _filling = true;
        _add.Items.Clear();
        _add.Items.Add(new ComboBoxItem { Content = "+ Add an app" });
        foreach (var app in apps.Where(a => a.Length > 0 && !(_settings.VolumeApps ?? new()).Keys.Contains(a, StringComparer.OrdinalIgnoreCase))
                     .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
            _add.Items.Add(new ComboBoxItem { Content = app, Tag = app });
        _add.SelectedIndex = 0;
        _filling = false;
    }

    private void Build()
    {
        _rows.Children.Clear();
        var apps = (_settings.VolumeApps ?? new()).Keys.Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (apps.Count == 0) return;
        var header = Line();
        string[] titles = ["Volume", "Max", "Min"];
        for (int i = 0; i < titles.Length; i++)
        {
            var title = new TextBlock { Text = titles[i], FontSize = 12 };
            title.SetResourceReference(TextBlock.ForegroundProperty, "Fg2");
            Put(header, title, i + 1);
        }
        _rows.Children.Add(header);
        foreach (var app in apps) _rows.Children.Add(Row(app));
    }

    private Grid Row(string app)
    {
        var look = _settings.VolumeColorsFor(app);
        var grid = Line();
        Put(grid, new TextBlock { Text = app, ToolTip = app, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 8, 0) }, 0);
        // A flash color that was never picked here stays unset, so it keeps following the one for every volume.
        Put(grid, Swatch(app, "volume", look.Level, (own, hex) => own with { Level = hex }), 1);
        Put(grid, Swatch(app, "max", look.Max, (own, hex) => own with { Max = hex }), 2);
        Put(grid, Swatch(app, "min", look.Min, (own, hex) => own with { Min = hex }), 3);
        var remove = new Button { Content = "Remove", Padding = new Thickness(8, 2, 8, 2) };
        AutomationProperties.SetName(remove, $"Remove {app}");
        remove.Click += (_, _) =>
        {
            var apps = Copy();
            apps.Remove(app);
            Store(apps);
        };
        Put(grid, remove, 4);
        return grid;
    }

    private ColorButton Swatch(string app, string what, string hex, Func<AppVolumeColors, string, AppVolumeColors> set)
    {
        var button = new ColorButton { Color = ThemeManager.ParseColor(hex, Colors.White), ShowHex = false, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(button, $"{app}: {what}");
        button.ColorChanged += (_, _) =>
        {
            var apps = Copy();
            if (!apps.TryGetValue(app, out var own)) return;
            var c = button.Color;
            apps[app] = set(own, $"#{c.R:X2}{c.G:X2}{c.B:X2}");
            Store(apps, rebuild: false); // the picker is still open on this row
        };
        return button;
    }

    private static Grid Line()
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 6), HorizontalAlignment = HorizontalAlignment.Left };
        foreach (double width in new double[] { 130, 56, 56, 56 }) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        return grid;
    }

    private static void Put(Grid grid, UIElement e, int column)
    {
        Grid.SetColumn(e, column);
        grid.Children.Add(e);
    }
}
