using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using KeyboardStudio.Controls;
using KeyboardStudio.Services.Layers;
using Sonix.Keyboard;
using Sonix.Keyboard.Layout;

namespace KeyboardStudio.Pages;

/// <summary>Software layers: the tutorial, how layers are switched, and what each key does on each layer.</summary>
public partial class LayersPage : UserControl
{
    private enum TapKind { Normal, Nothing, Key, Mouse, Media, Layer }
    private enum HoldKind { None, Ctrl, Shift, Alt, Win, Key, Layer }

    private static readonly (string Label, TapKind Kind)[] TapKinds =
    [
        ("Its normal job", TapKind.Normal), ("Nothing (disabled)", TapKind.Nothing), ("Another key or shortcut", TapKind.Key),
        ("Mouse button or wheel", TapKind.Mouse), ("Media key", TapKind.Media), ("Switch to a layer", TapKind.Layer),
    ];

    private static readonly (string Label, HoldKind Kind)[] HoldKinds =
    [
        ("Nothing extra", HoldKind.None), ("Ctrl", HoldKind.Ctrl), ("Shift", HoldKind.Shift), ("Alt", HoldKind.Alt),
        ("Win", HoldKind.Win), ("Another key…", HoldKind.Key), ("A layer, while held", HoldKind.Layer),
    ];

    private int _layer = 1;
    private LayoutKey? _key;
    private bool _loading;
    private bool _capturing;
    private byte _pendingModifier;
    private Button? _captureButton;

    private static LayerSettings S => App.Settings.Layers;

    public LayersPage()
    {
        InitializeComponent();
        _loading = true;
        S.Normalize();
        BuildTutorial();
        TutorialFold.IsExpanded = !S.TutorialHidden;

        foreach (var (label, sw) in new[] { ("Layer key", LayerSwitch.LayerKey), ("Fn + 1–5", LayerSwitch.FnNumbers), ("Both", LayerSwitch.Both) })
        {
            var rb = new RadioButton { Content = label, GroupName = "layer-switch", Style = (Style)FindResource("Segment"), Tag = sw, IsChecked = S.Switch == sw };
            System.Windows.Automation.AutomationProperties.SetName(rb, "Switch with " + label);
            rb.Checked += (_, _) => { if (_loading) return; S.Switch = (LayerSwitch)rb.Tag; Changed(); BuildTutorial(); };
            SwitchPanel.Children.Add(rb);
        }
        foreach (var (name, code) in LayerSettings.LayerKeys) LayerKeyBox.Items.Add(new ComboBoxItem { Content = name, Tag = code });
        LayerKeyBox.SelectedItem = LayerKeyBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == S.LayerKey);
        EnabledBox.IsChecked = S.Enabled;
        HoldSlider.Value = S.HoldMs;
        AntiCheatBox.IsChecked = S.PauseForAntiCheat;
        PopupBox.IsChecked = S.ShowPopup;
        BuildLayerTabs();
        FillHoldLayerBox();
        _loading = false;

