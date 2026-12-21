using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Input;
using KeyboardStudio.Services.Layers;
using KeyboardStudio.Services.Live;
using Sonix.Keyboard;

namespace KeyboardStudio.Controls;

/// <summary>
/// The "Key…" button on a flare's row (Flares page): gives the flare a key on a software layer (1–5) that turns it on
/// and off, the same job as "Turn a flare on/off" on the Layers page. Shows the key once set ("Layer 1 + N").
/// Keyboard-stored layers (Fn) can't reach the app, so only software layers are offered.
/// </summary>
public sealed class FlareKeyButton : Button
{
    private readonly FlareToggles.Flare _flare;

    private static LayerSettings S => SoftLayers.Settings;

    private FlareKeyButton(FlareToggles.Flare flare)
    {
        _flare = flare;
        SetResourceReference(StyleProperty, typeof(Button)); // the app's button look (a subclass doesn't get it by itself)
        DockPanel.SetDock(this, Dock.Right);
        VerticalAlignment = VerticalAlignment.Center;
        Margin = new Thickness(12, 0, 0, 0);
        Padding = new Thickness(10, 3, 10, 3);
        MinWidth = 0;
        AutomationProperties.SetName(this, $"Key for {flare.Name}");
        Click += (_, _) => OnClick();
        Refresh();
    }

    /// <summary>Puts a Key… button next to a flare's on/off switch (in the switch's row).</summary>
    public static FlareKeyButton? Attach(CheckBox toggle, string flareId)
    {
        if (FlareToggles.Find(flareId) is not { } flare || toggle.Parent is not DockPanel row) return null;
        var button = new FlareKeyButton(flare);
        row.Children.Insert(row.Children.IndexOf(toggle) + 1, button);
        return button;
    }

    /// <summary>The keys that turn this flare on/off: (layer, key code), software layers 1–5.</summary>
    private List<(int Layer, int Code)> Assigned()
    {
        var found = new List<(int, int)>();
        for (int l = 1; l < S.Layers.Count; l++)
            foreach (var (code, key) in S.Layers[l].Keys)
                if (key.FlareIds.Contains(_flare.Id)) found.Add((l, code));
        return found;
    }

    private static string Label(int layer, int code) => $"{S.LayerName(layer)} + {LayerSettings.KeyName(code)}";

    public void Refresh()
    {
        var keys = Assigned();
        Content = keys.Count switch
        {
            0 => "Key…",
            1 => Label(keys[0].Layer, keys[0].Code),
            _ => $"{Label(keys[0].Layer, keys[0].Code)} +{keys.Count - 1}",
        };
        ToolTip = keys.Count == 0
            ? $"Give {_flare.Name} a key on a software layer: each press turns it on or off."
            : string.Join("\n", keys.Select(k => Label(k.Layer, k.Code))) + (S.Enabled ? "" : "\nLayers are off: turn them on on the Layers page for the key to work.");
    }

    private void OnClick()
    {
        var keys = Assigned();
        if (keys.Count == 0)
        {
            Pick();
            return;
        }
        var menu = new ContextMenu { PlacementTarget = this, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var (layer, code) in keys)
        {
            var remove = new MenuItem { Header = $"Remove {Label(layer, code)}" };
            remove.Click += (_, _) =>
            {
                var k = S.Layers[layer].Keys[code].WithFlare(_flare.Id, false);
                if (k.HasNoJob) S.Layers[layer].Keys.Remove(code);
                else S.Layers[layer].Keys[code] = k;
                SoftLayers.Apply();
                Refresh();
            };
            menu.Items.Add(remove);
        }
        var add = new MenuItem { Header = "Add another key…" };
        add.Click += (_, _) => Pick();
        menu.Items.Add(add);
        menu.IsOpen = true;
    }

    private void Pick()
    {
        if (Ask(Window.GetWindow(this), _flare) is not var (layer, code)) return;
        var keys = S.Layers[layer].Keys;
        // A key that already toggles flares gets this one too; any other job is replaced (the dialog warned).
        var key = keys.TryGetValue(code, out var old) ? old : new SoftKey();
        if (key.TapFlare is null) key = key with { Tap = null, TapLayer = null };
        keys[code] = key.WithFlare(_flare.Id, true);
        SoftLayers.Apply();
        Refresh();
    }

    /// <summary>What a key already does on a layer, in words (null: nothing).</summary>
    private static string? JobOf(SoftKey? k)
    {
        if (k is null || k.HasNoJob) return null;
        if (k.TapAction is not null) return $"does \"{Services.AppActions.Describe(k.TapAction)}\"";
        if (k.TapFlare is not null) return $"turns {FlareToggles.Names(k.TapFlare)} on/off";
        if (k.TapLayer is int l) return l == 0 ? "goes back to Normal" : $"goes to {S.LayerName(l)}";
        if (k.Tap is { } tap) return tap.Describe();
        return "has a job when held";
    }

