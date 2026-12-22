using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using KeyboardStudio.Controls;
using KeyboardStudio.Services.Layers;
using Sonix.Keyboard;
using Sonix.Keyboard.Layout;

namespace KeyboardStudio.Pages;

public partial class LayersPage
{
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
            ReachKeys.Children.Add(Chip(Words("Hold", cap(KeyLabel(code), true)), () => RemoveHoldKey(code), $"While you hold {KeyLabel(code)}, keys do their {name} jobs. Double tap it: {name} stays on; tap it once to go back. A single tap still types it."));
            ReachKeys.Children.Add(Chip(Words("Double tap", cap(KeyLabel(code), true), "to stay on it"), null, $"{name} stays on until you tap {KeyLabel(code)} once."));
        }
        if (S.UsesLayerKey && S.HoldLayer == _layer && S.Layers[0].Keys.GetValueOrDefault(S.LayerKey)?.HoldLayer != _layer)
        {
            holdKey = true;
            ReachKeys.Children.Add(Chip(Words("Hold", cap(KeyLabel(S.LayerKey), true)), null, "Your stay-on key (More options)."));
            ReachKeys.Children.Add(Chip(Words("Double tap", cap(KeyLabel(S.LayerKey), true), "to stay on it"), null, $"{name} stays on until you tap {KeyLabel(S.LayerKey)} once."));
        }
        if (S.UsesLayerKey)
            ReachKeys.Children.Add(Chip(Words("Tap", cap(KeyLabel(S.LayerKey)), "then", cap(_layer.ToString()), "to stay on it"), null, "The stay-on key (More options). Tap it once to go back."));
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
            Note($"{key} is your stay-on key. Set what holding it gives under More options, or under \"Lock a layer on\" pick \"Double tap only\" to use {key} here.");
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
        if (rest.HasNoJob) normal.Remove(code);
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
        string tap = k.TapAction is not null ? $"▶ {Services.AppActions.Describe(k.TapAction)}" : k.TapFlare is not null ? $"⚡ {Services.Live.FlareToggles.Names(k.TapFlare)}" : k.TapLayer is int l ? (l == 0 ? "→ Normal" : $"→ L{l}") : k.Tap?.Describe() ?? "";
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

}
