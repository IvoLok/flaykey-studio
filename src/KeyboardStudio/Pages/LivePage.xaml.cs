using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using KeyboardStudio.Services;
using KeyboardStudio.Controls;
using KeyboardStudio.Services.Live;

namespace KeyboardStudio.Pages;

public partial class LivePage : UserControl
{
    private static readonly (LiveEffect Effect, string Name)[] Effects =
    [
        (LiveEffect.Music, "Music visualizer"),
        (LiveEffect.RainbowWave, "Rainbow wave"),
        (LiveEffect.Breathing, "Breathing"),
        (LiveEffect.Starlight, "Starlight"),
        (LiveEffect.Ripples, "Ripples"),
        (LiveEffect.CpuLoad, "CPU load"),
        (LiveEffect.Ambient, "Screen glow"),
        (LiveEffect.TypingGlow, "Typing: glow"),
        (LiveEffect.TypingRipple, "Typing: ripples"),
        (LiveEffect.TypingSplash, "Typing: color splash"),
        (LiveEffect.TypingSpeed, "Typing speed"),
        (LiveEffect.TypingHeat, "Typing heat"),
    ];

    private readonly DeviceContext _device = App.ActiveDevice;
    private readonly LiveEngine? _engine;
    private readonly DispatcherTimer _ui = new() { Interval = TimeSpan.FromMilliseconds(66) };
    private readonly object _frameLock = new();
    private IReadOnlyDictionary<int, (byte R, byte G, byte B)>? _frame;
    private string _status = "";
    private bool _frameChanged;
    private bool _loading = true;

    public LivePage()
    {
        InitializeComponent();
        _engine = _device.Live;
        if (_engine is null)
        {
            Unsupported.Text = $"The {_device.Model.Name} isn't supported yet: the live-lighting command has only been traced and tested in the AULA F108 Pro's driver.";
            Unsupported.Visibility = Visibility.Visible;
            Body.IsEnabled = false;
            Body.Opacity = 0.5;
            _loading = false;
            return;
        }

        var s = _device.Settings.Live;
        var effect = s.Effect == LiveEffect.Off ? LiveEffect.Music : s.Effect;
        foreach (var (e, name) in Effects)
        {
            var rb = new RadioButton { Content = name, Tag = e, GroupName = "live-effect", Style = (Style)FindResource("Segment"), IsChecked = e == effect };
            System.Windows.Automation.AutomationProperties.SetAutomationId(rb, $"live-{e}");
            rb.Checked += Setting_Changed;
            EffectPanel.Children.Add(rb);
        }
        foreach (var (style, name) in new[] { (MusicStyle.Bars, "Bars"), (MusicStyle.Pulse, "Pulse"), (MusicStyle.Color, "Color"), (MusicStyle.BarsColor, "Bars + color") })
        {
            var rb = new RadioButton { Content = name, Tag = style, GroupName = "live-style", Style = (Style)FindResource("Segment"), IsChecked = style == s.Style };
            rb.Checked += Setting_Changed;
            StylePanel.Children.Add(rb);
        }
        SpeedSlider.Value = s.Speed;
        BrightnessSlider.Value = s.Brightness;
        SensitivitySlider.Value = s.Sensitivity;
        Color1.Color = ThemeManager.ParseColor(s.Color1, Colors.Cyan);
        Color2.Color = ThemeManager.ParseColor(s.Color2, Colors.MediumPurple);
        StartWithAppBox.IsChecked = s.StartWithApp;
        OnlyPlayingBox.IsChecked = s.OnlyWhenPlaying;
        MicBox.IsChecked = s.MicMuteAlert;
        VolumeBox.IsChecked = s.VolumeAlert;
        CapsBox.IsChecked = s.CapsLockAlert;
        RemapBox.IsChecked = s.RemapHighlight;
        AttentionBox.IsChecked = s.AttentionAlert;
        DiscordSoundBox.IsChecked = s.DiscordSoundAlert;
        ShortcutBox.IsChecked = s.ShortcutHelper;
        LanguageBox.IsChecked = s.LanguageAlert;
        ClipboardBox.IsChecked = s.ClipboardAlert;
        NumLockBox.IsChecked = s.NumLockAlert;
        StatsPadBox.IsChecked = s.StatsPad;
        CpuSensorBox.IsChecked = s.CpuSensorAlert;
        VoltLimitSlider.Value = s.VoltLimit;
        TempLimitSlider.Value = s.TempLimit;
        StatsLowColorButton.Color = ThemeManager.ParseColor(s.StatsLowColor, Colors.LimeGreen);
        StatsHighColorButton.Color = ThemeManager.ParseColor(s.StatsHighColor, Colors.Red);
        LockedBox.IsChecked = s.LockedGlow;
        FillLanguages(s.MainLanguage);
        ShortcutColorButton.Color = ThemeManager.ParseColor(s.ShortcutColor, Colors.LightGreen);
        HeldColorButton.Color = ThemeManager.ParseColor(s.HeldKeyColor, Colors.White);
        ShortcutDimSlider.Value = s.ShortcutDim;
        ClipboardColorButton.Color = ThemeManager.ParseColor(s.ClipboardColor, Colors.LimeGreen);
        NumLockColorButton.Color = ThemeManager.ParseColor(s.NumLockColor, Colors.Orange);
        LockedSlider.Value = s.LockedLevel;
        TimerSlider.Value = 25;
        TimerBarBox.IsChecked = s.TimerBar;
        TimerColorButton.Color = ThemeManager.ParseColor(s.TimerColor, Colors.Orange);
        TimerFlashColorButton.Color = ThemeManager.ParseColor(s.TimerFlashColor, Colors.White);
        SteamBox.IsChecked = s.SteamDownloadBar;
        SteamColorButton.Color = ThemeManager.ParseColor(s.SteamColor, Colors.SkyBlue);
        SteamDoneColorButton.Color = ThemeManager.ParseColor(s.SteamDoneColor, Colors.LimeGreen);
        _loading = false;
        UpdateControls();

        _ui.Tick += (_, _) => Tick();
        // The engine raises frames on its own thread 25 times a second; the page only picks up the latest.
        Loaded += (_, _) => { _engine.Frame += OnFrame; _ui.Start(); };
        Unloaded += (_, _) => { _engine.Frame -= OnFrame; _ui.Stop(); };
    }

