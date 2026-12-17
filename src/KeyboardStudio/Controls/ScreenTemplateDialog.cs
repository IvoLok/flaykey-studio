using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using KeyboardStudio.Pages;
using KeyboardStudio.Services;
using Sonix.Keyboard.Lcd;
using DColor = System.Drawing.Color;

namespace KeyboardStudio.Controls;

/// <summary>Dialogs that make a screen animation from text or pictures, with a live preview of the result.</summary>
public static class ScreenTemplateDialog
{
    /// <summary>A text banner; returns its name and frames, or null when cancelled.</summary>
    public static (string Name, ScreenTemplates.Result Frames)? Banner(Window? owner, LcdGeometry g)
    {
        var text = new TextBox { Text = "Hello!", AcceptsReturn = true, Height = 56, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        System.Windows.Automation.AutomationProperties.SetAutomationId(text, "banner-text");
        var scroll = Pill("Scroll across", "bannermode", true);
        var still = Pill("Stand still", "bannermode");
        var speed = new ComboBox { ItemsSource = new[] { "Slow", "Normal", "Fast" }, SelectedIndex = 1, MinWidth = 110 };
        var fore = new ColorButton { Color = Colors.White };
        var back = new ColorButton { Color = Colors.Black };

        var panel = Section();
        panel.Children.Add(Label("Text"));
        panel.Children.Add(text);
        panel.Children.Add(Row(new Thickness(0, 12, 0, 0), scroll, still));
        panel.Children.Add(Row(new Thickness(0, 10, 0, 0), Caption("Speed", 90), speed));
        panel.Children.Add(Row(new Thickness(0, 10, 0, 0), Caption("Text color", 90), fore));
        panel.Children.Add(Row(new Thickness(0, 8, 0, 0), Caption("Background", 90), back));

        var preview = new Preview();
        ScreenTemplates.Result? current = null;
        void Rebuild()
        {
            speed.IsEnabled = scroll.IsChecked == true;
            var spec = new BannerSpec(text.Text, Drawing(fore.Color), Drawing(back.Color), scroll.IsChecked == true, (BannerSpeed)speed.SelectedIndex);
            current?.Dispose();
            current = ScreenTemplates.Banner(spec, g);
            preview.Show(current);
        }
        var debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        debounce.Tick += (_, _) => { debounce.Stop(); Rebuild(); };
        void Later() { debounce.Stop(); debounce.Start(); }
        text.TextChanged += (_, _) => Later();
        scroll.Checked += (_, _) => Rebuild();
        still.Checked += (_, _) => Rebuild();
        speed.SelectionChanged += (_, _) => Rebuild();
        fore.ColorChanged += (_, _) => Later();
        back.ColorChanged += (_, _) => Later();
        Rebuild();

        bool ok = Show(owner, "Text banner", panel, preview, "Add to library", () => text.Text.Trim().Length > 0);
        debounce.Stop();
        preview.Stop();
        if (!ok)
        {
            current?.Dispose();
            return null;
        }
        Rebuild();
        string name = text.Text.Trim().ReplaceLineEndings(" ");
        return (name.Length > 40 ? name[..40] + "…" : name, current!);
    }

    /// <summary>A slideshow of pictures; returns its name and frames, or null when cancelled.</summary>
    public static (string Name, ScreenTemplates.Result Frames)? Slideshow(Window? owner, LcdGeometry g)
    {
        var files = new List<string>();
        var list = new ListBox { Height = 130, MinWidth = 300 };
        var add = new Button { Content = "Add pictures…", Margin = new Thickness(0, 0, 6, 0) };
        var up = new Button { Content = "▲", Margin = new Thickness(0, 0, 6, 0), MinWidth = 36 };
        var down = new Button { Content = "▼", Margin = new Thickness(0, 0, 6, 0), MinWidth = 36 };
        var remove = new Button { Content = "Remove" };
        var seconds = new LabeledSlider { Label = "Each picture", Minimum = 1, Maximum = 20, Integer = true, Format = "{0:0} s", Value = 3 };
        var fit = Pill("Whole picture", "slidefit", true);
        var fill = Pill("Fill the screen", "slidefit");
        var back = new ColorButton { Color = Colors.Black };
        var hint = Hint("");

        var panel = Section();
        panel.Children.Add(Label("Pictures, in order"));
        panel.Children.Add(list);
        panel.Children.Add(Row(new Thickness(0, 8, 0, 0), add, up, down, remove));
        seconds.Margin = new Thickness(0, 12, 0, 0);
        panel.Children.Add(seconds);
        panel.Children.Add(Row(new Thickness(0, 10, 0, 0), fit, fill));
        panel.Children.Add(Row(new Thickness(0, 8, 0, 0), Caption("Bars", 90), back));
        hint.Margin = new Thickness(0, 10, 0, 0);
        panel.Children.Add(hint);

        var preview = new Preview();
        ScreenTemplates.Result? current = null;
        void Rebuild()
        {
            int sel = list.SelectedIndex;
            list.Items.Clear();
            foreach (var f in files) list.Items.Add(Path.GetFileName(f));
            list.SelectedIndex = Math.Min(sel, files.Count - 1);
            double s = seconds.Value;
            hint.Text = files.Count == 0
                ? $"The screen holds up to {g.MaxFrames} frames: about {g.MaxFrames * ScreenTemplates.SlideFrameMs / 1000} s of slideshow in all."
                : files.Count == 1 ? "One picture: it stays on the screen."
                : $"{files.Count} pictures × {s:0} s = {files.Count * s:0} s, then it starts over." +
                  (ScreenTemplates.MaxSecondsEach(files.Count, g) < seconds.Maximum ? $" Up to {ScreenTemplates.MaxSecondsEach(files.Count, g):0.#} s each fits." : "");
            current?.Dispose();
            current = null;
            try
            {
                if (files.Count > 0)
                    current = ScreenTemplates.Slideshow(files, s, fill.IsChecked == true, Drawing(back.Color), g);
            }
            catch (Exception ex) when (ex is OutOfMemoryException or IOException or ArgumentException)
            {
                // Image.FromFile throws OutOfMemoryException for files that aren't pictures.
                hint.Text = "One of the files couldn't be read as a picture. Remove it and try again.";
            }
            if (current?.Note is { } note) hint.Text += " " + note;
            preview.Show(current);
        }
        add.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp|All files|*.*", Multiselect = true, Title = "Pictures for the slideshow",
            };
            if (dlg.ShowDialog(owner) != true) return;
            files.AddRange(dlg.FileNames);
            Rebuild();
        };
        void Move(int by)
        {
            int i = list.SelectedIndex, j = i + by;
            if (i < 0 || j < 0 || j >= files.Count) return;
            (files[i], files[j]) = (files[j], files[i]);
            list.SelectedIndex = j;
            Rebuild();
        }
        up.Click += (_, _) => Move(-1);
        down.Click += (_, _) => Move(1);
        remove.Click += (_, _) =>
        {
            if (list.SelectedIndex < 0) return;
            files.RemoveAt(list.SelectedIndex);
            Rebuild();
        };
        seconds.ValueChanged += (_, _) => Rebuild();
        fit.Checked += (_, _) => Rebuild();
        fill.Checked += (_, _) => Rebuild();
        back.ColorChanged += (_, _) => Rebuild();
        Rebuild();

