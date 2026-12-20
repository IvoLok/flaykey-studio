using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using KeyboardStudio.Controls;
using KeyboardStudio.Services;
using Sonix.Keyboard.Layout;

namespace KeyboardStudio.Pages;

public partial class PerKeyPage : UserControl
{
    private static readonly Dictionary<string, string> ShortNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Backspace"] = "Bksp", ["page up"] = "PgUp", ["page down"] = "PgDn", ["home"] = "Home", ["del"] = "Del",
        ["Ctrl_R"] = "Ctrl", ["Ctrl_L"] = "Ctrl", ["Shift_L"] = "Shift", ["Shift_R"] = "Shift", ["Alt_L"] = "Alt",
        ["Alt_R"] = "Alt", ["Win_L"] = "Win", ["Caps Lock"] = "Caps", ["Num Lock"] = "Num", ["Enter_R"] = "Ent",
    };

    private readonly List<(LayoutKey Def, Border View, TextBlock Label)> _keys = new();
    private readonly Dictionary<int, Color> _colors = new();
    private bool _painting;

    public PerKeyPage()
    {
        InitializeComponent();
        Brush.Color = Color.FromRgb(0xA6, 0x25, 0xF3);
        SecondColor.Color = Color.FromRgb(0x00, 0xE5, 0xFF);
        BrightnessSlider.Value = App.Device.PerKeyBrightness;
        foreach (var (led, hex) in App.Device.PerKeyColors)
            _colors[led] = ThemeManager.ParseColor(hex, Colors.Black);
        BuildKeys();
        RefreshLayouts();
        RefreshPalettes();
        // Brightness is part of the profile too: it shows live and counts as a change.
        BrightnessSlider.ValueChanged += (_, _) => { if (!_reloading) Persist(); };
        ProfileBox.Reloaded += Reload;
        // Back on the page: the profile may have been switched elsewhere meanwhile.
        IsVisibleChanged += (_, _) => { if (IsVisible) Reload(); };
    }

    private bool _reloading;

    /// <summary>Shows the per-key colors from the settings again (another profile, Undo).</summary>
    private void Reload()
    {
        _reloading = true;
        BrightnessSlider.Value = App.Device.PerKeyBrightness;
        _reloading = false;
        _colors.Clear();
        foreach (var (led, hex) in App.Device.PerKeyColors) _colors[led] = ThemeManager.ParseColor(hex, Colors.Black);
        Redraw();
        ProfileBox.Refresh();
    }

    private void BuildKeys()
    {
        var layout = KeyboardLayout.Load(App.Model);
        foreach (var k in layout.Keys)
        {
            var label = new TextBlock
            {
                Text = ShortNames.TryGetValue(k.Name, out var s) ? s : k.Name,
                FontSize = 9.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            var view = new Border
            {
                Width = k.W - 2, Height = k.H - 2, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1),
                // Shrinks long labels (Pause, Home, PgUp...) to fit narrow keys instead of cutting them off.
                Child = new Viewbox { Child = label, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(2, 1, 2, 1) },
                ToolTip = $"{k.Name}  (LED {k.Led})", Cursor = Cursors.Pen,
            };
            view.SetResourceReference(Border.BorderBrushProperty, "Line");
            Canvas.SetLeft(view, k.X + 1);
            Canvas.SetTop(view, k.Y + 1);
            KeyCanvas.Children.Add(view);
            _keys.Add((k, view, label));
            if (!_colors.ContainsKey(k.Led)) _colors[k.Led] = Color.FromRgb(0xA6, 0x25, 0xF3);
        }
        Redraw();
    }

    private void Redraw()
    {
        foreach (var (def, view, label) in _keys)
        {
            var c = _colors[def.Led];
            view.Background = new SolidColorBrush(c);
            double lum = (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255;
            label.Foreground = lum > 0.5 ? Brushes.Black : Brushes.White;
        }
    }

    private LayoutKey? HitTest(Point p) =>
        _keys.Select(k => k.Def).FirstOrDefault(k => p.X >= k.X && p.X < k.X + k.W && p.Y >= k.Y && p.Y < k.Y + k.H);

    private void PaintAt(Point p)
    {
        var key = HitTest(p);
        if (key is null) return;
        if (Eyedropper.IsChecked == true)
        {
            Brush.Color = _colors[key.Led];
            Eyedropper.IsChecked = false;
            _painting = false;
            return;
        }
        if (_colors[key.Led] == Brush.Color) return;
        _colors[key.Led] = Brush.Color;
        Redraw();
    }

    private void Canvas_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _painting = true;
        KeyCanvas.CaptureMouse();
        PaintAt(e.GetPosition(KeyCanvas));
    }

    private void Canvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (_painting) PaintAt(e.GetPosition(KeyCanvas));
    }

    private void Canvas_MouseUp(object sender, MouseButtonEventArgs e)
    {
        _painting = false;
        KeyCanvas.ReleaseMouseCapture();
        Persist();
    }

    private void Fill(Func<LayoutKey, Color> f)
    {
        foreach (var (def, _, _) in _keys) _colors[def.Led] = f(def);
        Redraw();
        Persist();
    }

    private void FillAll_Click(object sender, RoutedEventArgs e) => Fill(_ => Brush.Color);

    private void Clear_Click(object sender, RoutedEventArgs e) => Fill(_ => Colors.Black);

    private void RainbowX_Click(object sender, RoutedEventArgs e) =>
        Fill(k => ColorPicker.FromHsv((k.X + k.W / 2.0) / 800.0 * 330, 1, 1));

    private void RainbowY_Click(object sender, RoutedEventArgs e) =>
        Fill(k => ColorPicker.FromHsv((k.Y - 40) / 240.0 * 300, 1, 1));

    private void Gradient_Click(object sender, RoutedEventArgs e)
    {
        Color a = Brush.Color, b = SecondColor.Color;
        Fill(k =>
        {
            double t = Math.Clamp((k.X + k.W / 2.0 - 24) / 752.0, 0, 1);
            return Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
        });
    }

    private void Gaming_Click(object sender, RoutedEventArgs e)
    {
        // By HID code (layout names differ between keyboards): W A S D, arrows, Space, left Shift, left Ctrl, Esc.
        var hot = new HashSet<int> { 0x1A, 0x04, 0x16, 0x07, 0x52, 0x51, 0x50, 0x4F, 0x2C, 0xE1, 0xE0, 0x29 };
        Fill(k => hot.Contains(k.Code) ? Brush.Color : SecondColor.Color);
    }

    private void Persist()
    {
        App.Device.PerKeyColors = _colors.ToDictionary(kv => kv.Key, kv => $"#{kv.Value.R:X2}{kv.Value.G:X2}{kv.Value.B:X2}");
        App.Device.PerKeyBrightness = (int)BrightnessSlider.Value;
        // Painting means the backlight should show these colors rather than the effect.
        App.Device.ActiveLighting = LightingKind.PerKey;
        App.Device.Save();
        ProfileBox.Refresh();
    }

    // ------------------------------------------------------------------ saved layouts

    private static List<PerKeyPreset> Layouts => App.Device.PerKeyPresets;

    private Dictionary<int, string> CurrentHex() =>
        _colors.ToDictionary(kv => kv.Key, kv => $"#{kv.Value.R:X2}{kv.Value.G:X2}{kv.Value.B:X2}");

    private void RefreshLayouts()
    {
        LayoutPanel.Children.Clear();
        for (int i = 0; i < Layouts.Count; i++)
        {
            var layout = Layouts[i];
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            // Its most used colors, so layouts are easy to tell apart.
            foreach (var hex in layout.Colors.Values.GroupBy(h => h, StringComparer.OrdinalIgnoreCase)
                         .OrderByDescending(g => g.Count()).Take(5).Select(g => g.Key))
                content.Children.Add(new Border
                {
                    Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 0, 3, 0),
                    Background = new SolidColorBrush(ThemeManager.ParseColor(hex, Colors.Black)),
                });
            content.Children.Add(new TextBlock { Text = layout.Name, Margin = new Thickness(5, 0, 0, 0) });
            var btn = new Button
            {
                Content = content, Margin = new Thickness(0, 0, 8, 8),
                ToolTip = "Click to load these colors into your lighting profile (then Save). Right-click to update, rename or delete.",
            };
            System.Windows.Automation.AutomationProperties.SetAutomationId(btn, $"perkey-layout-{i}");
            System.Windows.Automation.AutomationProperties.SetName(btn, layout.Name);
            btn.Click += (_, _) => UseLayout(layout);

            var menu = new ContextMenu();
            var update = new MenuItem { Header = "Replace with the current colors" };
            update.Click += (_, _) => ReplaceLayout(layout, layout with { Colors = CurrentHex(), Brightness = (int)BrightnessSlider.Value });
            var rename = new MenuItem { Header = "Rename…" };
            rename.Click += (_, _) =>
            {
                var name = Prompt.Ask(Window.GetWindow(this), "Layout name", layout.Name)?.Trim();
                if (!string.IsNullOrEmpty(name)) ReplaceLayout(layout, layout with { Name = name });
            };
            var delete = new MenuItem { Header = "Delete" };
            delete.Click += (_, _) =>
            {
                Layouts.Remove(layout);
                App.Device.Save();
                RefreshLayouts();
            };
            menu.Items.Add(update);
            menu.Items.Add(rename);
            menu.Items.Add(new Separator());
            menu.Items.Add(delete);
            btn.ContextMenu = menu;
            LayoutPanel.Children.Add(btn);
        }
        NoLayouts.Visibility = Layouts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ReplaceLayout(PerKeyPreset old, PerKeyPreset updated)
    {
        int i = Layouts.IndexOf(old);
        if (i < 0) return;
        Layouts[i] = updated;
        App.Device.Save();
        RefreshLayouts();
        Status.Text = $"Saved \"{updated.Name}\".";
    }

    private void SaveLayout_Click(object sender, RoutedEventArgs e)
    {
        var name = Prompt.Ask(Window.GetWindow(this), "Name for these colors", $"Layout {Layouts.Count + 1}")?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        var layout = new PerKeyPreset(name, CurrentHex(), (int)BrightnessSlider.Value);
        var same = Layouts.FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase));
        if (same is not null)
        {
            if (MessageBox.Show(Window.GetWindow(this), $"There's already a layout called \"{same.Name}\". Replace it with the current colors?",
                    "KeyGlow Studio", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            ReplaceLayout(same, layout);
            return;
        }
        Layouts.Add(layout);
        App.Device.Save();
        RefreshLayouts();
        Status.Text = $"Saved the layout \"{name}\". Click it any time to load these colors again.";
    }

    /// <summary>Loads a saved layout into the lighting profile being edited (shown live; Save keeps it).</summary>
    private void UseLayout(PerKeyPreset layout)
    {
        foreach (var (def, _, _) in _keys)
            _colors[def.Led] = layout.Colors.TryGetValue(def.Led, out var hex) ? ThemeManager.ParseColor(hex, Colors.Black) : Colors.Black;
        _reloading = true;
        BrightnessSlider.Value = layout.Brightness;
        _reloading = false;
        Redraw();
        Persist();
        Status.Text = $"Loaded \"{layout.Name}\". Press Save to keep it in {(App.Device.ActiveLightingProfile is { } n ? $"\"{n}\"" : "your lighting")} and write it to the keyboard.";
    }

    // ------------------------------------------------------------------ color palettes

    private int _scatterSeed = Environment.TickCount;

    private IEnumerable<ColorPalette> AllPalettes => Palettes.BuiltIn.Concat(App.Device.CustomPalettes);

    private ColorPalette? Palette => (PaletteBox.SelectedItem as ComboBoxItem)?.Tag as ColorPalette;

    private void RefreshPalettes(string? select = null)
    {
        string? keep = select ?? Palette?.Name;
        PaletteBox.Items.Clear();
        foreach (var p in App.Device.CustomPalettes) PaletteBox.Items.Add(new ComboBoxItem { Content = $"{p.Name} (yours)", Tag = p });
        foreach (var p in Palettes.BuiltIn) PaletteBox.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p });
        PaletteBox.SelectedItem = PaletteBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => ((ColorPalette)i.Tag).Name == keep) ?? PaletteBox.Items[0];
    }

    private void Palette_Changed(object sender, SelectionChangedEventArgs e)
    {
        PaletteSwatches.Children.Clear();
        if (Palette is not { } p) return;
        foreach (var hex in p.Colors)
            PaletteSwatches.Children.Add(new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Margin = new Thickness(0, 0, 6, 0),
                Background = new SolidColorBrush(ThemeManager.ParseColor(hex, Colors.Black)), ToolTip = hex,
            });
        DeletePaletteButton.IsEnabled = App.Device.CustomPalettes.Contains(p);
    }

    private void Pattern_Click(object sender, RoutedEventArgs e)
    {
        if (Palette is not { } p || sender is not Button { Tag: string name }) return;
        var pattern = Enum.Parse<Palettes.Pattern>(name);
        if (pattern == Palettes.Pattern.Scatter) _scatterSeed++;
        var painted = Palettes.Paint(_keys.Select(k => k.Def).ToList(), p.Colors, pattern, _scatterSeed);
        Fill(k => painted.TryGetValue(k.Led, out var hex) ? ThemeManager.ParseColor(hex, Colors.Black) : Colors.Black);
        Status.Text = $"{p.Name}: {((Button)sender).Content}. Press Save to keep it.";
    }

    private void SavePalette_Click(object sender, RoutedEventArgs e)
    {
        var colors = Palettes.FromKeys(CurrentHex().Values);
        if (colors.Count == 0)
        {
            Status.Text = "The keyboard above is all black: paint some colors first.";
            return;
        }
        var name = Prompt.Ask(Window.GetWindow(this), "Name for the palette", $"My palette {App.Device.CustomPalettes.Count + 1}")?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        App.Device.CustomPalettes.RemoveAll(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        App.Device.CustomPalettes.Add(new ColorPalette(name, colors));
        App.Device.Save();
        RefreshPalettes(name);
        Status.Text = $"Saved the palette \"{name}\" ({colors.Count} colors, most used first: the first is the base, the second the accent).";
    }

    private void DeletePalette_Click(object sender, RoutedEventArgs e)
    {
        if (Palette is not { } p || !App.Device.CustomPalettes.Contains(p)) return;
        if (MessageBox.Show(Window.GetWindow(this), $"Delete the palette \"{p.Name}\"?", "KeyGlow Studio", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        App.Device.CustomPalettes.Remove(p);
        App.Device.Save();
        RefreshPalettes();
    }
}