    private void OnFrame(IReadOnlyDictionary<int, (byte R, byte G, byte B)>? frame, string status)
    {
        lock (_frameLock)
        {
            _frameChanged |= frame is not null || _frame is not null;
            _frame = frame;
            _status = status;
        }
    }

    private void Tick()
    {
        IReadOnlyDictionary<int, (byte R, byte G, byte B)>? frame;
        string status;
        bool changed;
        lock (_frameLock)
        {
            (frame, status, changed) = (_frame, _status, _frameChanged);
            _frameChanged = false;
        }
        if (changed) Preview.SetColors(frame);
        Status.Text = status;
        StatusDot.SetResourceReference(Shape.FillProperty, frame is null ? "Fg2" : status.StartsWith("Playing") || status.StartsWith("Showing") ? "Good" : "Warn");
        PlayButton.Content = _engine!.EffectOn ? "Stop" : "Start";
        if (_engine.TimerEnd is { } end)
        {
            var left = end - DateTime.Now;
            TimerText.Text = $"Flashing in {(int)left.TotalMinutes}:{left.Seconds:00}";
            TimerButton.Content = "Cancel timer";
        }
        else
        {
            TimerText.Text = "";
            TimerButton.Content = "Start timer";
        }
        SteamText.Text = _engine.SteamNow is { } dl ? $"Downloading {dl.Name}: {dl.Progress:P0}" : "No Steam download running right now.";
        if (CpuSensorBox.IsChecked == true && DateTime.Now >= _sensorNext)
        {
            _sensorNext = DateTime.Now.AddSeconds(1);
            ShowSensorStatus();
        }
    }

    private DateTime _sensorNext = DateTime.MinValue;
    private string? _hwInfoExe;
    private bool _hwInfoLooked;

    /// <summary>What HWiNFO is doing and the latest readings, with the button that helps next.</summary>
    private void ShowSensorStatus()
    {
        HwInfoMonitor.Want();
        if (!_hwInfoLooked)
        {
            _hwInfoExe = HwInfo.Exe();
            _hwInfoLooked = true;
        }
        bool running = HwInfo.Running();
        bool configured = _hwInfoExe is not null && HwInfo.SharingConfigured(_hwInfoExe);
        var latest = HwInfoMonitor.Latest;
        SensorSetupButton.Visibility = _hwInfoExe is not null && !configured ? Visibility.Visible : Visibility.Collapsed;
        SensorStartButton.Visibility = _hwInfoExe is not null && configured && !running ? Visibility.Visible : Visibility.Collapsed;
        if (_hwInfoExe is null)
        {
            SensorStatus.Text = "HWiNFO64 isn't installed. It's free from hwinfo.com; install it, then come back here.";
            return;
        }
        if (latest is { } s && (s.Temperature is not null || s.Voltage is not null))
        {
            string temp = s.Temperature is { } t ? $"{t.Value:0} °C ({t.Label})" : "no temperature";
            string volt = s.Voltage is { } v ? $"{v.Value:0.000} V ({v.Label}{(v.Label.Contains("VID") ? ", what the CPU asks for" : "")})" : "no voltage";
            SensorStatus.Text = $"Now: {temp}, {volt}.";
            return;
        }
        SensorStatus.Text = !configured
            ? "HWiNFO needs its sharing switched on. Set up HWiNFO does that (Windows asks for permission once), then starts it."
            : !running ? "HWiNFO isn't running. Start it (Windows asks for permission), or turn on Auto Start in HWiNFO's settings."
            : "HWiNFO is running but not sharing. Its free version stops sharing after 12 hours: close and start HWiNFO again.";
    }

