using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using KeyboardStudio.Controls;
using KeyboardStudio.Services.Layers;
using Sonix.Keyboard;
using Sonix.Keyboard.Layout;

namespace KeyboardStudio.Pages;

/// <summary>
/// Software layers, one tab per layer: (1) how you get to it (keys you hold, Fn + number or the stay-on key) and
/// (2) what keys do there. Locking a layer and timing are under More options; the guide is its own window.
/// </summary>
public partial class LayersPage : UserControl
{
    private enum TapKind { Normal, Nothing, Key, Mouse, Media, Macro, Layer, Flare }
    private enum HoldKind { None, Ctrl, Shift, Alt, Win, Key, Layer }

    private static readonly (string Label, TapKind Kind)[] TapKinds =
    [
        ("Its normal job", TapKind.Normal), ("Nothing (disabled)", TapKind.Nothing), ("Another key or shortcut", TapKind.Key),
        ("Mouse button or wheel", TapKind.Mouse), ("Media key", TapKind.Media), ("Play a macro", TapKind.Macro), ("Switch to a layer", TapKind.Layer), ("Turn a flare on/off", TapKind.Flare),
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

        foreach (var (label, sw) in new[] { ("Fn + 1–5", LayerSwitch.FnNumbers), ("A stay-on key", LayerSwitch.LayerKey), ("Nothing", LayerSwitch.None) })
        {
            var rb = new RadioButton { Content = label, GroupName = "layer-lock", Style = (Style)FindResource("Segment"), Tag = sw };
            System.Windows.Automation.AutomationProperties.SetName(rb, "Lock a layer with " + label);
            rb.Checked += (_, _) =>
            {
                if (_loading) return;
                S.Switch = (LayerSwitch)rb.Tag;
                ShowSwitchOptions();
                Changed();
            };
            LockPanel.Children.Add(rb);
        }
        EnabledBox.IsChecked = S.Enabled;
        HoldSlider.Value = S.HoldMs;
        AntiCheatBox.IsChecked = S.PauseForAntiCheat;
        PopupBox.IsChecked = S.ShowPopup;
        ShowSwitchOptions();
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

    private void ShowSwitchOptions()
    {
        bool was = _loading;
        _loading = true;
        // One way to lock a layer (settings from before could have both: Fn + 1–5 is shown then, the key keeps working).
        var shown = S.Switch == LayerSwitch.Both ? LayerSwitch.FnNumbers : S.Switch;
        foreach (var rb in LockPanel.Children.OfType<RadioButton>()) rb.IsChecked = (LayerSwitch)rb.Tag == shown;
        FnPanel.Visibility = S.UsesFn ? Visibility.Visible : Visibility.Collapsed;
        KeyPanel.Visibility = shown == LayerSwitch.LayerKey ? Visibility.Visible : Visibility.Collapsed;
        FillLayerKeys();
        LayerKeyBox.SelectedItem = LayerKeyBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == S.LayerKey);
        LayerKeyWarning.Text = LayerSettings.QuietKey(S.LayerKey) ? "" : $"{KeyLabel(S.LayerKey)} no longer does its usual job when pressed alone (Shift + it still does).";
        LayerKeyWarning.Visibility = LayerKeyWarning.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        HoldLayerBox.Items.Clear();
        for (int i = 1; i <= LayerSettings.Count; i++) HoldLayerBox.Items.Add($"{i} · {S.LayerName(i)}");
        HoldLayerBox.SelectedIndex = S.HoldLayer - 1;
        _loading = was;
    }

    private void Enabled_Click(object sender, RoutedEventArgs e)
    {
        S.Enabled = EnabledBox.IsChecked == true;
        Changed();
    }

