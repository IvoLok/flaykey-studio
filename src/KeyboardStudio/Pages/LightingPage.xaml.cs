using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Sonix.Keyboard;
using KeyboardStudio.Controls;
using KeyboardStudio.Services;

namespace KeyboardStudio.Pages;

public partial class LightingPage : UserControl
{
    // Each apply is a write to the keyboard's memory: wait until the control is left alone, not after every small step of a drag.
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(800) };
    private LightSettings _light;
    private bool _loading;

    public LightingPage()
    {
        InitializeComponent();
        _light = App.Device.Light;

        foreach (var mode in _modes)
        {
            var rb = new RadioButton { Content = mode.Name, Tag = mode, GroupName = "mode", Style = (Style)FindResource("Tile") };
            rb.Checked += Mode_Checked;
            ModePanel.Children.Add(rb);
        }
        BuildFirmwareCombos();
        Picker.ColorChanged += _ => Setting_Changed(this, new RoutedEventArgs());
        _debounce.Tick += async (_, _) => { _debounce.Stop(); await ApplyAsync(); };

        LiveBox.IsChecked = App.Device.LiveApply;
        RestoreBox.IsChecked = App.Device.RestoreLightingOnConnect;
        LoadUi(_light);
        RefreshPresets();
        // Another lighting profile (switched or undone here or elsewhere): show its effect.
        ProfileBox.Reloaded += () => LoadUi(App.Device.Light);
        IsVisibleChanged += (_, _) => { if (IsVisible) LoadUi(App.Device.Light); };
        // Steady flares drawn over the keyboard hide the effect: say so while it happens.
        _coverCheck.Tick += (_, _) => UpdateCovered();
        Loaded += (_, _) => { _engine = App.ActiveDevice.Live; if (_engine is not null) _engine.Frame += OnFrame; _coverCheck.Start(); UpdateCovered(); };
        Unloaded += (_, _) => { if (_engine is not null) _engine.Frame -= OnFrame; _engine = null; _coverCheck.Stop(); };
    }

    /// <summary>Effects with this keyboard's names (pages are rebuilt when another keyboard is picked).</summary>
    private readonly IReadOnlyList<LightMode> _modes = LightMode.For(App.Model);

    private LightMode CurrentMode => _modes.FirstOrDefault(m => m.Id == _light.Mode) ?? _modes[0];

    /// <summary>The keyboard's own Fn combos for lights that have no software command (from its manual / the stock driver).</summary>
    private void BuildFirmwareCombos()
    {
        FirmwareIntro.Text = App.Model.FirmwareLightsIntro;
        for (int i = 0; i < App.Model.FirmwareCombos.Count; i++)
        {
            var (keys, action) = App.Model.FirmwareCombos[i];
            FirmwareGrid.RowDefinitions.Add(new RowDefinition());
            var kbd = new Border { Style = (Style)FindResource("Kbd"), Child = new TextBlock { Text = keys, Style = (Style)FindResource("KbdText") } };
            Grid.SetRow(kbd, i);
            FirmwareGrid.Children.Add(kbd);
            var text = new TextBlock { Text = action, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(text, i);
            Grid.SetColumn(text, 1);
            FirmwareGrid.Children.Add(text);
        }
    }

    private void LoadUi(LightSettings s)
    {
        _loading = true;
        _light = s;
        foreach (RadioButton rb in ModePanel.Children)
            rb.IsChecked = ((LightMode)rb.Tag).Id == s.Mode;
        BrightnessSlider.Value = s.Brightness;
        SpeedSlider.Value = s.Speed;
        RainbowBox.IsChecked = s.Rainbow;
        Picker.Color = Color.FromRgb(s.R, s.G, s.B);
        BuildDirections();
        UpdateEnabled();
        _loading = false;
    }

    private void BuildDirections()
    {
        DirectionPanel.Children.Clear();
        var caps = CurrentMode.Caps;
        int count = caps.HasFlag(LightCaps.Direction4) ? 4 : caps.HasFlag(LightCaps.Direction2) ? 2 : 0;
        for (int i = 0; i < count; i++)
        {
            var rb = new RadioButton
            {
                Content = $"Way {i + 1}", Tag = i, GroupName = "dir", Style = (Style)FindResource("Segment"),
                IsChecked = _light.Direction == i, ToolTip = $"Direction value {i}; the exact sweep depends on the effect",
            };
            rb.Checked += (_, e) => Setting_Changed(rb, e);
            DirectionPanel.Children.Add(rb);
        }
        DirectionRow.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateEnabled()
    {
        var caps = CurrentMode.Caps;
        BrightnessSlider.IsEnabled = caps.HasFlag(LightCaps.Brightness);
        SpeedSlider.IsEnabled = caps.HasFlag(LightCaps.Speed);
        RainbowBox.Visibility = caps.HasFlag(LightCaps.Rainbow) ? Visibility.Visible : Visibility.Collapsed;
        bool colorUsed = caps.HasFlag(LightCaps.Color) && RainbowBox.IsChecked != true;
        Picker.IsEnabled = colorUsed;
        Picker.Opacity = colorUsed ? 1 : 0.4;
        ColorNote.Text = _light.Mode == 0 ? "Backlight is off."
            : !caps.HasFlag(LightCaps.Color) ? $"{CurrentMode.Name} picks its own colors."
            : RainbowBox.IsChecked == true ? "Rainbow mode ignores the color." : "";
    }

    private void Mode_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: LightMode mode }) return;
        _light = _light with { Mode = mode.Id, Direction = 0 };
        _loading = true;
        BuildDirections();
        _loading = false;
        UpdateEnabled();
        Changed();
    }

    private void Setting_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var before = _light;
        var c = Picker.Color;
        int dir = DirectionPanel.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true)?.Tag as int? ?? 0;
        _light = _light with
        {
            Brightness = (int)BrightnessSlider.Value,
            Speed = (int)SpeedSlider.Value,
            Rainbow = RainbowBox.IsChecked == true,
            R = c.R, G = c.G, B = c.B,
            Direction = dir,
        };
        // Events that change nothing (a control settling after the page reloads) are no edit: they must not switch
        // a per-key profile to an effect.
        if (_light == before) return;
        UpdateEnabled();
        Changed();
    }

    private void Changed()
    {
        App.Device.Light = _light;
        App.Device.ActiveLighting = LightingKind.Effect;
        if (LiveBox.IsChecked == true)
        {
            _debounce.Stop();
            _debounce.Start();
        }
        ProfileBox.Refresh();
    }

    private async Task ApplyAsync()
    {
        ApplyStatus.Text = "Applying...";
        App.Device.Light = _light;
        App.Device.ActiveLighting = LightingKind.Effect;
        bool ok = await App.Keyboard.SetLightingAsync(_light);
        ApplyStatus.Text = ok ? $"{CurrentMode.Name} applied." : App.Keyboard.Status;
        App.Device.Save();
        ProfileBox.Refresh();
    }


    private void Live_Click(object sender, RoutedEventArgs e)
    {
        App.Device.LiveApply = LiveBox.IsChecked == true;
        App.Device.Save();
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        App.Device.RestoreLightingOnConnect = RestoreBox.IsChecked == true;
        App.Device.Save();
    }

    // ------------------------------------------------------------------ presets

    private void RefreshPresets()
    {
        PresetPanel.Children.Clear();
        foreach (var p in App.Device.LightPresets)
        {
            var dot = new Border
            {
                Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 8, 0),
                Background = new SolidColorBrush(Color.FromRgb(p.Light.R, p.Light.G, p.Light.B)),
            };
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(dot);
            content.Children.Add(new TextBlock { Text = p.Name });
            var btn = new Button { Content = content, Margin = new Thickness(0, 0, 8, 8), ToolTip = "Click to apply, right-click to delete" };
            var preset = p;
            btn.Click += async (_, _) => { LoadUi(preset.Light); App.Device.Light = preset.Light; await ApplyAsync(); };
            var menu = new ContextMenu();
            var del = new MenuItem { Header = "Delete preset" };
            del.Click += (_, _) => { App.Device.LightPresets.Remove(preset); App.Device.Save(); RefreshPresets(); };
            menu.Items.Add(del);
            btn.ContextMenu = menu;
            PresetPanel.Children.Add(btn);
        }
        NoPresets.Visibility = App.Device.LightPresets.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SavePreset_Click(object sender, RoutedEventArgs e)
    {
        var name = Prompt.Ask(Window.GetWindow(this), "Preset name", $"{CurrentMode.Name} #{App.Device.LightPresets.Count + 1}");
        if (string.IsNullOrWhiteSpace(name)) return;
        App.Device.LightPresets.Add(new LightPreset(name.Trim(), _light));
        App.Device.Save();
        RefreshPresets();
    }

    /// <summary>Shown as a tab of the Lighting page, under its title.</summary>
    public void HideTitle() => Title.Visibility = Visibility.Collapsed;
    // ------------------------------------------------------------------ covered by flares

    private readonly DispatcherTimer _coverCheck = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private Services.Live.LiveEngine? _engine;
    private volatile bool _drawn;

    /// <summary>Engine thread: whether the app is drawing over the keyboard right now.</summary>
    private void OnFrame(IReadOnlyDictionary<int, (byte R, byte G, byte B)>? frame, string status) => _drawn = frame is not null;

    private void UpdateCovered()
    {
        var steady = Services.Live.FlareToggles.SteadyOn(App.Device.Live);
        bool covered = _drawn && App.Device.ActiveLighting == LightingKind.Effect && steady.Count > 0;
        CoveredNotice.Visibility = covered ? Visibility.Visible : Visibility.Collapsed;
        if (covered) CoveredText.Text = $"Hidden by Flares: {string.Join(", ", steady.Select(f => f.Name))}.";
    }

    private void CoveredOff_Click(object sender, RoutedEventArgs e)
    {
        Services.Live.FlareToggles.TurnOff(Services.Live.FlareToggles.SteadyOn(App.Device.Live));
        UpdateCovered();
    }
}
