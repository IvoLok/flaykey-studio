using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using KeyboardStudio.Controls;
using KeyboardStudio.Services.Layers;
using Sonix.Keyboard;
using Sonix.Keyboard.Layout;

namespace KeyboardStudio.Pages;

/// <summary>
/// Software layers, one tab per layer: (1) how you get to it (the keys you hold) and
/// (2) what keys do there. Timing is under More options; the guide is its own window.
/// </summary>
public partial class LayersPage : UserControl
{
    private enum TapKind { Normal, Nothing, Key, Mouse, Media, Macro, Layer, Flare, Action }
    private enum HoldKind { None, Ctrl, Shift, Alt, Win, Key, Layer }

    private static readonly (string Label, TapKind Kind)[] TapKinds =
    [
        ("Its normal job", TapKind.Normal), ("Nothing (disabled)", TapKind.Nothing), ("Another key or shortcut", TapKind.Key),
        ("Mouse button or wheel", TapKind.Mouse), ("Media key", TapKind.Media), ("Play a macro", TapKind.Macro), ("Switch to a layer", TapKind.Layer), ("Turn a flare on/off", TapKind.Flare), ("An app or PC action (sound, lights, sleep…)", TapKind.Action),
    ];

    private static readonly (string Label, HoldKind Kind)[] HoldKinds =
    [
        ("Nothing extra", HoldKind.None), ("Ctrl", HoldKind.Ctrl), ("Shift", HoldKind.Shift), ("Alt", HoldKind.Alt),
        ("Win", HoldKind.Win), ("Another key…", HoldKind.Key), ("A layer, while held", HoldKind.Layer),
    ];

    private static KeyAction K(byte code) => new() { Kind = KeyActionKind.Key, Code = code };
    private static KeyAction Media(ushort usage) => new() { Kind = KeyActionKind.Media, Usage = usage };

    /// <summary>Ready-made layers for an empty tab, by HID usage of the physical key.</summary>
    private static readonly (string Name, string Hint, (int Key, KeyAction Does)[] Keys)[] Examples =
    [
        ("Arrows on I J K L", "I J K L = arrows, U/O = Home/End, Y/H = Page up/down",
            [(0x0C, K(0x52)), (0x0D, K(0x50)), (0x0E, K(0x51)), (0x0F, K(0x4F)), (0x18, K(0x4A)), (0x12, K(0x4D)), (0x1C, K(0x4B)), (0x0B, K(0x4E))]),
        ("Number pad", "7 8 9 / U I O / J K L / M = number pad 7–9, 4–6, 1–3, 0",
            [(0x24, K(0x5F)), (0x25, K(0x60)), (0x26, K(0x61)), (0x18, K(0x5C)), (0x0C, K(0x5D)), (0x12, K(0x5E)),
             (0x0D, K(0x59)), (0x0E, K(0x5A)), (0x0F, K(0x5B)), (0x10, K(0x62)), (0x36, K(0x63))]),
        ("Media keys", "W/S = volume, A/D = previous/next track, Space = play/pause, Q = mute",
            [(0x1A, Media(0xE9)), (0x16, Media(0xEA)), (0x04, Media(0xB6)), (0x07, Media(0xB5)), (0x2C, Media(0xCD)), (0x14, Media(0xE2))]),
    ];

    private int _layer = 1;
    private LayoutKey? _key;
    private bool _loading;
    private bool _capturing;
    private bool _picking;
    private byte _pendingModifier;
    private Button? _captureButton;
    private Button? _pickButton;

    private static LayerSettings S => App.Settings.Layers;

    public LayersPage()
    {
        InitializeComponent();
        _loading = true;
        S.Normalize();

        EnabledBox.IsChecked = S.Enabled;
        HoldSlider.Value = S.HoldMs;
        AntiCheatBox.IsChecked = S.PauseForAntiCheat;
        PopupBox.IsChecked = S.ShowPopup;
        BuildLayerTabs();
        _loading = false;

        Board.KeyClicked += Select;
        SoftLayers.Changed += OnLayersChanged;
        Unloaded += (_, _) => SoftLayers.Changed -= OnLayersChanged;
        IsVisibleChanged += (_, _) => { if (IsVisible) { UpdateStatus(); UpdateFn(); } };
        UpdateStatus();
        UpdateFn();
        ShowLayer();
    }

    private void OnLayersChanged()
    {
        UpdateStatus();
        BuildLayerTabs();
    }