    private void LayerKey_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || LayerKeyBox.SelectedItem is not ComboBoxItem item) return;
        int code = (int)item.Tag;
        if (code == AnyKey)
        {
            if (AskForKey() is not int pressed)
            {
                ShowSwitchOptions();
                return;
            }
            code = pressed;
        }
        string name = KeyLabel(code);
        if (!LayerSettings.CanBeLayerKey(code))
        {
            MessageBox.Show(Window.GetWindow(this), $"{name} can't be the stay-on key: after tapping it you press 1–5 (or 0 / Esc to go back), and Shift + it gives the key's usual job.",
                "Stay-on key", MessageBoxButton.OK, MessageBoxImage.Information);
            ShowSwitchOptions();
            return;
        }
        // A key that already takes you to a layer when held can't also be the stay-on key.
        if (S.Layers[0].Keys.TryGetValue(code, out var k) && k.HoldLayer is int other)
        {
            MessageBox.Show(Window.GetWindow(this), $"{name} already takes you to {S.LayerName(other)} while held. Remove it there first (layer {other}, step 1).",
                "Stay-on key", MessageBoxButton.OK, MessageBoxImage.Information);
            ShowSwitchOptions();
            return;
        }
        // Keys used a lot lose their job when pressed alone: say so before taking it.
        if (!LayerSettings.QuietKey(code) && MessageBox.Show(Window.GetWindow(this),
                $"{name} is a key you probably use a lot. As the stay-on key, pressing it alone no longer does its usual job (Shift + {name} still does).\n\nUse it anyway?",
                "Stay-on key", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            ShowSwitchOptions();
            return;
        }
        S.LayerKey = code;
        ShowSwitchOptions();
        Changed();
    }

    private const int AnyKey = -2;

    /// <summary>The usual stay-on keys, the current one if it was pressed in, and "Press any key…".</summary>
    private void FillLayerKeys()
    {
        LayerKeyBox.Items.Clear();
        foreach (var (name, code) in LayerSettings.LayerKeys) LayerKeyBox.Items.Add(new ComboBoxItem { Content = name, Tag = code });
        if (LayerSettings.LayerKeys.All(k => k.Code != S.LayerKey)) LayerKeyBox.Items.Add(new ComboBoxItem { Content = KeyLabel(S.LayerKey), Tag = S.LayerKey });
        LayerKeyBox.Items.Add(new ComboBoxItem { Content = "Press any key…", Tag = AnyKey });
    }

    /// <summary>Waits for a key press and returns its code, or null on Esc / closing.</summary>
    private int? AskForKey()
    {
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(new TextBlock { Text = "Press the key to use as the stay-on key", FontWeight = FontWeights.SemiBold, FontSize = 15 });
        panel.Children.Add(DialogWindow.Hint("Esc cancels.", new Thickness(0, 6, 0, 0), 320));
        var window = DialogWindow.Create(Window.GetWindow(this), panel);
        int? result = null;
        bool leftCtrl = false;
        void Take(int code)
        {
            result = code;
            window.DialogResult = true;
        }
        window.PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape)
            {
                window.DialogResult = false;
                return;
            }
            // Right Alt (AltGr) comes with a Left Ctrl first: take Left Ctrl only when it is let go alone.
            if (key == Key.LeftCtrl)
            {
                leftCtrl = true;
                return;
            }
            int code = HidKeys.FromVirtualKey(KeyInterop.VirtualKeyFromKey(key));
            if (code != 0) Take(code);
        };
        window.PreviewKeyUp += (_, e) =>
        {
            e.Handled = true;
            if (leftCtrl && (e.Key == Key.System ? e.SystemKey : e.Key) == Key.LeftCtrl) Take(0xE0);
        };
        window.ShowDialog();
        return result;
    }

    private void HoldLayer_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || HoldLayerBox.SelectedIndex < 0) return;
        S.HoldLayer = HoldLayerBox.SelectedIndex + 1;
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

    // ------------------------------------------------------------ Fn + 1–5 on the keyboard

    /// <summary>Layout key index → F13…F17 for the keys 1…5 of the shown keyboard.</summary>
    private Dictionary<int, KeyAction> FnEntries()
    {
        var d = new Dictionary<int, KeyAction>();
        for (int i = 0; i < LayerSettings.Count; i++)
            if (Board.Layout.Keys.FirstOrDefault(k => k.Code == 0x1E + i) is { } key)
                d[key.Index] = new KeyAction { Kind = KeyActionKind.Key, Code = (byte)(0x68 + i) };
        return d;
    }

    private bool FnReady()
    {
        var fn = App.Device.KeyMapFn;
        return FnEntries().All(kv => fn.TryGetValue(kv.Key, out var a) && a == kv.Value) && App.Device.KeysHash() == App.Device.KeysAppliedHash;
    }

    private void UpdateFn()
    {
        var want = FnEntries();
        var fn = App.Device.KeyMapFn;
        bool saved = want.All(kv => fn.TryGetValue(kv.Key, out var a) && a == kv.Value);
        bool any = want.Any(kv => fn.TryGetValue(kv.Key, out var a) && a == kv.Value);
        bool sent = App.Device.KeysHash() == App.Device.KeysAppliedHash;
        FnStatus.Text = saved && sent ? $"Set up on the {App.Model.ShortName}: Fn + 1–5 send F13–F17."
            : saved ? "Saved here but not on the keyboard yet: press 'Set up Fn + 1–5' again (or Apply on Remap keys)."
            : $"Not set up on the {App.Model.ShortName} yet. One-time step, writes the keyboard's Fn layer (a backup is kept).";
        FnSetupButton.Content = saved && sent ? "Set up again" : "Set up Fn + 1–5";
        FnRemoveButton.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void FnSetup_Click(object sender, RoutedEventArgs e)
    {
        if (!App.Keyboard.IsConnected)
        {
            FnStatus.Text = $"Connect the {App.Model.ShortName} first.";
            return;
        }
        var want = FnEntries();
        var fn = App.Device.KeyMapFn;
        var replaced = want.Where(kv => fn.TryGetValue(kv.Key, out var old) && !old.IsDefault && old != kv.Value)
            .Select(kv => $"Fn + {Board.Layout.ByIndex(kv.Key)?.Name}: {fn[kv.Key].Describe()}").ToList();
        string msg = $"This writes the {App.Model.ShortName}'s key layers so that Fn + 1…5 send F13…F17 (keys no app normally uses). " +
                     "KeyGlow turns those into layers 1–5. Your other remaps are written again as they are.\n\n" +
                     (replaced.Count > 0 ? "It replaces:\n  " + string.Join("\n  ", replaced) + "\n\n" : "") +
                     "The keyboard's settings before the change are kept as a backup (Profiles & backup), and 'Remove' undoes it.\n\nWrite it to the keyboard now?";
        if (MessageBox.Show(Window.GetWindow(this), msg, "Set up Fn + 1–5", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        foreach (var (index, action) in want) fn[index] = action;
        App.Device.Save();
        FnStatus.Text = "Writing…";
        FnSetupButton.IsEnabled = false;
        bool ok = await App.Keyboard.SetKeyMapsAsync(App.Device.KeyMapTop, App.Device.KeyMapFn);
        FnSetupButton.IsEnabled = true;
        UpdateFn();
        BuildReach();
        if (!ok) FnStatus.Text = "Not written: " + App.Keyboard.Status;
    }

    private async void FnRemove_Click(object sender, RoutedEventArgs e)
    {
        var want = FnEntries();
        var fn = App.Device.KeyMapFn;
        foreach (var (index, action) in want)
            if (fn.TryGetValue(index, out var a) && a == action) fn.Remove(index);
        App.Device.Save();
        if (!App.Keyboard.IsConnected)
        {
            UpdateFn();
            FnStatus.Text = "Removed here; it's written to the keyboard when you press Apply on Remap keys with the keyboard connected.";
            return;
        }
        if (MessageBox.Show(Window.GetWindow(this), "Write the key layers without Fn + 1–5 to the keyboard now? (Fn + 1–5 go back to their normal job.)",
                "Remove Fn + 1–5", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
        {
            UpdateFn();
            return;
        }
        FnStatus.Text = "Writing…";
        bool ok = await App.Keyboard.SetKeyMapsAsync(App.Device.KeyMapTop, App.Device.KeyMapFn);
        UpdateFn();
        BuildReach();
        if (!ok) FnStatus.Text = "Not written: " + App.Keyboard.Status;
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
        ShowSwitchOptions();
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

    // ------------------------------------------------------------ step 1: how to get to this layer

    private static Border Chip(UIElement content, Action? remove, string? tip)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(content);
        if (remove is not null)
        {
            var x = new Button { Content = "✕", Style = (Style)Application.Current.FindResource("Ghost"), Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(2, 0, -4, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = "Remove" };
            System.Windows.Automation.AutomationProperties.SetName(x, "Remove");
            x.Click += (_, _) => remove();
            row.Children.Add(x);
        }
        var b = new Border { Child = row, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 8), ToolTip = tip };
        b.SetResourceReference(Border.BackgroundProperty, "Bg2");
        b.SetResourceReference(Border.BorderBrushProperty, "Line");
        return b;
    }

    private static UIElement Words(params object[] parts)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var part in parts)
            p.Children.Add(part as UIElement ?? new TextBlock { Text = part.ToString(), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        return p;
    }

    private void BuildReach()
    {
        ReachKeys.Children.Clear();
        _pickButton = null;
        if (_layer == 0)
        {
            ReachTitle.Text = "Normal: where you are when no other layer is on";
            ReachHint.Text = "Keys you change here change everywhere (unless a layer gives them another job). Good for keys with two jobs, like Caps Lock: tap = Esc, hold = Ctrl. Click a key below to set it up.";
            ReachKeys.Visibility = Visibility.Collapsed;
            return;
        }
        ReachKeys.Visibility = Visibility.Visible;
        string name = S.LayerName(_layer);
        ReachTitle.Text = $"1 · How to get to {name}";
        var cap = LayersGuideWindow.Cap;
        bool holdKey = false;

        foreach (var (code, _) in S.Layers[0].Keys.Where(kv => kv.Value.HoldLayer == _layer).OrderBy(kv => kv.Key).ToList())
        {
            holdKey = true;
            ReachKeys.Children.Add(Chip(Words("Hold", cap(KeyLabel(code), true)), () => RemoveHoldKey(code), $"While you hold {KeyLabel(code)}, keys do their {name} jobs. Tapping it still types it."));
        }
        if (S.UsesLayerKey && S.HoldLayer == _layer)
        {
            holdKey = true;
            ReachKeys.Children.Add(Chip(Words("Hold", cap(KeyLabel(S.LayerKey), true)), null, "Your stay-on key (More options)."));
        }
        if (S.UsesLayerKey)
            ReachKeys.Children.Add(Chip(Words("Tap", cap(KeyLabel(S.LayerKey)), "then", cap(_layer.ToString()), "to stay on it"), null, "The stay-on key (More options). Tap it twice to go back."));
        if (S.UsesFn)
            ReachKeys.Children.Add(Chip(Words(cap("Fn"), "+", cap(_layer.ToString()), FnReady() ? "" : "(set it up under More options)"), null, "Turns the layer on; the same again turns it off."));
        for (int l = 0; l <= LayerSettings.Count; l++)
            foreach (var (code, _) in S.Layers[l].Keys.Where(kv => kv.Value.TapLayer == _layer).ToList())
                ReachKeys.Children.Add(Chip(Words("Press", cap(KeyLabel(code)), l == 0 ? "" : $"on {S.LayerName(l)}"), null, "Set on that key (click it on the picture to change it)."));

        _pickButton = new Button { Content = "+ Add a key to hold", VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 8, 8) };
        if (!holdKey) _pickButton.Style = (Style)FindResource("Primary");
        System.Windows.Automation.AutomationProperties.SetName(_pickButton, "Add a key to hold");
        _pickButton.Click += (_, _) => { if (_picking) StopPicking(); else StartPicking(); };
        ReachKeys.Children.Add(_pickButton);

        ReachHint.Text = holdKey
            ? $"While you hold one of these keys, the keys below do their {name} jobs. Let go and they're back to normal."
            : $"Pick a key to hold (one you rarely type with, like ~, Caps Lock or Menu). While you hold it, the keys below do their {name} jobs.";
    }

    private void Note(string text)
    {
        ReachNote.Text = text;
        ReachNote.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void StartPicking()
    {
        StopCapture();
        _picking = true;
        _pendingModifier = 0;
        Note("");
        if (_pickButton is not null) _pickButton.Content = "Press the key now, or click it on the picture (Esc: cancel)";
        Focus();
        Keyboard.Focus(this);
    }

    private void StopPicking()
    {
        _picking = false;
        if (_pickButton is not null) _pickButton.Content = "+ Add a key to hold";
    }

    private void AddHoldKey(int code)
    {
        StopPicking();
        if (code is 0 or 0xAF)
        {
            Note("The keyboard keeps Fn to itself, so it can't be used here. Pick another key.");
            return;
        }
        string key = KeyLabel(code);
        if (S.UsesLayerKey && code == S.LayerKey)
        {
            Note($"{key} is your stay-on key. Set what holding it gives under More options, or under \"Lock a layer on\" pick Fn + 1–5 or Nothing to use {key} here.");
            return;
        }
        var normal = S.Layers[0].Keys;
        var cur = normal.GetValueOrDefault(code) ?? new SoftKey();
        normal[code] = cur with { Hold = null, HoldLayer = _layer };
        Changed();
        Note(code is >= 0x04 and <= 0x27 or 0x2C
            ? $"Added. Tip: letters, numbers and Space work, but when you type fast {key} can switch the layer by mistake; keys like ~, Caps Lock or Menu are safer."
            : cur.HoldLayer is int was && was != _layer ? $"Added. {key} took you to {S.LayerName(was)} before; it now takes you here."
            : cur.Hold is not null ? $"Added. {key} did {cur.Hold.Describe()} when held before; now it takes you here."
            : $"Added. Now hold {key} and press keys you gave a job below (with 'Use layers' on).");
    }

    private void RemoveHoldKey(int code)
    {
        var normal = S.Layers[0].Keys;
        if (!normal.TryGetValue(code, out var cur)) return;
        var rest = cur with { HoldLayer = null };
        if (rest.Tap is null && rest.TapLayer is null && !rest.IsTapHold) normal.Remove(code);
        else normal[code] = rest;
        Note("");
        Changed();
    }

    // ------------------------------------------------------------ step 2: what keys do

    private void BuildExamples()
    {
        ExamplesPanel.Children.Clear();
        if (_layer == 0 || S.Layers[_layer].Keys.Count > 0)
        {
            ExamplesPanel.Visibility = Visibility.Collapsed;
            return;
        }
        ExamplesPanel.Visibility = Visibility.Visible;
        ExamplesPanel.Children.Add(new TextBlock { Text = "Start from an example:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        foreach (var (name, hint, keys) in Examples)
        {
            var b = new Button { Content = name, ToolTip = hint, Margin = new Thickness(0, 0, 8, 0) };
            b.Click += (_, _) =>
            {
                var layer = S.Layers[_layer].Keys;
                foreach (var (code, does) in keys) layer[code] = new SoftKey { Tap = does };
                if (S.Layers[_layer].Name == $"Layer {_layer}") S.Layers[_layer].Name = name.Split(' ')[0] switch { "Arrows" => "Arrows", "Number" => "Numbers", _ => "Media" };
                ShowLayer();
                Changed();
            };
            ExamplesPanel.Children.Add(b);
        }
    }

    private static string Describe(SoftKey k)
    {
        string tap = Services.Live.FlareToggles.Find(k.TapFlare) is { } flare ? $"⚡ {flare.Name}" : k.TapLayer is int l ? (l == 0 ? "→ Normal" : $"→ L{l}") : k.Tap?.Describe() ?? "";
        string hold = k.HoldLayer is int h ? $"L{h}" : k.Hold?.Describe() ?? "";
        return hold.Length == 0 ? tap : tap.Length == 0 ? $"hold {hold}" : $"{tap} / {hold}";
    }

    private void RefreshBoard()
    {
        Board.ClearDetails();
        var keys = S.Layers[_layer].Keys;
        foreach (var k in Board.Layout.Keys)
        {
            if (S.UsesLayerKey && k.Code == S.LayerKey)
                Board.SetDetail(k.Index, "stay-on", $"{k.Name}: the stay-on key");
            else if (_layer != 0 && S.Layers[0].Keys.TryGetValue(k.Code, out var h) && h.HoldLayer == _layer)
                Board.SetDetail(k.Index, "hold", $"{k.Name}: hold it to get here");
            else if (keys.TryGetValue(k.Code, out var sk))
                Board.SetDetail(k.Index, Describe(sk), $"{k.Name} → {Describe(sk)}");
            else if (_layer != 0 && S.Layers[0].Keys.TryGetValue(k.Code, out var normal) && (normal.Tap is not null || normal.TapLayer is not null || normal.Hold is not null))
                Board.SetDetail(k.Index, null, $"{k.Name}: as on Normal ({Describe(normal)})");
        }
        int count = keys.Count;
        string name = S.LayerName(_layer);
        JobsTitle.Text = _layer == 0 ? "What keys do normally" : $"2 · What keys do on {name}";
        LayerSummary.Text = _layer == 0
            ? "Click a key to give it another job, or a second job when held."
            : count == 0
                ? "Click a key on the picture and choose what it does while this layer is on. Keys you leave alone work as usual."
                : $"{count} key{(count == 1 ? "" : "s")} with a job here. Click a key to change it; keys you leave alone work as usual.";
    }

    // ------------------------------------------------------------ key editor

    private SoftKey? Current => _key is not null && S.Layers[_layer].Keys.TryGetValue(_key.Code, out var k) ? k : null;

    private void Set(SoftKey? key)
    {
        if (_key is null) return;
        var keys = S.Layers[_layer].Keys;
        if (key is null || (key.Tap is null && key.TapLayer is null && !key.IsTapHold)) keys.Remove(_key.Code);
        else keys[_key.Code] = key;
        SoftLayers.Apply();
        BuildLayerTabs();
        BuildReach();
        BuildExamples();
        RefreshBoard();
    }

    private void Select(LayoutKey key)
    {
        if (_picking)
        {
            AddHoldKey(key.Code);
            return;
        }
        StopCapture();
        _key = key;
        Board.Selected = key.Index;
        KeyTitle.Text = (_layer == 0 ? "" : $"{S.LayerName(_layer)}: ") + key.Name;
        Editor.Children.Clear();
        _captureButton = null;
        if (key.Code == 0xAF)
        {
            KeyHint.Text = "The keyboard keeps Fn to itself, so this app can't change it. Use Remap keys → While Fn is held for Fn combinations.";
            return;
        }
        if (S.UsesLayerKey && key.Code == S.LayerKey)
        {
            KeyHint.Text = "This is your stay-on key. Under More options → \"Lock a layer on\", pick Fn + 1–5 or Nothing to give this key a job.";
            return;
        }
        if (_layer != 0 && S.Layers[0].Keys.TryGetValue(key.Code, out var h) && h.HoldLayer == _layer)
        {
            KeyHint.Text = $"You hold this key to get to {S.LayerName(_layer)}, so it has no job of its own here. Remove it in step 1 to free it.";
            return;
        }
        KeyHint.Text = _layer == 0 ? "What this key does all the time (and on layers that don't change it)." : "What this key does while this layer is on.";
        BuildEditor();
    }

    private TextBlock Label(string text) => new() { Text = text, Margin = new Thickness(0, 10, 0, 4), FontWeight = FontWeights.SemiBold };

    private void BuildEditor()
    {
        Editor.Children.Clear();
        _captureButton = null;
        var cur = Current ?? new SoftKey();

        // --- when pressed / tapped
        Editor.Children.Add(Label(cur.IsTapHold ? "When tapped" : "When pressed"));
        var tapBox = new ComboBox { Margin = new Thickness(0, 0, 0, 6) };
        System.Windows.Automation.AutomationProperties.SetName(tapBox, "When pressed");
        foreach (var (label, _) in TapKinds) tapBox.Items.Add(label);
        var tapKind = cur.TapFlare is not null ? TapKind.Flare : cur.TapLayer is not null ? TapKind.Layer : cur.Tap?.Kind switch
        {
            null or KeyActionKind.Default => TapKind.Normal,
            KeyActionKind.Disabled => TapKind.Nothing,
            KeyActionKind.Mouse => TapKind.Mouse,
            KeyActionKind.Media => TapKind.Media,
            KeyActionKind.Macro => TapKind.Macro,
            _ => TapKind.Key,
        };
        tapBox.SelectedIndex = Array.FindIndex(TapKinds, t => t.Kind == tapKind);
        tapBox.SelectionChanged += (_, _) =>
        {
            var kind = TapKinds[tapBox.SelectedIndex].Kind;
            var c = (Current ?? new SoftKey()) with { TapFlare = null };
            Set(kind switch
            {
                TapKind.Flare => c with { Tap = null, TapLayer = null, TapFlare = Services.Live.FlareToggles.All[0].Id },
                TapKind.Normal => c with { Tap = null, TapLayer = null },
                TapKind.Nothing => c with { Tap = new KeyAction { Kind = KeyActionKind.Disabled }, TapLayer = null },
                TapKind.Key => c with { Tap = new KeyAction { Kind = KeyActionKind.Key, Code = (byte)Math.Clamp(_key!.Code, 0, 0xFF) }, TapLayer = null },
                TapKind.Mouse => c with { Tap = new KeyAction { Kind = KeyActionKind.Mouse }, TapLayer = null },
                TapKind.Media => c with { Tap = new KeyAction { Kind = KeyActionKind.Media, Usage = MediaKeys.All[0].Usage }, TapLayer = null },
                TapKind.Macro => c with { Tap = new KeyAction { Kind = KeyActionKind.Macro, MacroIndex = 0, MacroMode = MacroPlayMode.Once, MacroCount = 1 }, TapLayer = null },
                _ => c with { Tap = null, TapLayer = _layer == 1 ? 2 : 1 },
            });
            BuildEditor();
        };
        Editor.Children.Add(tapBox);
        switch (tapKind)
        {
            case TapKind.Key:
                AddKeyEditor(cur.Tap!, hold: false);
                break;
            case TapKind.Mouse:
            {
                var box = new ComboBox();
                foreach (var n in KeyAction.MouseNames) box.Items.Add(n);
                box.SelectedIndex = (int)cur.Tap!.Mouse;
                box.SelectionChanged += (_, _) => Set(Current! with { Tap = Current!.Tap! with { Mouse = (MouseFunction)box.SelectedIndex } });
                Editor.Children.Add(box);
                break;
            }
            case TapKind.Media:
            {
                var box = new ComboBox { MaxDropDownHeight = 320 };
                foreach (var (name, usage) in MediaKeys.All) box.Items.Add(new ComboBoxItem { Content = name, Tag = usage });
                box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (ushort)i.Tag == cur.Tap!.Usage);
                box.SelectionChanged += (_, _) => { if (box.SelectedItem is ComboBoxItem i) Set(Current! with { Tap = Current!.Tap! with { Usage = (ushort)i.Tag } }); };
                Editor.Children.Add(box);
                break;
            }
            case TapKind.Macro:
                AddMacroEditor(cur.Tap!);
                break;
            case TapKind.Layer:
            {
                Editor.Children.Add(LayerCombo(cur.TapLayer ?? 1, includeNormal: true, l => Set(Current! with { TapLayer = l })));
                Editor.Children.Add(new TextBlock { Text = "Stays on that layer; press the key again there (or use your layer key) to come back.", Style = (Style)FindResource("RowHint"), TextWrapping = TextWrapping.Wrap });
                break;
            }
            case TapKind.Flare:
            {
                var box = new ComboBox { MaxDropDownHeight = 320 };
                System.Windows.Automation.AutomationProperties.SetName(box, "Flare");
                foreach (var f in Services.Live.FlareToggles.All) box.Items.Add(new ComboBoxItem { Content = f.Name, Tag = f.Id });
                box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == cur.TapFlare) ?? box.Items[0];
                box.SelectionChanged += (_, _) => { if (box.SelectedItem is ComboBoxItem i) Set(Current! with { TapFlare = (string)i.Tag }); };
                Editor.Children.Add(box);
                Editor.Children.Add(new TextBlock { Text = "Each press turns it on or off (same as its box on Live lighting → Flares); a popup says which.", Style = (Style)FindResource("RowHint"), TextWrapping = TextWrapping.Wrap });
                break;
            }
        }

        // --- when held
        Editor.Children.Add(Label("When held"));
        var holdBox = new ComboBox { Margin = new Thickness(0, 0, 0, 6) };
        System.Windows.Automation.AutomationProperties.SetName(holdBox, "When held");
        foreach (var (label, _) in HoldKinds) holdBox.Items.Add(label);
        var holdKind = cur.HoldLayer is not null ? HoldKind.Layer
            : cur.Hold is not { } h ? HoldKind.None
            : h is { Modifiers: KeyModifiers.None, Code: 0xE0 } ? HoldKind.Ctrl
            : h is { Modifiers: KeyModifiers.None, Code: 0xE1 } ? HoldKind.Shift
            : h is { Modifiers: KeyModifiers.None, Code: 0xE2 } ? HoldKind.Alt
            : h is { Modifiers: KeyModifiers.None, Code: 0xE3 } ? HoldKind.Win
            : HoldKind.Key;
        holdBox.SelectedIndex = Array.FindIndex(HoldKinds, k => k.Kind == holdKind);
        holdBox.SelectionChanged += (_, _) =>
        {
            var kind = HoldKinds[holdBox.SelectedIndex].Kind;
            var c = Current ?? new SoftKey();
            KeyAction Mod(byte code) => new() { Kind = KeyActionKind.Key, Code = code };
            Set(kind switch
            {
                HoldKind.None => c with { Hold = null, HoldLayer = null },
                HoldKind.Ctrl => c with { Hold = Mod(0xE0), HoldLayer = null },
                HoldKind.Shift => c with { Hold = Mod(0xE1), HoldLayer = null },
                HoldKind.Alt => c with { Hold = Mod(0xE2), HoldLayer = null },
                HoldKind.Win => c with { Hold = Mod(0xE3), HoldLayer = null },
                HoldKind.Key => c with { Hold = Mod(0x29), HoldLayer = null },
                _ => c with { Hold = null, HoldLayer = _layer == 1 ? 2 : 1 },
            });
            BuildEditor();
        };
        Editor.Children.Add(holdBox);
        if (holdKind == HoldKind.Key) AddKeyEditor(cur.Hold!, hold: true);
        else if (holdKind == HoldKind.Layer) Editor.Children.Add(LayerCombo(cur.HoldLayer ?? 1, includeNormal: false, l => Set(Current! with { HoldLayer = l })));
        Editor.Children.Add(new TextBlock
        {
            Text = holdKind == HoldKind.None
                ? "Leave this as 'Nothing extra' for a plain key. Pick something to make it a tap/hold key."
                : $"A tap (shorter than {S.HoldMs} ms) does the job above; holding it does this.",
            Style = (Style)FindResource("RowHint"), TextWrapping = TextWrapping.Wrap,
        });

        var reset = new Button { Content = "Reset this key", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0), Style = (Style)FindResource("Ghost") };
        reset.Click += (_, _) => { Set(null); BuildEditor(); };
        Editor.Children.Add(reset);
    }

    private ComboBox LayerCombo(int selected, bool includeNormal, Action<int> changed)
    {
        var box = new ComboBox { Margin = new Thickness(0, 0, 0, 6) };
        for (int i = includeNormal ? 0 : 1; i <= LayerSettings.Count; i++)
            box.Items.Add(new ComboBoxItem { Content = i == 0 ? "Normal" : $"{i} · {S.LayerName(i)}", Tag = i });
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == selected);
        box.SelectionChanged += (_, _) => { if (box.SelectedItem is ComboBoxItem i) changed((int)i.Tag); };
        return box;
    }

    /// <summary>Key + modifiers editor for a key action; <paramref name="with"/> puts the new action into the binding.</summary>
    private void AddKeyEditor(KeyAction action, bool hold)
    {
        if (!hold)
        {
            _captureButton = new Button { Content = "Press a key or shortcut to capture it…", HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 6) };
            _captureButton.Click += (_, _) => StartCapture();
            Editor.Children.Add(_captureButton);
        }
        var keyBox = new ComboBox { Margin = new Thickness(0, 0, 0, 6), MaxDropDownHeight = 320 };
        foreach (var (name, code) in HidKeys.All.Where(k => k.Code != 0xAF))
            keyBox.Items.Add(new ComboBoxItem { Content = name, Tag = code });
        keyBox.SelectedItem = keyBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (byte)i.Tag == action.Code);
        keyBox.SelectionChanged += (_, _) =>
        {
            if (keyBox.SelectedItem is ComboBoxItem i) Set(WithPart(hold, Part(hold) with { Code = (byte)i.Tag }));
        };
        Editor.Children.Add(keyBox);
        var mods = new WrapPanel();
        foreach (var (name, flag) in new[] { ("Ctrl", KeyModifiers.Ctrl), ("Shift", KeyModifiers.Shift), ("Alt", KeyModifiers.Alt), ("Win", KeyModifiers.Win) })
        {
            var cb = new CheckBox { Content = name, IsChecked = action.Modifiers.HasFlag(flag), Margin = new Thickness(0, 0, 14, 0) };
            cb.Click += (_, _) =>
            {
                var a = Part(hold);
                Set(WithPart(hold, a with { Modifiers = cb.IsChecked == true ? a.Modifiers | flag : a.Modifiers & ~flag }));
            };
            mods.Children.Add(cb);
        }
        Editor.Children.Add(mods);
    }

    private static readonly (string Label, MacroPlayMode Mode)[] MacroModes =
    [
        ("Play once", MacroPlayMode.Once), ("Play several times", MacroPlayMode.Repeat),
        ("Play while the key is held", MacroPlayMode.Hold), ("Press to start, press again to stop", MacroPlayMode.Toggle),
    ];

    /// <summary>Which macro (from the Macros page) a layer key plays, and how.</summary>
    private void AddMacroEditor(KeyAction a)
    {
        var macros = App.Device.Macros;
        if (macros.Count == 0)
        {
            Editor.Children.Add(new TextBlock { Text = "No macros yet. Record one on the Macros page first; it shows up here.", Style = (Style)FindResource("RowHint"), TextWrapping = TextWrapping.Wrap });
            return;
        }
        var box = new ComboBox { Margin = new Thickness(0, 0, 0, 6), MaxDropDownHeight = 320 };
        System.Windows.Automation.AutomationProperties.SetName(box, "Macro");
        for (int i = 0; i < macros.Count; i++) box.Items.Add($"{i + 1} · {macros[i].Name}");
        box.SelectedIndex = Math.Clamp(a.MacroIndex, 0, macros.Count - 1);
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) Set(Current! with { Tap = Current!.Tap! with { MacroIndex = box.SelectedIndex } }); };
        Editor.Children.Add(box);

        var mode = new ComboBox { Margin = new Thickness(0, 0, 0, 6) };
        System.Windows.Automation.AutomationProperties.SetName(mode, "How it plays");
        foreach (var (label, _) in MacroModes) mode.Items.Add(label);
        mode.SelectedIndex = Math.Max(0, Array.FindIndex(MacroModes, m => m.Mode == a.MacroMode));
        mode.SelectionChanged += (_, _) =>
        {
            if (mode.SelectedIndex < 0) return;
            Set(Current! with { Tap = Current!.Tap! with { MacroMode = MacroModes[mode.SelectedIndex].Mode } });
            BuildEditor();
        };
        Editor.Children.Add(mode);
        if (a.MacroMode == MacroPlayMode.Repeat)
        {
            var count = new LabeledSlider { Label = "Times", Minimum = 2, Maximum = 20, Integer = true, Format = "{0:0}×", Value = Math.Clamp(a.MacroCount, 2, 20), Margin = new Thickness(0, 4, 0, 6) };
            count.ValueChanged += (_, _) => Set(Current! with { Tap = Current!.Tap! with { MacroCount = (int)count.Value } });
            Editor.Children.Add(count);
        }
        Editor.Children.Add(new TextBlock
        {
            Text = "KeyGlow plays it (with its recorded pauses) while layers are on, so edits on the Macros page count right away, no sending needed.",
            Style = (Style)FindResource("RowHint"), TextWrapping = TextWrapping.Wrap,
        });
    }

    /// <summary>The tap or hold part of the selected key.</summary>
    private KeyAction Part(bool hold) => (hold ? Current?.Hold : Current?.Tap) ?? KeyAction.Default;

    private SoftKey WithPart(bool hold, KeyAction a) => hold ? (Current ?? new SoftKey()) with { Hold = a } : (Current ?? new SoftKey()) with { Tap = a };

    // ------------------------------------------------------------ capture

    private void StartCapture()
    {
        _capturing = true;
        _pendingModifier = 0;
        if (_captureButton is not null) _captureButton.Content = "Listening… press the key or shortcut";
        Focus();
        Keyboard.Focus(this);
    }

    private void StopCapture()
    {
        _capturing = false;
        if (_captureButton is not null) _captureButton.Content = "Press a key or shortcut to capture it…";
    }

    private static int Vk(KeyEventArgs e) => KeyInterop.VirtualKeyFromKey(e.Key == Key.System ? e.SystemKey : e.Key);

    private void Page_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_picking)
        {
            e.Handled = true;
            if (e.IsRepeat) return;
            if (e.Key == Key.Escape) { StopPicking(); return; }
            byte held = HidKeys.FromVirtualKey(Vk(e));
            if (held is >= 0xE0 and <= 0xE7) _pendingModifier = held; // chosen on release: Right Alt comes with a fake Ctrl
            else if (held != 0) AddHoldKey(held);
            return;
        }
        if (!_capturing) return;
        e.Handled = true;
        if (e.IsRepeat) return;
        byte code = HidKeys.FromVirtualKey(Vk(e));
        if (code is >= 0xE0 and <= 0xE7)
        {
            _pendingModifier = code;
            return;
        }
        if (code == 0) return;
        var m = Keyboard.Modifiers;
        var mods = (m.HasFlag(ModifierKeys.Control) ? KeyModifiers.Ctrl : 0) | (m.HasFlag(ModifierKeys.Shift) ? KeyModifiers.Shift : 0)
                   | (m.HasFlag(ModifierKeys.Alt) ? KeyModifiers.Alt : 0) | (m.HasFlag(ModifierKeys.Windows) ? KeyModifiers.Win : 0);
        FinishCapture(new KeyAction { Kind = KeyActionKind.Key, Modifiers = mods, Code = code });
    }

    private void Page_PreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (_picking)
        {
            e.Handled = true;
            if (_pendingModifier != 0 && HidKeys.FromVirtualKey(Vk(e)) == _pendingModifier) AddHoldKey(_pendingModifier);
            return;
        }
        if (!_capturing) return;
        e.Handled = true;
        if (_pendingModifier != 0 && HidKeys.FromVirtualKey(Vk(e)) == _pendingModifier)
            FinishCapture(new KeyAction { Kind = KeyActionKind.Key, Code = _pendingModifier });
    }

    private void FinishCapture(KeyAction a)
    {
        StopCapture();
        Set((Current ?? new SoftKey()) with { Tap = a, TapLayer = null });
        BuildEditor();
    }
}
