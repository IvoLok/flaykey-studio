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

    /// <summary>The layout position drawn at the canvas's top left corner.</summary>
    private Point _origin;
    private static readonly Color DefaultColor = Color.FromRgb(0xA6, 0x25, 0xF3);

    private bool _reloading;

    /// <summary>Shows the per-key colors from the settings again (another profile, Undo).</summary>
    private void Reload()
    {
        _reloading = true;
        BrightnessSlider.Value = App.Device.PerKeyBrightness;
        _reloading = false;
        _colors.Clear();
        foreach (var (led, hex) in App.Device.PerKeyColors) _colors[led] = ThemeManager.ParseColor(hex, Colors.Black);
        // Keys without a saved color (a fresh install has none yet) keep the default, as when the page was built.
        foreach (var (def, _, _) in _keys) _colors.TryAdd(def.Led, DefaultColor);
        Redraw();
        ProfileBox.Refresh();
    }

    private void BuildKeys()
    {
        var layout = KeyboardLayout.Load(App.Model);
        // Cropped to the keys and drawn as wide as every other keyboard picture (see KeyboardView), so keys look the same on
        // every page. Positions on the canvas are layout positions minus _origin.
        const int pad = 6;
        _origin = new Point(layout.Keys.Min(k => k.X) - pad, layout.Keys.Min(k => k.Y) - pad);
        KeyCanvas.Width = layout.Keys.Max(k => k.X + k.W) + pad - _origin.X;
        KeyCanvas.Height = layout.Keys.Max(k => k.Y + k.H) + pad - _origin.Y;
        KeyArea.MaxWidth = Controls.KeyboardView.BoardWidth;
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
            Canvas.SetLeft(view, k.X - _origin.X + 1);
            Canvas.SetTop(view, k.Y - _origin.Y + 1);
            KeyCanvas.Children.Add(view);
            _keys.Add((k, view, label));
            _colors.TryAdd(k.Led, DefaultColor);
        }
        Redraw();
    }

    private void Redraw()
    {
        foreach (var (def, view, label) in _keys)
        {
            var c = _colors.GetValueOrDefault(def.Led, DefaultColor);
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
            Brush.Color = _colors.GetValueOrDefault(key.Led, DefaultColor);
            Eyedropper.IsChecked = false;
            _painting = false;
            return;
        }
        if (_colors.GetValueOrDefault(key.Led, DefaultColor) == Brush.Color) return;
        _colors[key.Led] = Brush.Color;
        Redraw();
    }

    private void Canvas_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _painting = true;
        KeyCanvas.CaptureMouse();
        PaintAt(e.GetPosition(KeyCanvas) + (Vector)_origin);
    }

    private void Canvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (_painting) PaintAt(e.GetPosition(KeyCanvas) + (Vector)_origin);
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
    private bool _layoutsLoading;

    private Dictionary<int, string> CurrentHex() =>
        _colors.ToDictionary(kv => kv.Key, kv => $"#{kv.Value.R:X2}{kv.Value.G:X2}{kv.Value.B:X2}");

    private PerKeyPreset? SelectedLayout => (LayoutBox.SelectedItem as ComboBoxItem)?.Tag as PerKeyPreset;

    private void RefreshLayouts(string? select = null)
    {
        _layoutsLoading = true;
        LayoutBox.Items.Clear();
        LayoutBox.Items.Add(new ComboBoxItem { Content = Layouts.Count == 0 ? "(none saved yet)" : "(pick one to load)", Tag = null });
        foreach (var l in Layouts) LayoutBox.Items.Add(new ComboBoxItem { Content = l.Name, Tag = l });
        LayoutBox.SelectedItem = LayoutBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (i.Tag as PerKeyPreset)?.Name == select) ?? LayoutBox.Items[0];
        LayoutMenuButton.IsEnabled = SelectedLayout is not null;
        _layoutsLoading = false;
        // Layouts are zone shapes too.
        if (ZoneStyleBox.Items.Count > 0) RefreshZoneStyles();
    }

    private void Layout_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_layoutsLoading) return;
        LayoutMenuButton.IsEnabled = SelectedLayout is not null;
        if (SelectedLayout is { } layout) UseLayout(layout);
    }

    private void LayoutMenu_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedLayout is not { } layout) return;
        var menu = new ContextMenu { PlacementTarget = LayoutMenuButton };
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
            Status.Text = $"Deleted the layout \"{layout.Name}\".";
        };
        menu.Items.Add(update);
        menu.Items.Add(rename);
        menu.Items.Add(new Separator());
        menu.Items.Add(delete);
        menu.IsOpen = true;
    }

    private void ReplaceLayout(PerKeyPreset old, PerKeyPreset updated)
    {
        int i = Layouts.IndexOf(old);
        if (i < 0) return;
        Layouts[i] = updated;
        App.Device.Save();
        RefreshLayouts(updated.Name);
        Status.Text = $"Saved \"{updated.Name}\".";
    }

    private void SaveLayout_Click(object sender, RoutedEventArgs e)
    {
        var name = Prompt.Ask(Window.GetWindow(this), "Name for this layout", $"Layout {Layouts.Count + 1}")?.Trim();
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
        RefreshLayouts(name);
        Status.Text = $"Saved the layout \"{name}\". Pick it under Layouts any time to load these colors again.";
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

    // ------------------------------------------------------------------ fill & palettes

    private int _scatterSeed = Environment.TickCount;

    /// <summary>The colors of the picked palette, in the order you put them (swaps change this copy).</summary>
    private List<string> _working = new();

    /// <summary>The swatch clicked first, waiting for the one to swap with.</summary>
    private int _swapFrom = -1;

    private static readonly ColorPalette BrushPalette = new("Brush + 2nd color", []);

    private ColorPalette? Palette => (PaletteBox.SelectedItem as ComboBoxItem)?.Tag as ColorPalette;

    private Palettes.ZoneStyle ZoneStyle => ZoneStyleBox.SelectedItem is ComboBoxItem { Tag: Palettes.ZoneStyle z } ? z : Palettes.ZoneStyle.Classic;

    /// <summary>A saved layout picked as the zone style: each group of same-colored keys in it is one zone.</summary>
    private (Dictionary<int, int> ZoneOf, List<string> Names)? LayoutZones =>
        ZoneStyleBox.SelectedItem is ComboBoxItem { Tag: PerKeyPreset layout }
            ? Palettes.ZonesFromLayout(_keys.Select(k => k.Def).ToList(), layout.Colors)
            : null;

    /// <summary>The built-in zone styles, then one per saved layout ("Like: name").</summary>
    private void RefreshZoneStyles()
    {
        object? keep = (ZoneStyleBox.SelectedItem as ComboBoxItem)?.Tag;
        string? keepLayout = (keep as PerKeyPreset)?.Name;
        ZoneStyleBox.Items.Clear();
        foreach (var (style, name) in Palettes.ZoneStyles) ZoneStyleBox.Items.Add(new ComboBoxItem { Content = name, Tag = style });
        foreach (var l in Layouts) ZoneStyleBox.Items.Add(new ComboBoxItem { Content = $"Like: {l.Name}", Tag = l, ToolTip = "Zones shaped like this saved layout: keys of one color are one zone" });
        ZoneStyleBox.SelectedItem = ZoneStyleBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i =>
            keepLayout is not null ? (i.Tag as PerKeyPreset)?.Name == keepLayout : Equals(i.Tag, keep)) ?? ZoneStyleBox.Items[0];
    }

    private void RefreshPalettes(string? select = null)
    {
        if (ZoneStyleBox.Items.Count == 0) RefreshZoneStyles();
        string? keep = select ?? Palette?.Name;
        PaletteBox.Items.Clear();
        PaletteBox.Items.Add(new ComboBoxItem { Content = BrushPalette.Name, Tag = BrushPalette });
        PaletteBox.Items.Add(new ComboBoxItem { Content = Palettes.Rainbow.Name, Tag = Palettes.Rainbow });
        foreach (var p in App.Device.CustomPalettes) PaletteBox.Items.Add(new ComboBoxItem { Content = $"{p.Name} (yours)", Tag = p });
        foreach (var p in Palettes.BuiltIn) PaletteBox.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p });
        PaletteBox.SelectedItem = PaletteBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => ((ColorPalette)i.Tag).Name == keep) ?? PaletteBox.Items[0];
    }

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private void Palette_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (Palette is not { } p) return;
        _working = p == BrushPalette ? [Hex(Brush.Color), Hex(SecondColor.Color)] : [.. p.Colors];
        _swapFrom = -1;
        DeletePaletteButton.Visibility = App.Device.CustomPalettes.Contains(p) ? Visibility.Visible : Visibility.Collapsed;
        SecondColorRow.Visibility = p == BrushPalette ? Visibility.Visible : Visibility.Collapsed;
        ShowSwatches();
    }

    private void ZoneStyle_Changed(object sender, SelectionChangedEventArgs e) => ShowSwatches();

    /// <summary>The palette's colors; under each, the zones it paints in the chosen zone style. Click two to swap them.</summary>
    private void ShowSwatches()
    {
        PaletteSwatches.Children.Clear();
        if (_working.Count == 0) return;
        var zones = LayoutZones?.Names ?? (IReadOnlyList<string>)Palettes.ZoneNames(ZoneStyle);
        for (int i = 0; i < _working.Count; i++)
        {
            int at = i;
            var label = string.Join(", ", zones.Where((_, z) => z % _working.Count == at));
            var swatch = new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(13), HorizontalAlignment = HorizontalAlignment.Center,
                Background = new SolidColorBrush(ThemeManager.ParseColor(_working[i], Colors.Black)),
                BorderThickness = new Thickness(_swapFrom == i ? 3 : 1),
            };
            swatch.SetResourceReference(Border.BorderBrushProperty, _swapFrom == i ? "Accent" : "Line");
            var cell = new StackPanel { Width = 74, Margin = new Thickness(0, 0, 4, 4), Cursor = Cursors.Hand, ToolTip = $"{_working[i]}: click, then another color to swap them" };
            cell.Children.Add(swatch);
            cell.Children.Add(new TextBlock { Text = i == 0 ? (label.Length > 0 ? label : "base") : label.Length > 0 ? label : i == 1 ? "accent" : "", FontSize = 10.5, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Opacity = 0.75, Margin = new Thickness(0, 3, 0, 0) });
            cell.MouseLeftButtonUp += (_, _) => SwatchClicked(at);
            PaletteSwatches.Children.Add(cell);
        }
    }

    private void SwatchClicked(int i)
    {
        if (_swapFrom < 0 || _swapFrom == i)
        {
            _swapFrom = _swapFrom == i ? -1 : i;
            ShowSwatches();
            return;
        }
        (_working[_swapFrom], _working[i]) = (_working[i], _working[_swapFrom]);
        _swapFrom = -1;
        // Your own palettes keep the new order; the built-in ones only for now.
        if (Palette is { } p && App.Device.CustomPalettes.IndexOf(p) is var c and >= 0)
        {
            App.Device.CustomPalettes[c] = p with { Colors = [.. _working] };
            App.Device.Save();
            RefreshPalettes(p.Name);
            Status.Text = $"Swapped two colors in \"{p.Name}\".";
        }
        else ShowSwatches();
    }

    private void Pattern_Click(object sender, RoutedEventArgs e)
    {
        if (Palette is not { } p || sender is not Button { Tag: string name }) return;
        if (p == BrushPalette && _working.Count == 2 && _swapFrom < 0)
            _working = [Hex(Brush.Color), Hex(SecondColor.Color)]; // the pickers may have changed meanwhile
        var pattern = Enum.Parse<Palettes.Pattern>(name);
        if (pattern == Palettes.Pattern.Scatter) _scatterSeed++;
        var painted = Palettes.Paint(_keys.Select(k => k.Def).ToList(), _working, pattern, _scatterSeed, ZoneStyle, LayoutZones?.ZoneOf);
        Fill(k => painted.TryGetValue(k.Led, out var hex) ? ThemeManager.ParseColor(hex, Colors.Black) : Colors.Black);
        ShowSwatches();
        Status.Text = $"{p.Name}: {((Button)sender).Content}. Press Save to keep it.";
    }

    private void SavePalette_Click(object sender, RoutedEventArgs e)
    {
        var colors = Palettes.FromKeys(_keys.Select(k => k.Def).ToList(), CurrentHex());
        if (colors.Count == 0)
        {
            Status.Text = "The keyboard is all black: paint some colors first.";
            return;
        }
        var name = Prompt.Ask(Window.GetWindow(this), "Name for the palette", $"My palette {App.Device.CustomPalettes.Count + 1}")?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        App.Device.CustomPalettes.RemoveAll(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        App.Device.CustomPalettes.Add(new ColorPalette(name, colors));
        App.Device.Save();
        RefreshPalettes(name);
        Status.Text = $"Saved the palette \"{name}\": one color per zone, so Zones (Classic) paints them back where they were.";
    }

    private void DeletePalette_Click(object sender, RoutedEventArgs e)
    {
        if (Palette is not { } p || !App.Device.CustomPalettes.Contains(p)) return;
        if (MessageBox.Show(Window.GetWindow(this), $"Delete the palette \"{p.Name}\"?", "KeyGlow Studio", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        App.Device.CustomPalettes.Remove(p);
        App.Device.Save();
        RefreshPalettes();
    }

    /// <summary>Shown as a tab of the Lighting page, under its title.</summary>
    public void HideTitle() => Title.Visibility = Visibility.Collapsed;
}