    /// <summary>Saves and hands the settings to the running layers, then shows them again.</summary>
    private void Changed()
    {
        SoftLayers.Apply();
        UpdateStatus();
        UpdateFn();
        BuildLayerTabs();
        BuildReach();
        BuildExamples();
        RefreshBoard();
    }

    private void Guide_Click(object sender, RoutedEventArgs e) => LayersGuideWindow.Show(Window.GetWindow(this));

    private string KeyLabel(int code) =>
        Board.Layout.Keys.FirstOrDefault(k => k.Code == code)?.Name ?? LayerSettings.KeyName(code);

    // ------------------------------------------------------------ status and options

    private void UpdateStatus()
    {
        string state = !S.Enabled ? "Off. Set up your layers below, then switch this on to use them." : SoftLayers.Status;
        if (SoftLayers.Running) state += $" · now: {(SoftLayers.ActiveLayer == 0 ? "Normal" : $"{SoftLayers.ActiveLayer} · {S.LayerName(SoftLayers.ActiveLayer)}")}";
        StatusText.Text = state;
        GoButton.IsEnabled = SoftLayers.Running;
    }

    private void Enabled_Click(object sender, RoutedEventArgs e)
    {
        S.Enabled = EnabledBox.IsChecked == true;
        Changed();
    }

    private void Hold_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        S.HoldMs = (int)HoldSlider.Value;
        SoftLayers.Apply();
    }

    private void Option_Click(object sender, RoutedEventArgs e)
    {
        S.PauseForAntiCheat = AntiCheatBox.IsChecked == true;
        S.ShowPopup = PopupBox.IsChecked == true;
        Changed();
    }

    // ------------------------------------------------------------ layer tabs

    private void BuildLayerTabs()
    {
        bool was = _loading;
        _loading = true;
        LayerTabs.Children.Clear();
        for (int i = 0; i <= LayerSettings.Count; i++)
        {
            int layer = i;
            int count = S.Layers[i].Keys.Count(kv => i != 0 || kv.Value.HoldLayer is null || kv.Value.Tap is not null);
            string on = SoftLayers.Running && SoftLayers.ActiveLayer == i ? " ●" : "";
            var rb = new RadioButton
            {
                Content = (i == 0 ? "Normal" : $"{i} · {S.LayerName(i)}") + (count > 0 ? $" ({count})" : "") + on,
                GroupName = "soft-layer", Style = (Style)FindResource("Tab"), IsChecked = i == _layer,
            };
            System.Windows.Automation.AutomationProperties.SetAutomationId(rb, $"layer-tab-{i}");
            rb.Checked += (_, _) => { if (_loading) return; _layer = layer; ShowLayer(); };
            LayerTabs.Children.Add(rb);
        }
        _loading = was;
    }

    private void ShowLayer()
    {
        StopCapture();
        StopPicking();
        ReachNote.Visibility = Visibility.Collapsed;
        bool was = _loading;
        _loading = true;
        NameBox.Text = _layer == 0 ? "Normal" : S.Layers[_layer].Name;
        _loading = was;
        NameLabel.Visibility = NameBox.Visibility = _layer == 0 ? Visibility.Collapsed : Visibility.Visible;
        GoButton.Content = _layer == 0 ? "Back to normal now" : "Switch to it now";
        BuildReach();
        BuildKnob();
        BuildExamples();
        RefreshBoard();
        if (_key is not null) Select(_key);
    }

    private void Name_Changed(object sender, TextChangedEventArgs e)
    {
        if (_loading || _layer == 0) return;
        S.Layers[_layer].Name = NameBox.Text;
        SoftLayers.Apply();
        BuildLayerTabs();
        BuildReach();
        RefreshBoard();
    }

    private void Go_Click(object sender, RoutedEventArgs e) => SoftLayers.Lock(_layer);

    private void ClearLayer_Click(object sender, RoutedEventArgs e)
    {
        var keys = S.Layers[_layer].Keys;
        if (keys.Count == 0) return;
        if (MessageBox.Show(Window.GetWindow(this), $"Clear all {keys.Count} key{(keys.Count == 1 ? "" : "s")} on {(_layer == 0 ? "the normal layer" : S.LayerName(_layer))}?" +
                (_layer == 0 && keys.Values.Any(k => k.HoldLayer is not null) ? "\n\nThis also removes the keys you hold to get to your layers." : ""),
                "Layers", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        keys.Clear();
        Changed();
        if (_key is not null) Select(_key);
    }

}