    /// <summary>Asks for a layer and a key press. Returns null when cancelled.</summary>
    private static (int Layer, int Code)? Ask(Window? owner, FlareToggles.Flare flare)
    {
        var layerBox = new ComboBox { Width = 220, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(layerBox, "Layer");
        for (int l = 1; l <= LayerSettings.Count; l++) layerBox.Items.Add(new ComboBoxItem { Content = $"{l} · {S.LayerName(l)}", Tag = l });
        layerBox.SelectedIndex = Math.Clamp(S.HoldLayer, 1, LayerSettings.Count) - 1;

        var keyText = new TextBlock { Text = "Press the key now…", FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center };
        var keyArea = new Border { Padding = new Thickness(16, 14, 16, 14), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Margin = new Thickness(0, 12, 0, 0), Child = keyText };
        keyArea.SetResourceReference(Border.BackgroundProperty, "Bg2");
        keyArea.SetResourceReference(Border.BorderBrushProperty, "Accent");
        var note = DialogWindow.Hint("", new Thickness(0, 8, 0, 0), 380);
        note.Visibility = Visibility.Collapsed;

        var ok = new Button { Content = "OK", IsDefault = true, IsEnabled = false, Style = (Style)Application.Current.FindResource("Primary"), Margin = new Thickness(8, 0, 0, 0), MinWidth = 80 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);

        var panel = new StackPanel { Margin = new Thickness(20), Width = 380 };
        panel.Children.Add(new TextBlock { Text = $"A key for {flare.Name}", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        panel.Children.Add(DialogWindow.Hint("Each press turns it on or off. Pick the layer, then press the key you want to use there (you reach the layer with your layer key).", new Thickness(0, 0, 0, 10), 380));
        panel.Children.Add(layerBox);
        panel.Children.Add(keyArea);
        panel.Children.Add(note);
        if (!S.Enabled)
            panel.Children.Add(DialogWindow.Hint("Layers are off right now: the key works once you turn them on on the Layers page.", new Thickness(0, 8, 0, 0), 380));
        panel.Children.Add(buttons);

        var w = DialogWindow.Create(owner, panel);
        int? code = null;
        byte pendingModifier = 0;
        int Layer() => (int)((ComboBoxItem)layerBox.SelectedItem).Tag;

        void Show()
        {
            if (code is not int c) return;
            int layer = Layer();
            keyText.Text = $"{S.LayerName(layer)} + {LayerSettings.KeyName(c)}";
            // Keys that switch layers can't have a job of their own.
            bool switches = S.UsesLayerKey && c == S.LayerKey || S.Layers[0].Keys.TryGetValue(c, out var n) && n.HoldLayer is not null;
            var job = JobOf(S.Layers[layer].Keys.GetValueOrDefault(c));
            note.Text = switches ? "That key switches layers, so it can't have a job: press another one."
                : S.Layers[layer].Keys.GetValueOrDefault(c) is { TapFlare: not null } k && !k.FlareIds.Contains(flare.Id) ? $"It already {job}: it will do both."
                : job is not null && S.Layers[layer].Keys[c].TapFlare is null ? $"Careful: there it already {job}. OK replaces that."
                : "";
            ok.IsEnabled = !switches;
            note.Visibility = note.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        layerBox.SelectionChanged += (_, _) => Show();

        void Take(byte c)
        {
            if (c == 0) return;
            code = c;
            Show();
        }
        w.PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            // Escape, Enter and Tab keep their dialog meaning; focus on the layer list keeps its arrows.
            if (key is Key.Escape or Key.Enter or Key.Tab || layerBox.IsKeyboardFocusWithin && key is Key.Up or Key.Down) return;
            e.Handled = true;
            if (e.IsRepeat) return;
            byte c = HidKeys.FromVirtualKey(KeyInterop.VirtualKeyFromKey(key));
            if (c is >= 0xE0 and <= 0xE7) pendingModifier = c; // chosen on release: Right Alt comes with a fake Ctrl
            else { pendingModifier = 0; Take(c); }
        };
        w.PreviewKeyUp += (_, _) =>
        {
            if (pendingModifier == 0) return;
            Take(pendingModifier);
            pendingModifier = 0;
        };
        ok.Click += (_, _) => w.DialogResult = true;
        return w.ShowDialog() == true && code is int picked ? (Layer(), picked) : null;
    }
}