        bool ok = Show(owner, "Slideshow", panel, preview, "Add to library", () => current is { Frames.Count: > 0 });
        preview.Stop();
        if (!ok || current is null)
        {
            current?.Dispose();
            return null;
        }
        int shown = Math.Min(files.Count, g.MaxFrames / ScreenTemplates.SlideFrames(1, seconds.Value));
        return ($"Slideshow, {shown} picture{(shown == 1 ? "" : "s")}", current);
    }

    /// <summary>Plays the frames at their own timing, at 1.5× the screen's size.</summary>
    private sealed class Preview : Border
    {
        private readonly Image _image = new() { Width = 360, Height = 202.5, Stretch = Stretch.Fill };
        private readonly TextBlock _note = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 360, Margin = new Thickness(0, 8, 0, 0), FontSize = 12 };
        private readonly DispatcherTimer _timer = new();
        private List<ImageSource> _frames = [];
        private List<int> _delays = [];
        private int _index;

        public Preview()
        {
            RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
            var screen = new Border { Child = _image, Background = Brushes.Black, CornerRadius = new CornerRadius(6), ClipToBounds = true };
            var stack = new StackPanel();
            stack.Children.Add(Label("Preview"));
            stack.Children.Add(screen);
            stack.Children.Add(_note);
            _note.SetResourceReference(TextBlock.ForegroundProperty, "Fg1");
            Child = stack;
            Margin = new Thickness(24, 0, 0, 0);
            _timer.Tick += (_, _) => Next();
        }

        public void Show(ScreenTemplates.Result? r)
        {
            _timer.Stop();
            _frames = r?.Frames.Select(f => (ImageSource)ScreenPage.FromBitmap(f.Image)).ToList() ?? [];
            _delays = r?.Frames.Select(f => f.DelayMs).ToList() ?? [];
            _note.Text = r is null ? "" : $"{r.Frames.Count} frame{(r.Frames.Count == 1 ? "" : "s")}, {r.Frames.Sum(f => f.DelayMs) / 1000.0:0.#} s per loop.";
            _index = -1;
            Next();
        }

        private void Next()
        {
            _timer.Stop();
            if (_frames.Count == 0)
            {
                _image.Source = null;
                return;
            }
            _index = (_index + 1) % _frames.Count;
            _image.Source = _frames[_index];
            if (_frames.Count == 1) return;
            _timer.Interval = TimeSpan.FromMilliseconds(Math.Max(20, _delays[_index]));
            _timer.Start();
        }

        public void Stop() => _timer.Stop();
    }

    private static bool Show(Window? owner, string title, UIElement form, UIElement preview, string okText, Func<bool> canOk)
    {
        var ok = new Button { Content = okText, IsDefault = true, Style = (Style)Application.Current.FindResource("Primary"), Margin = new Thickness(8, 0, 0, 0), MinWidth = 110 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        System.Windows.Automation.AutomationProperties.SetAutomationId(ok, "template-ok");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);

        var body = new StackPanel { Orientation = Orientation.Horizontal };
        body.Children.Add(form);
        body.Children.Add(preview);
        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 15, Margin = new Thickness(0, 0, 0, 4) });
        var sub = Hint("Makes a new library entry. You can adjust it and add a text overlay like any other, then upload it.");
        sub.Margin = new Thickness(0, 0, 0, 14);
        root.Children.Add(sub);
        root.Children.Add(body);
        root.Children.Add(buttons);

        var w = new Window
        {
            Title = "Keyboard Studio", Content = root, Owner = owner, SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        w.SetResourceReference(Window.BackgroundProperty, "Bg1");
        w.SetResourceReference(Window.ForegroundProperty, "Fg0");
        w.FontFamily = (FontFamily)Application.Current.FindResource("UiFont");
        w.SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(w, App.Settings.Theme != "Light");
        ok.Click += (_, _) =>
        {
            if (canOk()) w.DialogResult = true;
        };
        return w.ShowDialog() == true;
    }

    private static StackPanel Section() => new() { Width = 320 };

    private static RadioButton Pill(string text, string group, bool on = false) => new()
    {
        Content = text, GroupName = group, IsChecked = on, Margin = new Thickness(0, 0, 6, 0),
        Style = (Style)Application.Current.FindResource("Segment"),
    };

    private static TextBlock Label(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) };

    private static TextBlock Caption(string text, double width)
    {
        var t = new TextBlock { Text = text, Width = width, VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Fg1");
        return t;
    }

    private static TextBlock Hint(string text)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 720, FontSize = 12 };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Fg1");
        return t;
    }

    private static StackPanel Row(Thickness margin, params UIElement[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = margin };
        foreach (var c in children) row.Children.Add(c);
        return row;
    }

    private static DColor Drawing(Color c) => DColor.FromArgb(c.A, c.R, c.G, c.B);
}
