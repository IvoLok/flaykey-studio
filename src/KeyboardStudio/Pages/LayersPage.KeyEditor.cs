using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Input;
using KeyboardStudio.Controls;
using KeyboardStudio.Services.Layers;
using Sonix.Keyboard;
using Sonix.Keyboard.Layout;

namespace KeyboardStudio.Pages;

public partial class LayersPage
{
    // ------------------------------------------------------------ key editor

    private SoftKey? Current => _key is not null && S.Layers[_layer].Keys.TryGetValue(_key.Code, out var k) ? k : null;

    private void Set(SoftKey? key)
    {
        if (_key is null) return;
        var keys = S.Layers[_layer].Keys;
        if (key is null || key.HasNoJob) keys.Remove(_key.Code);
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
        AddTapEditor(cur);
        AddHoldEditor(cur);

        var reset = new Button { Content = "Reset this key", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0), Style = (Style)FindResource("Ghost") };
        reset.Click += (_, _) => { Set(null); BuildEditor(); };
        Editor.Children.Add(reset);
    }

    /// <summary>The "when pressed" (or "when tapped") part of the key editor.</summary>
    private void AddTapEditor(SoftKey cur)
    {
        Editor.Children.Add(Label(cur.IsTapHold ? "When tapped" : "When pressed"));
        var tapBox = new ComboBox { Margin = new Thickness(0, 0, 0, 6) };
        System.Windows.Automation.AutomationProperties.SetName(tapBox, "When pressed");
        foreach (var (label, _) in TapKinds) tapBox.Items.Add(label);
        var tapKind = cur.TapAction is not null ? TapKind.Action : cur.TapFlare is not null ? TapKind.Flare : cur.TapLayer is not null ? TapKind.Layer : cur.Tap?.Kind switch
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
            var c = (Current ?? new SoftKey()) with { TapFlare = null, TapAction = null };
            Set(kind switch
            {
                TapKind.Flare => c with { Tap = null, TapLayer = null, TapFlare = Services.Live.FlareToggles.All[0].Id },
                TapKind.Action => c with { Tap = null, TapLayer = null, TapAction = Services.AppActions.All[0].Id },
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
                Editor.Children.Add(new TextBlock { Text = "Stays on that layer; press the key again there to come back.", Style = (Style)FindResource("RowHint"), TextWrapping = TextWrapping.Wrap });
                break;
            }
            case TapKind.Flare:
            {
                // One key can toggle several flares: tick each one.
                var list = new StackPanel();
                foreach (var f in Services.Live.FlareToggles.All)
                {
                    var tick = new CheckBox { Content = f.Name, IsChecked = cur.FlareIds.Contains(f.Id), Margin = new Thickness(0, 2, 0, 2) };
                    tick.Click += (_, _) =>
                    {
                        var next = Current!.WithFlare(f.Id, tick.IsChecked == true);
                        Set(next);
                        if (next.HasNoJob) BuildEditor(); // last one unticked: the key is back to normal
                    };
                    list.Children.Add(tick);
                }
                Editor.Children.Add(new ScrollViewer { Content = list, MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
                Editor.Children.Add(new TextBlock { Text = "Each press turns the ticked flares on or off.", Style = (Style)FindResource("RowHint"), TextWrapping = TextWrapping.Wrap });
                break;
            }
            case TapKind.Action:
                AddActionEditor(cur.TapAction!);
                break;
        }
    }

    /// <summary>Which app action the key does, and its setting (an app, a profile, minutes or a program to open).</summary>
    private void AddActionEditor(string spec)
    {
        var (id, setting) = Services.AppActions.Parse(spec);
        var action = Services.AppActions.Find(id) ?? Services.AppActions.All[0];
        // The editor is rebuilt on every change, and a text box saves when it loses focus: by then another key (or
        // another action) may be showing. Only save into the key and action this editor was built for.
        var forKey = _key;
        int forLayer = _layer;
        void Store(string newId, string? newSetting)
        {
            if (_key != forKey || _layer != forLayer || Current?.TapAction is not { } now) return;
            if (newId == action.Id && Services.AppActions.Parse(now).Id != action.Id) return;
            Set(Current with { TapAction = Services.AppActions.Spec(newId, newSetting) });
        }

        var box = new ComboBox { MaxDropDownHeight = 420, Margin = new Thickness(0, 0, 0, 6) };
        System.Windows.Automation.AutomationProperties.SetName(box, "App action");
        string? group = null;
        foreach (var a in Services.AppActions.All.Where(a => !a.KnobOnly).OrderBy(a => a.Group != "PC")) // PC first: nobody found it at the bottom
        {
            if (a.Group != group)
            {
                group = a.Group;
                box.Items.Add(new ComboBoxItem { Content = a.Group, Style = (Style)FindResource("ComboHeading") });
            }
            var item = new ComboBoxItem { Content = a.Name, Tag = a.Id, Padding = new Thickness(20, 5, 8, 5) };
            box.Items.Add(item);
            if (a == action) box.SelectedItem = item;
        }
        // Opens at the top: Windows would scroll to the chosen action, which hid the groups above it.
        box.DropDownOpened += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => ((ComboBoxItem)box.Items[0]).BringIntoView());
        // What the setting box holds right now, also before it was left (switching volume up to down keeps the app).
        string? typed = setting;
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is not ComboBoxItem { Tag: string picked } || picked == action.Id) return;
            var next = Services.AppActions.Find(picked)!;
            Store(picked, next.Setting == action.Setting ? typed : next.Setting switch
            {
                Services.ActionSetting.App => "discord",
                Services.ActionSetting.Minutes => "25",
                Services.ActionSetting.Profile => S0.ProfilesOf(Services.ProfileKind.Lighting).FirstOrDefault()?.Name,
                _ => null,
            });
            BuildEditor();
        };
        Editor.Children.Add(box);

        switch (action.Setting)
        {
            case Services.ActionSetting.App:
            {
                var text = new TextBox { Text = setting ?? "", Margin = new Thickness(0, 0, 0, 4) };
                System.Windows.Automation.AutomationProperties.SetName(text, "Program name");
                text.TextChanged += (_, _) => typed = Services.AutoSwitcher.NormalizeApp(text.Text);
                text.LostFocus += (_, _) => Store(action.Id, Services.AutoSwitcher.NormalizeApp(text.Text));
                text.KeyDown += (_, e) => { if (e.Key == Key.Enter) Store(action.Id, Services.AutoSwitcher.NormalizeApp(text.Text)); };
                Editor.Children.Add(text);
                Editor.Children.Add(Hint("The program's name, like discord or wow (Task Manager → Details shows it, without .exe). Each press: 10% louder or quieter."));
                break;
            }
            case Services.ActionSetting.Profile:
            {
                var profiles = new ComboBox { Margin = new Thickness(0, 0, 0, 4) };
                foreach (var p in S0.ProfilesOf(Services.ProfileKind.Lighting)) profiles.Items.Add(p.Name);
                profiles.SelectedItem = setting;
                profiles.SelectionChanged += (_, _) => { if (profiles.SelectedItem is string n) Store(action.Id, n); };
                Editor.Children.Add(profiles);
                if (profiles.Items.Count == 0) Editor.Children.Add(Hint("No lighting profiles yet: make one on the Lighting page (New…)."));
                break;
            }
            case Services.ActionSetting.Output:
            {
                var outputs = new ComboBox { Margin = new Thickness(0, 0, 0, 4) };
                outputs.Items.Add(new ComboBoxItem { Content = "All, in turn", Tag = "" });
                foreach (var (_, name) in Services.Live.CoreAudio.ActiveOutputs()) outputs.Items.Add(new ComboBoxItem { Content = name, Tag = name });
                // One that isn't connected right now stays listed, so the choice isn't lost.
                if (!string.IsNullOrEmpty(setting) && !outputs.Items.OfType<ComboBoxItem>().Any(i => (string)i.Tag == setting))
                    outputs.Items.Add(new ComboBoxItem { Content = $"{setting} (not connected)", Tag = setting });
                outputs.SelectedItem = outputs.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == (setting ?? ""));
                outputs.SelectionChanged += (_, _) => { if (outputs.SelectedItem is ComboBoxItem { Tag: string n }) Store(action.Id, n.Length == 0 ? null : n); };
                Editor.Children.Add(outputs);
                Editor.Children.Add(Hint("One output: the key switches to it, and back to the one before when pressed again (headset ⇄ speakers)."));
                break;
            }
            case Services.ActionSetting.Minutes:
            {
                var minutes = new ComboBox { Margin = new Thickness(0, 0, 0, 4) };
                foreach (int m in new[] { 5, 10, 15, 20, 25, 30, 45, 60, 90 }) minutes.Items.Add(new ComboBoxItem { Content = $"{m} minutes", Tag = m.ToString() });
                minutes.SelectedItem = minutes.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == (setting ?? "25"));
                minutes.SelectionChanged += (_, _) => { if (minutes.SelectedItem is ComboBoxItem { Tag: string m }) Store(action.Id, m); };
                Editor.Children.Add(minutes);
                Editor.Children.Add(Hint("F1–F12 fill up as time runs out, then flash. Press again to stop it."));
                break;
            }
            case Services.ActionSetting.File:
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                var browse = new Button { Content = "Choose…", Margin = new Thickness(8, 0, 0, 0) };
                DockPanel.SetDock(browse, Dock.Right);
                row.Children.Add(browse);
                row.Children.Add(new TextBlock { Text = setting is null ? "No program chosen" : System.IO.Path.GetFileName(setting), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = setting });
                browse.Click += (_, _) =>
                {
                    var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Programs and shortcuts|*.exe;*.lnk;*.url|All files|*.*", Title = "Program to open" };
                    if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
                    Store(action.Id, dialog.FileName);
                    BuildEditor();
                };
                Editor.Children.Add(row);
                break;
            }
        }
        string? note = action.Id switch
        {
            "mic" => "Mutes your microphone for every app, Discord and games included.",
            "ptt" => "The mic is on while you hold the key and mutes when you let go, in every app. Double tap: push-to-talk off, the mic stays on until the next press.",

            "mutefront" => "Mutes or unmutes the sound of the app you're in.",
            "muteapp" => "Mutes or unmutes everything that program plays.",
            "voice" => "Switches what the number pad shows while Someone's talking is on: the others, your voice, or both.",
            "brighter" or "dimmer" or "lights" => "Works on what the app shows (USB cable). The keyboard's own Fn + ↑ / ↓ change its stored brightness.",
            "lock" => "Locks Windows and keeps the keys dark until you unlock.",
            "sleep" => "Puts the PC to sleep, like Start → Power → Sleep.",
            "restart" => "Restarts right away, like Start → Power → Restart: an app with unsaved work still asks first.",
            "shutdown" => "Shuts down right away, like Start → Power → Shut down: an app with unsaved work still asks first.",
            "effect" or "nexteffect" => "Next effect goes round the ones picked under Effect cycling, then off.",
            _ => null,
        };
        if (note is not null) Editor.Children.Add(Hint(note));
    }

    private TextBlock Hint(string text) => new() { Text = text, Style = (Style)FindResource("RowHint"), TextWrapping = TextWrapping.Wrap };

    /// <summary>The active keyboard's settings (profiles live there; layers are app-wide).</summary>
    private static Services.DeviceSettings S0 => App.Device;

    /// <summary>Shown once under "When held": why the last pick wasn't taken.</summary>
    private string? _holdNote;

    /// <summary>The "when held" part: nothing extra, a modifier, a key or a layer (anything but nothing makes it a tap/hold key).</summary>
    private void AddHoldEditor(SoftKey cur)
    {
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
            if (kind == HoldKind.Layer && c.HoldLayer is null && _key is not null && LayerSettings.IsTypingKey(_key.Code))
            {
                _holdNote = TypingKeyNote(_key.Name);
                BuildEditor();
                return;
            }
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
            Text = _holdNote ?? (holdKind == HoldKind.None
                ? "Leave this as 'Nothing extra' for a plain key. Pick something to make it a tap/hold key."
                : $"A tap (shorter than {S.HoldMs} ms) does the job above; holding it does this."),
            Style = (Style)FindResource("RowHint"), TextWrapping = TextWrapping.Wrap,
        });
        _holdNote = null;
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
            Text = "FlayKey plays it (with its recorded pauses) while layers are on, so edits on the Macros page count right away, no sending needed.",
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