        Board.KeyClicked += Select;
        SoftLayers.Changed += OnLayersChanged;
        Unloaded += (_, _) => SoftLayers.Changed -= OnLayersChanged;
        IsVisibleChanged += (_, _) => { if (IsVisible) { UpdateStatus(); UpdateFn(); } };
        UpdateStatus();
        UpdateFn();
        RefreshBoard();
    }

    private void OnLayersChanged()
    {
        UpdateStatus();
        BuildLayerTabs();
    }

    /// <summary>Saves and hands the settings to the running layers.</summary>
    private void Changed()
    {
        SoftLayers.Apply();
        UpdateStatus();
        UpdateFn();
        RefreshBoard();
    }

    // ------------------------------------------------------------ tutorial

    private static Border Cap(string text, bool accent = false)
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

    /// <summary>One tutorial step: a number, a title, a row of keycaps and words, and a line of explanation.</summary>
    private void Step(int n, string title, string text, params object[] picture)
    {
        var num = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 12, 0) };
        num.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
        var numText = new TextBlock { Text = n.ToString(), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold };
        numText.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        num.Child = numText;

        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("RowTitle") });
        if (picture.Length > 0)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 4) };
            foreach (var p in picture) row.Children.Add(p as UIElement ?? Word(p.ToString()!));
            body.Children.Add(row);
        }
        body.Children.Add(new TextBlock { Text = text, Style = (Style)FindResource("RowHint"), TextWrapping = TextWrapping.Wrap });

        var dock = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        DockPanel.SetDock(num, Dock.Left);
        dock.Children.Add(num);
        dock.Children.Add(body);
        Tutorial.Children.Add(dock);
    }

    private void BuildTutorial()
    {
        Tutorial.Children.Clear();
        string lk = LayerSettings.KeyName(S.LayerKey).Replace(" (APP)", "");
        int n = 1;
        Step(n++, "Pick how you switch layers",
            "Under Settings below: a layer key (Menu, Right Alt, Win or Caps Lock), Fn + 1–5, or both. The layer key stops doing its usual job; Shift + it still does it (Shift + Caps Lock still turns caps on).",
            Cap("Menu"), Cap("Right Alt"), Cap("Win"), Cap("Caps Lock"), "or", Cap("Fn"), "+", Cap("1"), "…", Cap("5"));
        Step(n++, "Choose what keys do on a layer",
            "Under 'Keys on each layer': pick a layer, click a key on the picture and give it a job: another key, a shortcut like Ctrl+C, a mouse button, a media key, or switching layers. Keys you leave alone keep their normal job.",
            "Layer 1:", Cap("H"), "→", Cap("←", true), Cap("J"), "→", Cap("↓", true), Cap("K"), "→", Cap("↑", true), Cap("L"), "→", Cap("→", true));
        Step(n++, "Hold the layer key for a quick layer",
            $"While you hold {lk}, keys do what you gave them on the layer chosen under 'Holding it gives' (Layer 1 at first). Let go and you're back.",
            Cap(lk, true), "held  +", Cap("H"), "=", Cap("←", true));
        Step(n++, "Tap the layer key, then a number, to stay on a layer",
            $"Tap {lk} on its own, then press 1–5 within two seconds. That layer stays on until you change it.",
            Cap(lk, true), "then", Cap("2"), "= Layer 2 stays on");
        Step(n++, "Back to normal",
            $"Double-tap {lk}, or tap it and press 0 or Esc.",
            Cap(lk, true), Cap(lk, true), "or", Cap(lk, true), "then", Cap("0"));
        Step(n++, "Or use Fn + 1–5",
            "Fn + a number switches to that layer; the same again goes back to normal. It needs a one-time setup on the keyboard (the 'Set up Fn + 1–5' button): the keyboard then sends the unused keys F13–F17 for Fn + 1–5, and this app turns them into layers.",
            Cap("Fn"), "+", Cap("3", true), "= Layer 3", "    ", Cap("Fn"), "+", Cap("3", true), "again = Normal");
        Step(n++, "Give a key two jobs: tap and hold",
            "Every key can do one thing when tapped and another when held ('When held' in the key editor). Put it on the Normal layer to have it everywhere.",
            Cap("Caps Lock"), "tap =", Cap("Esc", true), "  hold =", Cap("Ctrl", true), "     ", Cap("Space"), "hold = Layer 1");
        Step(n++, "What about Fn on its own?",
            "Holding Fn uses the keyboard's own Fn layer (Remap keys → While Fn is held). That one works even without this app, but the keyboard keeps Fn to itself and never tells Windows about it, so Fn alone can't switch these layers.",
            Cap("Fn"), "held = the keyboard's own layer");
        Step(n, "Good to know",
            "A small popup at the bottom of the screen shows the layer you're on. Layers work while the app runs and a keyboard is connected, and pause by themselves while games with anti-cheat run, because the app sends key presses on your behalf.");
    }

    private void Tutorial_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        S.TutorialHidden = !TutorialFold.IsExpanded;
        App.Settings.Save();
    }

    // ------------------------------------------------------------ settings

    private void UpdateStatus()
    {
        string state = SoftLayers.Status;
        if (SoftLayers.Running) state += $" · now: {(SoftLayers.ActiveLayer == 0 ? "Normal" : $"{SoftLayers.ActiveLayer} · {S.LayerName(SoftLayers.ActiveLayer)}")}";
        StatusText.Text = state;
        LayerKeyRow.Visibility = S.UsesLayerKey ? Visibility.Visible : Visibility.Collapsed;
        FnRow.Visibility = S.UsesFn ? Visibility.Visible : Visibility.Collapsed;
        GoButton.IsEnabled = SoftLayers.Running;
    }

    private void FillHoldLayerBox()
    {
        bool was = _loading;
        _loading = true;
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
        S.LayerKey = (int)item.Tag;
        Changed();
        BuildTutorial();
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
        if (!ok) FnStatus.Text = "Not written: " + App.Keyboard.Status;
    }

    // ------------------------------------------------------------ layers

    private void BuildLayerTabs()
    {
        bool was = _loading;
        _loading = true;
        LayerTabs.Children.Clear();
        for (int i = 0; i <= LayerSettings.Count; i++)
        {
            int layer = i;
            int count = S.Layers[i].Keys.Count;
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
        ShowLayerHeader();
    }

    private void ShowLayerHeader()
    {
        bool was = _loading;
        _loading = true;
        NameBox.Text = _layer == 0 ? "Normal" : S.Layers[_layer].Name;
        NameBox.IsEnabled = _layer != 0;
        GoButton.Content = _layer == 0 ? "Back to normal now" : "Switch to it now";
        _loading = was;
    }

    private void ShowLayer()
    {
        StopCapture();
        ShowLayerHeader();
        RefreshBoard();
        if (_key is not null) Select(_key);
    }

    private void Name_Changed(object sender, TextChangedEventArgs e)
    {
        if (_loading || _layer == 0) return;
        S.Layers[_layer].Name = NameBox.Text;
        SoftLayers.Apply();
        if (LayerTabs.Children[_layer] is RadioButton rb)
        {
            int count = S.Layers[_layer].Keys.Count;
            rb.Content = $"{_layer} · {S.LayerName(_layer)}" + (count > 0 ? $" ({count})" : "");
        }
        FillHoldLayerBox();
    }

    private void Go_Click(object sender, RoutedEventArgs e) => SoftLayers.Lock(_layer);

    private void ClearLayer_Click(object sender, RoutedEventArgs e)
    {
        var keys = S.Layers[_layer].Keys;
        if (keys.Count == 0) return;
        if (MessageBox.Show(Window.GetWindow(this), $"Clear all {keys.Count} key{(keys.Count == 1 ? "" : "s")} on {(_layer == 0 ? "the normal layer" : S.LayerName(_layer))}?",
                "Layers", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        keys.Clear();
        Changed();
        BuildLayerTabs();
        if (_key is not null) Select(_key);
    }

    private static string Describe(SoftKey k)
    {
        string tap = k.TapLayer is int l ? (l == 0 ? "→ Normal" : $"→ L{l}") : k.Tap?.Describe() ?? "";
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
                Board.SetDetail(k.Index, "layer key", $"{k.Name}: the layer key");
            else if (keys.TryGetValue(k.Code, out var sk))
                Board.SetDetail(k.Index, Describe(sk), $"{k.Name} → {Describe(sk)}");
            else if (_layer != 0 && S.Layers[0].Keys.TryGetValue(k.Code, out var normal))
                Board.SetDetail(k.Index, null, $"{k.Name}: as on Normal ({Describe(normal)})");
        }
        int count = keys.Count;
        LayerSummary.Text = _layer == 0
            ? $"The normal layer: changes here apply all the time (and on every layer, unless a layer gives the key another job). {count} key{(count == 1 ? "" : "s")} changed."
            : $"{S.LayerName(_layer)}: {count} key{(count == 1 ? "" : "s")} changed. Other keys work as on the normal layer.";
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
        RefreshBoard();
        if (LayerTabs.Children[_layer] is RadioButton rb)
            rb.Content = (_layer == 0 ? "Normal" : $"{_layer} · {S.LayerName(_layer)}") + (keys.Count > 0 ? $" ({keys.Count})" : "");
    }

    private void Select(LayoutKey key)
    {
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
            KeyHint.Text = "This is your layer key. Pick another layer key under Settings to give this one a job.";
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
        var tapKind = cur.TapLayer is not null ? TapKind.Layer : cur.Tap?.Kind switch
        {
            null or KeyActionKind.Default => TapKind.Normal,
            KeyActionKind.Disabled => TapKind.Nothing,
            KeyActionKind.Mouse => TapKind.Mouse,
            KeyActionKind.Media => TapKind.Media,
            _ => TapKind.Key,
        };
        tapBox.SelectedIndex = Array.FindIndex(TapKinds, t => t.Kind == tapKind);
        tapBox.SelectionChanged += (_, _) =>
        {
            var kind = TapKinds[tapBox.SelectedIndex].Kind;
            var c = Current ?? new SoftKey();
            Set(kind switch
            {
                TapKind.Normal => c with { Tap = null, TapLayer = null },
                TapKind.Nothing => c with { Tap = new KeyAction { Kind = KeyActionKind.Disabled }, TapLayer = null },
                TapKind.Key => c with { Tap = new KeyAction { Kind = KeyActionKind.Key, Code = (byte)Math.Clamp(_key!.Code, 0, 0xFF) }, TapLayer = null },
                TapKind.Mouse => c with { Tap = new KeyAction { Kind = KeyActionKind.Mouse }, TapLayer = null },
                TapKind.Media => c with { Tap = new KeyAction { Kind = KeyActionKind.Media, Usage = MediaKeys.All[0].Usage }, TapLayer = null },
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
            case TapKind.Layer:
            {
                Editor.Children.Add(LayerCombo(cur.TapLayer ?? 1, includeNormal: true, l => Set(Current! with { TapLayer = l })));
                Editor.Children.Add(new TextBlock { Text = "Stays on that layer; press the key again there (or use your layer key) to come back.", Style = (Style)FindResource("RowHint"), TextWrapping = TextWrapping.Wrap });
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