    private void SensorSetup_Click(object sender, RoutedEventArgs e)
    {
        SensorStatus.Text = HwInfo.StartSetup()
            ? "Setting up HWiNFO… it opens in a moment. The readings show here once it's sharing."
            : "Setup was cancelled (Windows asked for permission and it wasn't given).";
        _sensorNext = DateTime.Now.AddSeconds(4);
    }

    private void SensorStart_Click(object sender, RoutedEventArgs e)
    {
        SensorStatus.Text = HwInfo.Start() ? "Starting HWiNFO… the readings show here in a few seconds." : "HWiNFO didn't start.";
        _sensorNext = DateTime.Now.AddSeconds(4);
    }

    private void SensorTest_Click(object sender, RoutedEventArgs e) => _engine?.TestSensorWarning();
    private LiveSettings Read() => _device.Settings.Live with
    {
        Effect = EffectPanel.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true)?.Tag as LiveEffect? ?? LiveEffect.Music,
        Style = StylePanel.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true)?.Tag as MusicStyle? ?? MusicStyle.Bars,
        Speed = (int)SpeedSlider.Value,
        Brightness = (int)BrightnessSlider.Value,
        Sensitivity = (int)SensitivitySlider.Value,
        Color1 = Hex(Color1.Color),
        Color2 = Hex(Color2.Color),
        StartWithApp = StartWithAppBox.IsChecked == true,
        OnlyWhenPlaying = OnlyPlayingBox.IsChecked == true,
        MicMuteAlert = MicBox.IsChecked == true,
        VolumeAlert = VolumeBox.IsChecked == true,
        CapsLockAlert = CapsBox.IsChecked == true,
        RemapHighlight = RemapBox.IsChecked == true,
        AttentionAlert = AttentionBox.IsChecked == true,
        DiscordSoundAlert = DiscordSoundBox.IsChecked == true,
        ShortcutHelper = ShortcutBox.IsChecked == true,
        LanguageAlert = LanguageBox.IsChecked == true,
        MainLanguage = (LanguageCombo.SelectedItem as LanguageChoice)?.Culture,
        ClipboardAlert = ClipboardBox.IsChecked == true,
        NumLockAlert = NumLockBox.IsChecked == true,
        StatsPad = StatsPadBox.IsChecked == true,
        CpuSensorAlert = CpuSensorBox.IsChecked == true,
        VoltLimit = Math.Round(VoltLimitSlider.Value, 2),
        TempLimit = (int)TempLimitSlider.Value,
        StatsLowColor = Hex(StatsLowColorButton.Color),
        StatsHighColor = Hex(StatsHighColorButton.Color),
        LockedGlow = LockedBox.IsChecked == true,
        ShortcutColor = Hex(ShortcutColorButton.Color),
        HeldKeyColor = Hex(HeldColorButton.Color),
        ShortcutDim = (int)ShortcutDimSlider.Value,
        ClipboardColor = Hex(ClipboardColorButton.Color),
        NumLockColor = Hex(NumLockColorButton.Color),
        LockedLevel = (int)LockedSlider.Value,
        TimerBar = TimerBarBox.IsChecked == true,
        TimerColor = Hex(TimerColorButton.Color),
        TimerFlashColor = Hex(TimerFlashColorButton.Color),
        SteamDownloadBar = SteamBox.IsChecked == true,
        SteamColor = Hex(SteamColorButton.Color),
        SteamDoneColor = Hex(SteamDoneColorButton.Color),
    };

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private void Setting_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || _engine is null) return;
        var s = Read();
        _device.Settings.Live = s;
        _device.Settings.Save();
        _engine.Settings = s;
        UpdateControls();
    }

    /// <summary>Shows only the controls the chosen effect uses.</summary>
    private void UpdateControls()
    {
        var s = Read();
        bool music = s.Effect == LiveEffect.Music;
        MusicOptions.Visibility = music ? Visibility.Visible : Visibility.Collapsed;
        bool cpu = s.Effect == LiveEffect.CpuLoad;
        bool typingSpeed = s.Effect == LiveEffect.TypingSpeed;
        string? hint = s.Effect switch
        {
            LiveEffect.CpuLoad => "A meter of how busy your PC is: keys light up from the left as the load goes up, from the idle color to the busy color. 10% lights about a third of the keyboard.",
            LiveEffect.Ambient => "The keyboard shows a blurred copy of your main screen: top rows the top of the screen, left keys its left side. Speed sets how quickly it follows. Nothing is saved. Games in exclusive fullscreen show black; use borderless or windowed fullscreen.",
            LiveEffect.TypingGlow => "Each key lights up when you press it and fades. Speed sets how fast it fades.",
            LiveEffect.TypingRipple => "A ring spreads across the keyboard from every key you press. Speed sets how fast the rings travel.",
            LiveEffect.TypingSplash => "Each press splashes a spot of a new color that bleeds into the keys around it. Speed sets how fast it fades.",
            LiveEffect.TypingSpeed => "The keyboard shifts from the slow color to the fast color with your typing speed, and F1–F12 fill up to 100 words per minute.",
            LiveEffect.TypingHeat => "Keys warm up the more you use them and cool down slowly: a live heatmap from blue through red to white. Speed sets how fast they cool.",
            _ => null,
        };
        if (LiveEngine.IsTyping(s.Effect)) hint += " Only which key went down is used: never what you type, and nothing is kept.";
        CpuHint.Text = hint ?? "";
        CpuHint.Visibility = hint is null ? Visibility.Collapsed : Visibility.Visible;
        SpeedSlider.Visibility = music || cpu || typingSpeed ? Visibility.Collapsed : Visibility.Visible;
        bool twoColors = s.Effect is LiveEffect.Music or LiveEffect.Starlight or LiveEffect.Ripples or LiveEffect.CpuLoad
            or LiveEffect.TypingGlow or LiveEffect.TypingRipple or LiveEffect.TypingSpeed;
        ColorRow.Visibility = s.Effect is LiveEffect.RainbowWave or LiveEffect.Ambient or LiveEffect.TypingSplash or LiveEffect.TypingHeat
            ? Visibility.Collapsed : Visibility.Visible;
        Color2.Visibility = Color2Label.Visibility = twoColors ? Visibility.Visible : Visibility.Collapsed;
        bool byVolume = music && s.Style is MusicStyle.Color or MusicStyle.BarsColor;
        Color1Label.Text = cpu ? "Idle" : typingSpeed ? "Slow" : byVolume ? "Quiet" : music && s.Style == MusicStyle.Bars ? "Bottom" : "Color";
        Color2Label.Text = cpu ? "Busy" : typingSpeed ? "Fast" : byVolume ? "Loud" : music && s.Style == MusicStyle.Bars ? "Top" : "Background";
        SaveButton.Visibility = LiveEngine.CanSnapshot(s.Effect) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_engine is null) return;
        _engine.Settings = _device.Settings.Live = Read();
        _engine.EffectOn = !_engine.EffectOn;
        TypingWatcher.Check();
        ActionStatus.Text = _engine.EffectOn
            ? _device.Service.IsConnected ? "" : "It starts as soon as the keyboard is connected by USB."
            : "Stopped. The keyboard returns to its own lighting in about a second.";
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_engine?.Snapshot(Read()) is not { } still) return;
        var s = _device.Settings;
        string msg = $"Save this {LiveEngine.Describe(Read())} as your per-key colors?\n\n"
                     + "Unlike the live effect, these stay on the keyboard without the app. Your current key colors are backed up first, so you can undo it on the Profiles & backup page.";
        if (MessageBox.Show(Window.GetWindow(this), msg, "KeyGlow Studio", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;

        s.PerKeyColors = still.ToDictionary(kv => kv.Key, kv => $"#{kv.Value.R:X2}{kv.Value.G:X2}{kv.Value.B:X2}");
        s.PerKeyBrightness = Sonix.Keyboard.LightSettings.MaxLevel;
        s.ActiveLighting = LightingKind.PerKey;
        s.Save();
        _engine.EffectOn = false; // so the saved colors show
        if (!_device.Service.IsConnected)
        {
            ActionStatus.Text = "Saved in the app. Connect the keyboard by USB and apply it on the Per-key colors page.";
            return;
        }
        ActionStatus.Text = "Saving to the keyboard…";
        ActionStatus.Text = await _device.Service.SetPerKeyColorsAsync(s.PerKeyColors, s.PerKeyBrightness)
            ? "Saved: these are now your key colors, also without the app."
            : _device.Service.Status;
    }

    private void Timer_Click(object sender, RoutedEventArgs e)
    {
        if (_engine is null) return;
        if (_engine.TimerEnd is not null) _engine.CancelTimer();
        else _engine.StartTimer(TimeSpan.FromMinutes(TimerSlider.Value));
    }

    private void Flash_Click(object sender, RoutedEventArgs e) => _engine?.Flash(Hex(TimerFlashColorButton.Color));

    private void SteamTest_Click(object sender, RoutedEventArgs e) => _engine?.TestSteamBar();


    private void AttentionColors_Click(object sender, RoutedEventArgs e)
    {
        var s = _device.Settings.Live;
        if (AttentionColorsDialog.Ask(Window.GetWindow(this), s.AttentionColors ?? new(), s.AttentionColor) is not { } result) return;
        s = Read() with { AttentionColors = result.Colors, AttentionColor = result.Default };
        _device.Settings.Live = s;
        _device.Settings.Save();
        if (_engine is not null) _engine.Settings = s;
    }

    private void ShortcutList_Click(object sender, RoutedEventArgs e) =>
        ShortcutLegendWindow.Show(Window.GetWindow(this), _device.Settings.Live.HiddenShortcuts ?? [], (id, shown) =>
        {
            var hidden = (_device.Settings.Live.HiddenShortcuts ?? []).Where(h => h != id).ToList();
            if (!shown) hidden.Add(id);
            SaveLive(_device.Settings.Live with { HiddenShortcuts = hidden });
        });

    private void LanguageColors_Click(object sender, RoutedEventArgs e)
    {
        var s = _device.Settings.Live;
        string? main = s.MainLanguage ?? SystemSignals.DefaultLanguage();
        if (LanguageColorsDialog.Ask(Window.GetWindow(this), SystemSignals.InstalledLanguages(), main, s.LanguageColors ?? new(), s.LanguageColor) is not { } result) return;
        SaveLive(_device.Settings.Live with { LanguageColors = result.Colors, LanguageColor = result.Default });
    }

    /// <summary>Saves live settings changed outside the page's own controls (dialogs) and hands them to the engine.</summary>
    private void SaveLive(LiveSettings s)
    {
        _device.Settings.Live = s;
        _device.Settings.Save();
        if (_engine is not null) _engine.Settings = s;
    }

    /// <summary>A main-language choice: null culture means Windows' default input language.</summary>
    public sealed record LanguageChoice(string? Culture, string Name)
    {
        public override string ToString() => Name;
    }

    private void FillLanguages(string? selected)
    {
        var items = new List<LanguageChoice>();
        string? def = SystemSignals.DefaultLanguage();
        items.Add(new LanguageChoice(null, def is null ? "Windows' default" : $"Default: {System.Globalization.CultureInfo.GetCultureInfo(def).DisplayName}"));
        items.AddRange(SystemSignals.InstalledLanguages().Select(c => new LanguageChoice(c.Name, c.DisplayName)));
        if (selected is not null && items.All(i => i.Culture != selected))
            items.Add(new LanguageChoice(selected, selected + " (not installed)"));
        LanguageCombo.ItemsSource = items;
        LanguageCombo.SelectedItem = items.FirstOrDefault(i => i.Culture == selected) ?? items[0];
    }

    private void Language_Changed(object sender, SelectionChangedEventArgs e) => Setting_Changed(sender, e);
    private void Attention_Click(object sender, RoutedEventArgs e)
    {
        // The test button only shows while the alert is on; the message covers a click just as it's turned off.
        bool on = AttentionBox.IsChecked == true;
        AlertStatus.Text = on ? "" : "Turn on the attention alert first.";
        AlertStatus.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        _engine?.Attention();
    }

    /// <summary>Effects or Alerts: the preview above stays, the panes below swap.</summary>
    private void Tab_Changed(object sender, RoutedEventArgs e)
    {
        if (EffectsPane is null || AlertsPane is null) return; // while the page is being built
        bool alerts = AlertsTab.IsChecked == true;
        EffectsPane.Visibility = alerts ? Visibility.Collapsed : Visibility.Visible;
        AlertsPane.Visibility = alerts ? Visibility.Visible : Visibility.Collapsed;
    }
}
