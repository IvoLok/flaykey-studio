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
    /// <summary>The effects in their groups on the page: 0 animated, 1 follows your PC, 2 reacts to typing.</summary>
    internal static readonly (LiveEffect Effect, string Name, int Group)[] Effects =
    [
        (LiveEffect.RainbowWave, "Rainbow wave", 0),
        (LiveEffect.Breathing, "Breathing", 0),
        (LiveEffect.Starlight, "Starlight", 0),
        (LiveEffect.Ripples, "Ripples", 0),
        (LiveEffect.Music, "Music", 1),
        (LiveEffect.Ambient, "Screen glow", 1),
        (LiveEffect.CpuLoad, "CPU load", 1),
        (LiveEffect.WindowsAccent, "Windows accent", 1),
        (LiveEffect.TypingGlow, "Key glow", 2),
        (LiveEffect.TypingRipple, "Key ripples", 2),
        (LiveEffect.TypingSplash, "Color splash", 2),
        (LiveEffect.TypingSpeed, "Typing speed", 2),
        (LiveEffect.TypingHeat, "Typing heat", 2),
    ];

    private readonly List<RadioButton> _effectButtons = [];
    private readonly List<ColorButton> _wowColors = [];

    private readonly DeviceContext _device = App.ActiveDevice;
    private readonly LiveEngine? _engine;
    private readonly DispatcherTimer _ui = new() { Interval = TimeSpan.FromMilliseconds(66) };
    private readonly object _frameLock = new();
    private IReadOnlyDictionary<int, (byte R, byte G, byte B)>? _frame;
    private string _status = "";
    private bool _frameChanged;
    private bool _loading = true;
    private readonly List<Controls.FlareKeyButton> _flareKeys = new();
    /// <summary>Each flare's on/off switch on this page and its id in <see cref="Services.Live.FlareToggles"/>.</summary>
    private readonly List<(CheckBox Box, string Id)> _flareBoxes;

    public LivePage()
    {
        InitializeComponent();
        // A "Key…" button on each flare that a software-layer key can turn on and off.
        _flareBoxes = [(CpuSensorBox, "cpu"), (NightBox, "night"), (LockedBox, "away"), (AttentionBox, "pulse"), (DiscordVoiceBox, "discordvoice"), (DiscordSoundBox, "discordsound"), (WowBox, "wow"), (ShortcutBox, "shortcuts"), (MicBox, "mic"), (VolumeBox, "volume"), (CapsBox, "caps"), (SteamBox, "steam"), (HotkeyBox, "effecthotkeys"), (NumLockBox, "numlock"), (LanguageBox, "language"), (RemapBox, "remap"), (LayerBox, "layer"), (ClipboardBox, "copy"), (StatsPadBox, "statspad")];
        foreach (var (box, id) in _flareBoxes)
            if (Controls.FlareKeyButton.Attach(box, id) is { } b) _flareKeys.Add(b);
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
        WrapPanel[] groups = [AnimatedPanel, PcPanel, TypingPanel];
        foreach (var (e, name, group) in Effects)
        {
            var rb = new RadioButton { Content = name, Tag = e, GroupName = "live-effect", Style = (Style)FindResource("Segment"), IsChecked = e == effect };
            System.Windows.Automation.AutomationProperties.SetAutomationId(rb, $"live-{e}");
            rb.Checked += Setting_Changed;
            groups[group].Children.Add(rb);
            _effectButtons.Add(rb);
        }
        string[] barNames = ["Bar 1", "Bar 2", "Bar 3", "Bar 4", "Bar 5", "Bar 6", "Bar 7", "Bar 8", "Other"];
        for (int i = 0; i < WowBindings.Bars; i++)
        {
            var cell = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 6) };
            var label = new TextBlock { Text = barNames[i], Width = 46, VerticalAlignment = VerticalAlignment.Center };
            label.SetResourceReference(TextBlock.ForegroundProperty, "Fg1");
            var button = new ColorButton { Color = ThemeManager.ParseColor(s.WowColor(i + 1), Colors.White) };
            button.ColorChanged += Setting_Changed;
            cell.Children.Add(label);
            cell.Children.Add(button);
            WowColorPanel.Children.Add(cell);
            _wowColors.Add(button);
        }
        AwayIdleCombo.ItemsSource = new[] { 0, 2, 5, 10, 15, 30, 60 }.Select(m => new Choice(m, m == 0 ? "Never" : $"{m} minutes")).ToList();
        AwayIdleCombo.SelectedItem = ((List<Choice>)AwayIdleCombo.ItemsSource).FirstOrDefault(c => c.Value == s.AwayIdleMinutes)
                                     ?? ((List<Choice>)AwayIdleCombo.ItemsSource)[3];
        var hours = Enumerable.Range(0, 24).Select(h => new Choice(h, $"{h:00}:00")).ToList();
        NightFromCombo.ItemsSource = hours;
        NightToCombo.ItemsSource = hours;
        NightFromCombo.SelectedItem = hours[Math.Clamp(s.NightStart, 0, 23)];
        NightToCombo.SelectedItem = hours[Math.Clamp(s.NightEnd, 0, 23)];
        NightBox.IsChecked = s.NightDim;
        NightSlider.Value = s.NightLevel;
        WowBox.IsChecked = s.WowKeybinds;
        WowDimSlider.Value = s.WowDim;
        DiscordVoiceBox.IsChecked = s.DiscordVoice;
        DiscordVoiceColorButton.Color = ThemeManager.ParseColor(s.DiscordVoiceColor, Colors.SlateBlue);
        DiscordVoiceColor2Button.Color = ThemeManager.ParseColor(s.DiscordVoiceColor2, Colors.HotPink);
        DiscordVoiceMyColorButton.Color = ThemeManager.ParseColor(s.DiscordVoiceMyColor, Colors.SeaGreen);
        (s.DiscordVoiceColors switch { VoiceColors.One => VoiceOneColor, VoiceColors.Two => VoiceTwoColors, _ => VoiceAppColor }).IsChecked = true;
        (s.DiscordVoiceStyle == VoiceStyle.Pitch ? VoicePitch : VoiceScroll).IsChecked = true;
        (s.DiscordVoiceSource switch { VoiceSource.Mine => VoiceMine, VoiceSource.Both => VoiceBoth, _ => VoiceOthers }).IsChecked = true;
        HotkeyBox.IsChecked = s.EffectHotkeys;
        foreach (var b in _flareKeys) b.Refresh();
        foreach (var (style, name) in new[] { (MusicStyle.Bars, "Bars"), (MusicStyle.Pulse, "Pulse"), (MusicStyle.Color, "Color"), (MusicStyle.BarsColor, "Bars + color"), (MusicStyle.Wave, "Wave") })
        {
            var rb = new RadioButton { Content = name, Tag = style, GroupName = "live-style", Style = (Style)FindResource("Segment"), IsChecked = style == s.Style };
            rb.Checked += Setting_Changed;
            StylePanel.Children.Add(rb);
        }
        ShowLook(s);
        StartWithAppBox.IsChecked = s.StartWithApp;
        MicBox.IsChecked = s.MicMuteAlert;
        VolumeBox.IsChecked = s.VolumeAlert;
        VolumeColorButton.Color = ThemeManager.ParseColor(s.VolumeColor, Colors.LimeGreen);
        VolumeAppColorButton.Color = ThemeManager.ParseColor(s.VolumeAppColor, Colors.RoyalBlue);
        VolumeMaxColorButton.Color = ThemeManager.ParseColor(s.VolumeMaxColor, Colors.White);
        VolumeMinColorButton.Color = ThemeManager.ParseColor(s.VolumeMinColor, Colors.Red);
        VolumeAppsBox.Show(s);
        VolumeAppsBox.Changed += apps => SaveLive(Read() with { VolumeApps = apps });
        CapsBox.IsChecked = s.CapsLockAlert;
        RemapBox.IsChecked = s.RemapHighlight;
        LayerBox.IsChecked = s.LayerHighlight;
        AttentionBox.IsChecked = s.AttentionAlert;
        AttentionRepeatBox.SelectedItem = AttentionRepeatBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => int.Parse((string)i.Tag) == s.AttentionRepeatSeconds) ?? AttentionRepeatBox.Items[2];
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
        CapsColorButton.Color = ThemeManager.ParseColor(s.CapsLockColor, Colors.Orange);
        RemapColorButton.Color = ThemeManager.ParseColor(s.RemapColor, Color.FromRgb(0x00, 0xD9, 0xFF));
        BuildLayerColors(s);
        LayerDimSlider.Value = s.LayerDim;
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
        Loaded += (_, _) => { _engine.Frame += OnFrame; _ui.Start(); SyncFlares(); Services.Live.FlareToggles.Changed += SyncFlares; DeviceSettings.LiveLookLoaded += OnLookLoaded; ShowLook(_device.Settings.Live); UpdateControls(); };
        Unloaded += (_, _) => { _engine.Frame -= OnFrame; _ui.Stop(); Services.Live.FlareToggles.Changed -= SyncFlares; DeviceSettings.LiveLookLoaded -= OnLookLoaded; };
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
        ShowStart();
        // The effect hotkeys change the effect while the page is open: show it.
        var playing = _engine.Settings.Effect;
        if (_effectButtons.FirstOrDefault(b => b.IsChecked == true)?.Tag is LiveEffect shown && shown != playing
            && _effectButtons.FirstOrDefault(b => (LiveEffect)b.Tag == playing) is { } button)
        {
            _loading = true;
            button.IsChecked = true;
            _loading = false;
            UpdateControls();
        }
        if (WowBox.IsChecked == true)
            WowStatus.Text = WowBindings.LastFile is null
                ? "Start WoW to read your keybinds. Addon bars show in the Other color."
                : "Keybinds read from WoW. Changes show a few seconds after the game saves them. Addon bars show in the Other color.";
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
            // HWiNFO counts as running while its start window still asks how to start; it shares only after that.
            : HwInfo.RunningFor() is { } age && age < TimeSpan.FromMinutes(2)
                ? "HWiNFO is starting. If it asks how to start, pick Sensors-only and press Start: the readings show here a few seconds later."
                : "HWiNFO is running but not sharing yet. If its start window is still open, pick Sensors-only and press Start. "
                  + "(Its free version also stops sharing after 12 hours: then close and start HWiNFO again.)";
    }

    private void SensorSetup_Click(object sender, RoutedEventArgs e)
    {
        SensorStatus.Text = HwInfo.StartSetup()
            ? "Setting up HWiNFO… it opens in a moment. If it asks how to start, pick Sensors-only and press Start; the readings show here once it's sharing."
            : "Setup was cancelled (Windows asked for permission and it wasn't given).";
        _sensorNext = DateTime.Now.AddSeconds(4);
    }

    private void SensorStart_Click(object sender, RoutedEventArgs e)
    {
        SensorStatus.Text = HwInfo.Start() ? "Starting HWiNFO… if it asks how to start, pick Sensors-only and press Start. The readings show here a few seconds later." : "HWiNFO didn't start.";
        _sensorNext = DateTime.Now.AddSeconds(4);
    }

    private void SensorTest_Click(object sender, RoutedEventArgs e) => _engine?.TestSensorWarning();
    private LiveSettings Read() => _device.Settings.Live with
    {
        Effect = _effectButtons.FirstOrDefault(r => r.IsChecked == true)?.Tag as LiveEffect? ?? LiveEffect.Music,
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
        VolumeColor = Hex(VolumeColorButton.Color),
        VolumeAppColor = Hex(VolumeAppColorButton.Color),
        VolumeMaxColor = Hex(VolumeMaxColorButton.Color),
        VolumeMinColor = Hex(VolumeMinColorButton.Color),
        CapsLockAlert = CapsBox.IsChecked == true,
        RemapHighlight = RemapBox.IsChecked == true,
        LayerHighlight = LayerBox.IsChecked == true,
        AttentionAlert = AttentionBox.IsChecked == true,
        AttentionRepeatSeconds = AttentionRepeatBox.SelectedItem is ComboBoxItem { Tag: string rep } ? int.Parse(rep) : 30,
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
        CapsLockColor = Hex(CapsColorButton.Color),
        RemapColor = Hex(RemapColorButton.Color),
        LayerLooks = _layerRows.Select(r => new LayerLook(Hex(r.Keys.Color), r.Own ? Hex(r.Others.Color) : null)).ToList(),
        LayerDim = (int)LayerDimSlider.Value,
        LockedLevel = (int)LockedSlider.Value,
        TimerBar = TimerBarBox.IsChecked == true,
        TimerColor = Hex(TimerColorButton.Color),
        TimerFlashColor = Hex(TimerFlashColorButton.Color),
        SteamDownloadBar = SteamBox.IsChecked == true,
        SteamColor = Hex(SteamColorButton.Color),
        SteamDoneColor = Hex(SteamDoneColorButton.Color),
        AwayIdleMinutes = (AwayIdleCombo.SelectedItem as Choice)?.Value ?? 10,
        NightDim = NightBox.IsChecked == true,
        NightStart = (NightFromCombo.SelectedItem as Choice)?.Value ?? 23,
        NightEnd = (NightToCombo.SelectedItem as Choice)?.Value ?? 7,
        NightLevel = (int)NightSlider.Value,
        WowKeybinds = WowBox.IsChecked == true,
        WowBarColors = _wowColors.Select(b => Hex(b.Color)).ToList(),
        WowDim = (int)WowDimSlider.Value,
        DiscordVoice = DiscordVoiceBox.IsChecked == true,
        DiscordVoiceColor = Hex(DiscordVoiceColorButton.Color),
        DiscordVoiceColor2 = Hex(DiscordVoiceColor2Button.Color),
        DiscordVoiceMyColor = Hex(DiscordVoiceMyColorButton.Color),
        DiscordVoiceColors = VoiceTwoColors.IsChecked == true ? VoiceColors.Two : VoiceOneColor.IsChecked == true ? VoiceColors.One : VoiceColors.App,
        DiscordVoiceStyle = VoicePitch.IsChecked == true ? VoiceStyle.Pitch : VoiceStyle.Scroll,
        DiscordVoiceSource = VoiceMine.IsChecked == true ? VoiceSource.Mine : VoiceBoth.IsChecked == true ? VoiceSource.Both : VoiceSource.Others,
        EffectHotkeys = HotkeyBox.IsChecked == true,
    };

    /// <summary>A combo box item: a number shown as text.</summary>
    public sealed record Choice(int Value, string Name)
    {
        public override string ToString() => Name;
    }

    private void Combo_Changed(object sender, SelectionChangedEventArgs e) => Setting_Changed(sender, e);

    private void HotkeyEffects_Click(object sender, RoutedEventArgs e)
    {
        var chosen = _device.Settings.Live.HotkeyEffects ?? [];
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "Effects to switch between", FontWeight = FontWeights.SemiBold, FontSize = 15 });
        panel.Children.Add(DialogWindow.Hint("Tick the effects and put them in the order you like with ↑ ↓. Ctrl+Alt+→ goes down the list, Ctrl+Alt+← up; after the last one the effect turns off. None ticked means all of them, in this order.", new Thickness(0, 6, 0, 12), 380));
        // Picked ones first, in their order, then the rest as the page lists them.
        var names = Effects.ToDictionary(x => x.Item1, x => x.Item2);
        var order = chosen.Where(names.ContainsKey).Distinct().Concat(Effects.Select(x => x.Item1).Where(x => !chosen.Contains(x))).ToList();
        var rows = new StackPanel();
        panel.Children.Add(rows);
        void Move(FrameworkElement row, int by)
        {
            int i = rows.Children.IndexOf(row), j = i + by;
            if (j < 0 || j >= rows.Children.Count) return;
            rows.Children.RemoveAt(i);
            rows.Children.Insert(j, row);
            Number();
        }
        void Number()
        {
            int n = 0;
            foreach (DockPanel r in rows.Children)
            {
                var box = (CheckBox)r.Children[^1];
                ((TextBlock)r.Children[0]).Text = box.IsChecked == true ? $"{++n}." : "";
            }
        }
        foreach (var effect in order)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4), Tag = effect };
            var num = new TextBlock { Width = 22, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 };
            DockPanel.SetDock(num, Dock.Left);
            row.Children.Add(num);
            foreach (var (text, by) in new[] { ("↓", 1), ("↑", -1) })
            {
                var b = new Button { Content = text, Width = 28, Padding = new Thickness(0, 2, 0, 2), Margin = new Thickness(4, 0, 0, 0) };
                System.Windows.Automation.AutomationProperties.SetName(b, $"Move {names[effect]} {(by < 0 ? "up" : "down")}");
                DockPanel.SetDock(b, Dock.Right);
                b.Click += (_, _) => Move(row, by);
                row.Children.Add(b);
            }
            var box = new CheckBox { Content = names[effect], IsChecked = chosen.Contains(effect), VerticalAlignment = VerticalAlignment.Center };
            box.Click += (_, _) => Number();
            row.Children.Add(box);
            rows.Children.Add(row);
        }
        Number();
        var ok = new Button { Content = "Save", Style = (Style)FindResource("Primary"), MinWidth = 90, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0), IsDefault = true };
        panel.Children.Add(ok);
        var window = DialogWindow.Create(Window.GetWindow(this), panel);
        ok.Click += (_, _) => window.DialogResult = true;
        if (window.ShowDialog() != true) return;
        var picked = rows.Children.OfType<DockPanel>().Where(r => ((CheckBox)r.Children[^1]).IsChecked == true).Select(r => (LiveEffect)r.Tag).ToList();
        SaveLive(Read() with { HotkeyEffects = picked });
        UpdateControls();
    }

    /// <summary>The Layer keys flare: a row per layer with the color of its keys and of all the others.</summary>
    private sealed class LayerRow
    {
        public required TextBlock Name;
        public required Controls.ColorButton Keys, Others;
        /// <summary>The others have a color of their own; until then they follow the keys.</summary>
        public bool Own;
    }

    private readonly List<LayerRow> _layerRows = new();

    private void BuildLayerColors(LiveSettings s)
    {
        for (int i = 1; i <= Services.Layers.LayerSettings.Count; i++)
        {
            var (keys, others) = s.LayerColorsFor(i);
            var purple = Color.FromRgb(0x99, 0x33, 0xFF);
            var row = new LayerRow
            {
                Name = new TextBlock { Style = (Style)FindResource("OptionLabel"), TextTrimming = TextTrimming.CharacterEllipsis, Padding = new Thickness(0, 0, 8, 0) },
                Keys = new Controls.ColorButton { ShowHex = false, Color = ThemeManager.ParseColor(keys, purple) },
                Others = new Controls.ColorButton { ShowHex = false, Color = ThemeManager.ParseColor(others, purple) },
                Own = s.LayerLooks?.ElementAtOrDefault(i - 1)?.Others is not null,
            };
            row.Keys.ColorChanged += (o, e) => { if (!row.Own) row.Others.Color = row.Keys.Color; Setting_Changed(o, e); };
            row.Others.ColorChanged += (o, e) => { row.Own = true; Setting_Changed(o, e); };
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            line.Children.Add(row.Name);
            line.Children.Add(new TextBlock { Text = "Keys", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            line.Children.Add(row.Keys);
            line.Children.Add(new TextBlock { Text = "Others", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 8, 0) });
            line.Children.Add(row.Others);
            LayerColorsPanel.Children.Add(line);
            _layerRows.Add(row);
        }
        NameLayerRows();
    }

    /// <summary>The names may have changed on the Layers page.</summary>
    private void NameLayerRows()
    {
        for (int i = 0; i < _layerRows.Count; i++)
            _layerRows[i].Name.ToolTip = _layerRows[i].Name.Text = App.Settings.Layers.LayerName(i + 1);
    }

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";


    /// <summary>A layer key may have turned a flare on or off: show the boxes as they are now.</summary>
    private void SyncFlares()
    {
        var s = _device.Settings.Live;
        _loading = true;
        // Every flare a key can toggle, from the same list as the Key… buttons (one key may flip several).
        foreach (var (box, id) in _flareBoxes)
            if (Services.Live.FlareToggles.Find(id) is { } flare) box.IsChecked = flare.Get(s);
        (s.DiscordVoiceSource switch { VoiceSource.Mine => VoiceMine, VoiceSource.Both => VoiceBoth, _ => VoiceOthers }).IsChecked = true; // a key may switch it
        foreach (var b in _flareKeys) b.Refresh();
        NameLayerRows();
        _loading = false;
        UpdateControls();
    }
    /// <summary>The effect controls as in <paramref name="s"/> (on start, and when a lighting profile brings its own effect).</summary>
    private void ShowLook(LiveSettings s)
    {
        bool wasLoading = _loading;
        _loading = true;
        var effect = s.Effect == LiveEffect.Off ? LiveEffect.Music : s.Effect;
        foreach (var rb in _effectButtons) rb.IsChecked = (LiveEffect)rb.Tag == effect;
        foreach (var rb in StylePanel.Children.OfType<RadioButton>()) rb.IsChecked = (MusicStyle)rb.Tag == s.Style;
        SpeedSlider.Value = s.Speed;
        BrightnessSlider.Value = s.Brightness;
        SensitivitySlider.Value = s.Sensitivity;
        Color1.Color = ThemeManager.ParseColor(s.Color1, Colors.Cyan);
        Color2.Color = ThemeManager.ParseColor(s.Color2, Colors.MediumPurple);
        OnlyPlayingBox.IsChecked = s.OnlyWhenPlaying;
        _loading = wasLoading;
    }

    /// <summary>A lighting profile with its own live effect was loaded (switch, undo): show it.</summary>
    private void OnLookLoaded(DeviceSettings s)
    {
        if (s != _device.Settings) return;
        Dispatcher.BeginInvoke(() =>
        {
            ShowLook(s.Live);
            UpdateControls();
            ProfileBox.Refresh();
        });
    }

    private void Setting_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || _engine is null) return;
        var s = Read();
        _device.Settings.Live = s;
        _device.Settings.Save();
        _engine.Settings = s;
        VolumeAppsBox.Show(s);
        EffectHotkeys.Update();
        UpdateControls();
        ProfileBox.Refresh();
    }

    /// <summary>"Start with app" is only a choice when the lighting profile keeps no effect of its own.</summary>
    private void ShowStart()
    {
        bool profile = _device.Settings.ProfileKeepsLive;
        StartWithAppBox.IsEnabled = !profile;
        StartHint.Visibility = profile ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Shows only the controls the chosen effect uses.</summary>
    private void UpdateControls()
    {
        ShowStart();
        var s = Read();
        bool music = s.Effect == LiveEffect.Music;
        MusicOptions.Visibility = music ? Visibility.Visible : Visibility.Collapsed;
        bool cpu = s.Effect == LiveEffect.CpuLoad;
        bool typingSpeed = s.Effect == LiveEffect.TypingSpeed;
        string? hint = s.Effect switch
        {
            LiveEffect.Music => "Follows whatever your PC plays. Nothing is recorded and the mic isn't used.",
            LiveEffect.CpuLoad => "Keys fill from the left as your CPU gets busier.",
            LiveEffect.Ambient => "A blurred copy of your screen. Games need borderless or windowed mode. Speed: how fast it follows.",
            LiveEffect.WindowsAccent => "Your Windows accent color; changes with it.",
            LiveEffect.TypingGlow => "Keys light up as you press them, then fade. Speed: how fast they fade.",
            LiveEffect.TypingRipple => "A ring spreads from every key you press. Speed: how fast it travels.",
            LiveEffect.TypingSplash => "Each press splashes a new color onto the keys around it.",
            LiveEffect.TypingSpeed => "Shifts from slow to fast color with your typing speed; F1–F12 fill up to 100 WPM.",
            LiveEffect.TypingHeat => "Keys heat up the more you use them and cool down slowly.",
            _ => null,
        };
        if (LiveEngine.IsTyping(s.Effect)) hint += " Only which key was pressed is used, never what you type.";
        CpuHint.Text = hint ?? "";
        CpuHint.Visibility = hint is null ? Visibility.Collapsed : Visibility.Visible;
        SpeedSlider.Visibility = music || cpu || typingSpeed || s.Effect == LiveEffect.WindowsAccent ? Visibility.Collapsed : Visibility.Visible;
        VoiceColorRow.Visibility = s.DiscordVoiceColors == VoiceColors.App ? Visibility.Collapsed : Visibility.Visible;
        VoiceAppHint.Visibility = s.DiscordVoiceColors == VoiceColors.App ? Visibility.Visible : Visibility.Collapsed;
        VoiceMyColorRow.Visibility = s.DiscordVoiceSource == VoiceSource.Others ? Visibility.Collapsed : Visibility.Visible;
        VoiceTopLabel.Visibility = DiscordVoiceColor2Button.Visibility = s.DiscordVoiceColors == VoiceColors.Two ? Visibility.Visible : Visibility.Collapsed;
        VoiceColorLabel.Text = s.DiscordVoiceColors == VoiceColors.Two ? "Bottom" : "Color";
        HotkeyChooseButton.Visibility = s.EffectHotkeys ? Visibility.Visible : Visibility.Collapsed;
        HotkeyHint.Text = !s.EffectHotkeys ? "Fn combos can't be used: the keyboard never tells Windows about Fn."
            : !EffectHotkeys.Working ? "Another app already uses Ctrl+Alt+→ / ←, so they can't switch effects."
            : s.HotkeyEffects is { Count: > 0 } picked ? $"Switches between {picked.Count} effect{(picked.Count == 1 ? "" : "s")}, then off."
            : "Switches between all effects, then off.";
        bool twoColors = s.Effect is LiveEffect.Music or LiveEffect.Starlight or LiveEffect.Ripples or LiveEffect.CpuLoad
            or LiveEffect.TypingGlow or LiveEffect.TypingRipple or LiveEffect.TypingSpeed;
        ColorRow.Visibility = s.Effect is LiveEffect.RainbowWave or LiveEffect.Ambient or LiveEffect.TypingSplash or LiveEffect.TypingHeat or LiveEffect.WindowsAccent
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
        ProfileBox.Refresh();
        TypingWatcher.Check();
        ActionStatus.Text = _engine.EffectOn
            ? _device.Service.IsConnected ? "" : "It starts as soon as the keyboard is connected by USB."
            : "Stopped. The keyboard returns to its own lighting in about a second.";
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_engine?.Snapshot(Read()) is not { } still) return;
        var s = _device.Settings;
        string where = s.ActiveLightingProfile is { } n ? $"your lighting profile “{n}”" : "your lighting";
        bool live = s.LiveOnlyLighting;
        string msg = $"Save this {LiveEngine.Describe(Read())} as the per-key colors of {where}?\n\n"
                     + (live ? "Live-only lighting is on, so the app shows them and nothing is written to the keyboard."
                             : "They're written to the keyboard once, so they show without the app too. What's on the keyboard now is backed up first.");
        if (MessageBox.Show(Window.GetWindow(this), msg, "FlayKey Studio", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;

        // One step: the profile, the app and the keyboard all get the same colors (no "unsaved" left behind).
        s.PerKeyColors = still.ToDictionary(kv => kv.Key, kv => $"#{kv.Value.R:X2}{kv.Value.G:X2}{kv.Value.B:X2}");
        s.PerKeyBrightness = Sonix.Keyboard.LightSettings.MaxLevel;
        s.ActiveLighting = LightingKind.PerKey;
        s.SaveSection(SetupSection.Lighting);
        _engine.EffectOn = false; // so the saved colors show
        if (ProfileManager.LiveOnly(_device))
        {
            ActionStatus.Text = $"Saved in {where}, shown live by the app.";
            return;
        }
        if (!_device.Service.IsConnected)
        {
            ActionStatus.Text = $"Saved in {where}. Connect the keyboard by USB and press Save & send at the bottom to put it on the keyboard.";
            return;
        }
        ActionStatus.Text = "Saving to the keyboard…";
        ActionStatus.Text = await _device.Service.SendSetupAsync(Profile.Part(s.CurrentSetup(), ProfileKind.Lighting), "Saved live look")
            ? $"Saved in {where} and on the keyboard, also without the app."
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
        if (GamingPane is null) return;
        EffectsPane.Visibility = EffectsTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        AlertsPane.Visibility = AlertsTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        GamingPane.Visibility = GamingTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    public enum Section { Effects, Flares }

    /// <summary>
    /// One page, shown in two places: its effects as the Live effects tab of the Lighting page, its flares and gaming
    /// helpers as the Flares page. Only one copy exists, so the two never overwrite each other's settings.
    /// </summary>
    public void ShowSection(Section section)
    {
        bool effects = section == Section.Effects;
        Title.Text = "Flares";
        Title.Visibility = effects ? Visibility.Collapsed : Visibility.Visible;
        Intro.Text = effects
            ? "Drawn by the app while it runs, nothing is written to the keyboard (needs the USB cable). Each lighting profile keeps its own."
            : "The keyboard reacts to what's going on: notifications, Discord, volume, CPU warnings, games and more. Drawn by the app while it runs, nothing is written to the keyboard.";
        TabBar.Visibility = effects ? Visibility.Collapsed : Visibility.Visible;
        // Live effects belong to the lighting profile (flares don't): the same profile row as the other Lighting tabs.
        ProfileBox.Visibility = effects && _engine is not null ? Visibility.Visible : Visibility.Collapsed;
        EffectsPane.Margin = new Thickness(0, effects ? 16 : 0, 0, 0);
        EffectsTab.Visibility = effects ? Visibility.Visible : Visibility.Collapsed;
        if (effects) EffectsTab.IsChecked = true;
        else if (EffectsTab.IsChecked == true) AlertsTab.IsChecked = true;
        Tab_Changed(this, new RoutedEventArgs());
    }
}
