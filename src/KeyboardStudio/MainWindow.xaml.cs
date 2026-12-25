using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Shapes;
using KeyboardStudio.Pages;
using KeyboardStudio.Services;

namespace KeyboardStudio;

public partial class MainWindow : Window
{
    private readonly Dictionary<string, UserControl> _pages = new();
    private readonly Dictionary<DeviceContext, (RadioButton Button, Ellipse Dot, TextBlock State)> _deviceRows = new();
    private string _page = "lighting";

    public MainWindow()
    {
        InitializeComponent();
        Logo.Source = AppIcon.CreateImageSource(64);
        Icon = AppIcon.CreateImageSource(32);
        ApplyScale();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this, App.Settings.Theme != "Light");
        BuildDeviceList();
        foreach (var d in App.Devices)
        {
            var device = d;
            device.Service.StatusChanged += () => Dispatcher.Invoke(() => OnDeviceChanged(device));
            device.Service.BatteryChanged += () => Dispatcher.Invoke(() => OnDeviceChanged(device));
        }
        App.CurrentChanged += OnCurrentChanged;
        DeviceSettings.Saved += s => { if (App.Devices.FirstOrDefault(d => d.Settings == s) is { } d) UpdateDeviceRow(d); };
        ProfileManager.DataReplaced += OnDataReplaced;
        ReleaseCheck.Changed += UpdateNewVersion;
        // Keeps "5 min ago" fresh while the keyboard is wired and can't report its charge.
        var tick = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        tick.Tick += (_, _) => UpdateBattery();
        tick.Start();
        UpdateStatus();
        UpdateBattery();
        UpdateNewVersion();
        UpdateApplyBar();
        Show(_page);
    }

    private void UpdateNewVersion()
    {
        var v = ReleaseCheck.Available;
        NewVersionBar.Visibility = v is null || App.Settings.HiddenVersion == v.ToString() ? Visibility.Collapsed : Visibility.Visible;
        NewVersionText.Text = $"FlayKey Studio {v} is ready";
    }

    private void NewVersion_Click(object sender, RoutedEventArgs e) => ReleaseCheck.OpenPage();

    private void NewVersionHide_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.HiddenVersion = ReleaseCheck.Available?.ToString();
        App.Settings.Save();
        UpdateNewVersion();
    }

    private void BuildDeviceList()
    {
        foreach (var d in App.Devices)
        {
            var dot = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            var name = new TextBlock { Text = d.Model.Name };
            name.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(RadioButton), 1) });
            var state = new TextBlock { FontSize = 11 };
            state.SetResourceReference(TextBlock.ForegroundProperty, "Fg2");
            var text = new StackPanel();
            text.Children.Add(name);
            text.Children.Add(state);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(dot);
            row.Children.Add(text);
            var button = new RadioButton
            {
                Style = (Style)FindResource("NavItem"), GroupName = "device", Content = row, IsChecked = d == App.ActiveDevice, Tag = d,
            };
            AutomationProperties.SetName(button, d.Model.Name);
            button.Checked += (_, _) => App.Select(d.Model);
            DevicePanel.Children.Add(button);
            _deviceRows[d] = (button, dot, state);
            UpdateDeviceRow(d);
        }
    }

    private void UpdateDeviceRow(DeviceContext d)
    {
        if (!_deviceRows.TryGetValue(d, out var row)) return;
        var (button, dot, state) = row;
        var kb = d.Service;
        var parts = new List<string> { kb.IsConnected ? "USB" : kb.IsWireless ? "2.4G" : "not connected" };
        if (d.Settings.Active is { } profile) parts.Add(profile.Name);
        var notSent = d.Settings.NotSent();
        // Live-only lighting is shown by the app on purpose: not something left to send.
        if (Services.ProfileManager.LiveOnly(d)) notSent = notSent.Where(s => s != Services.SetupSection.Lighting).ToList();
        if (notSent.Count > 0) parts.Add($"{notSent.Count} not sent");
        state.Text = string.Join(" · ", parts);
        button.ToolTip = notSent.Count > 0
            ? "Changed in the app but not on the keyboard yet: " + string.Join(", ", notSent.Select(KeyboardSetup.Name)) + ". See Profiles & backup."
            : null;
        dot.SetResourceReference(Shape.FillProperty, kb.IsConnected || kb.IsWireless ? "Good" : "Fg2");
        if (d == App.ActiveDevice) UpdateApplyBar();
    }

    /// <summary>A profile switch or restore replaced the keyboard's settings: rebuild its pages (the profiles page refreshes itself).</summary>
    private void OnDataReplaced(DeviceContext d)
    {
        UpdateDeviceRow(d);
        if (d != App.ActiveDevice) return;
        foreach (var tag in _pages.Keys.Where(t => t != "profiles").ToList()) _pages.Remove(tag);
        Show(_page);
    }

    private void OnDeviceChanged(DeviceContext d)
    {
        UpdateDeviceRow(d);
        if (d != App.ActiveDevice) return;
        UpdateStatus();
        UpdateBattery();
    }

    /// <summary>Another keyboard was picked: rebuild the pages for it, staying on the same page.</summary>
    private void OnCurrentChanged()
    {
        _pages.Clear();
        PageHost.Content = null;
        Show(_page);
        UpdateStatus();
        UpdateBattery();
        UpdateApplyBar();
    }

    private void UpdateBattery()
    {
        var kb = App.Keyboard;
        if (kb.BatteryPercent is not int pct)
        {
            BatteryCard.Visibility = Visibility.Collapsed;
            return;
        }
        BatteryCard.Visibility = Visibility.Visible;
        BatteryText.Text = $"{pct}%";
        BatteryBar.Value = pct;
        // Segoe Fluent/MDL2 battery glyphs: Battery0..9 = E850..E859, Battery10 = E83F.
        BatteryIcon.Text = pct >= 95 ? "" : ((char)(0xE850 + pct / 10)).ToString();
        string level = pct > 50 ? "Good" : pct >= App.Settings.BatteryWarnPercent ? "Warn" : "Bad";
        BatteryBar.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, level);
        BatteryIcon.SetResourceReference(TextBlock.ForegroundProperty, level);
        BatteryAge.Text = BatteryFormat.Age(kb);
        var left = Services.BatteryHistory.Estimate(kb.BatteryLog.Readings);
        BatteryLeft.Text = left is { } l ? $"{Services.BatteryHistory.Describe(l)} left" : "";
        BatteryLeft.Visibility = left is null ? Visibility.Collapsed : Visibility.Visible;
        BatteryCard.ToolTip = (kb.IsWireless
            ? "Read from the keyboard over the 2.4G dongle."
            : "The keyboard only reports its battery in 2.4G mode; this is the last reading.") + " Click for the history.";
    }


    /// <summary>
    /// The bar at the bottom: shown while some part of the setup was changed in the app but isn't on the keyboard yet
    /// (the same "not sent" list as Profiles &amp; backup), with one button that sends it.
    /// </summary>
    private void UpdateApplyBar()
    {
        var d = App.ActiveDevice;
        var notSent = d.Settings.NotSent();
        // Live-only lighting is shown by the app on purpose: not something left to send.
        if (Services.ProfileManager.LiveOnly(d)) notSent = notSent.Where(s => s != Services.SetupSection.Lighting).ToList();
        if (notSent.Count == 0)
        {
            ApplyBar.Visibility = Visibility.Collapsed;
            ApplyStatus.Visibility = Visibility.Collapsed;
            return;
        }
        if (_refusedShown is not null && d.Service.Refused != _refusedShown)
        {
            if (ApplyStatus.Text == _refusedShown) ApplyStatus.Visibility = Visibility.Collapsed; // fixed since
            _refusedShown = null;
        }
        var list = SendChanges.List(notSent);
        bool save = SendChanges.UnsavedOf(d.Settings, notSent).Count > 0;
        ApplyText.Text = save ? $"Not saved or on the keyboard yet: {list}." : $"Not on the keyboard yet: {list}.";
        ApplySend.Content = save ? "Save & send" : "Send to keyboard";
        ApplyBar.ToolTip = save
            ? "Changed in the app but not saved in your profile or written to the keyboard. Save & send does both, the same as Save in the Lighting or Macros box."
            : "Changed in the app but not written to the keyboard. Send them now, or see Details on the Profiles & backup page.";
        ApplySend.IsEnabled = !d.Service.IsBusy;
        ApplyBar.Visibility = Visibility.Visible;
    }

    /// <summary>The refused send the bar is telling about, see <see cref="KeyboardService.Refused"/>.</summary>
    private string? _refusedShown;

    private async void ApplySend_Click(object sender, RoutedEventArgs e)
    {
        ApplyStatus.Text = "Sending…";
        ApplyStatus.Visibility = Visibility.Visible;
        var result = await SendChanges.RunAsync(this, App.ActiveDevice);
        ApplyStatus.Text = result ?? "";
        _refusedShown = result is not null && result == App.Keyboard.Refused ? result : null;
        ApplyStatus.Visibility = string.IsNullOrEmpty(result) ? Visibility.Collapsed : Visibility.Visible;
        UpdateApplyBar();
    }

    private void ApplyDetails_Click(object sender, RoutedEventArgs e) => SelectPage("profiles");

    /// <summary>Selects a page as if its menu item was clicked.</summary>
    private void SelectPage(string tag)
    {
        static IEnumerable<DependencyObject> All(DependencyObject root)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            {
                yield return child;
                foreach (var c in All(child)) yield return c;
            }
        }
        // The pages that became tabs of Lighting.
        LightingHubPage.Tab? tab = tag switch
        {
            "perkey" => LightingHubPage.Tab.PerKey,
            "live" => LightingHubPage.Tab.Live,
            "builtin" or "effects" => LightingHubPage.Tab.BuiltIn,
            _ => null,
        };
        if (tab is not null) tag = "lighting";
        if (All(this).OfType<RadioButton>().FirstOrDefault(r => r.GroupName == "nav" && Equals(r.Tag, tag)) is { } item) item.IsChecked = true;
        if (tab is { } t && _pages.TryGetValue("lighting", out var hub)) ((LightingHubPage)hub).ShowTab(t);
    }
    private void Battery_Click(object sender, RoutedEventArgs e) =>
        Controls.BatteryWindow.Show(this, App.ActiveDevice);

    public void ApplyScale()
    {
        UiScale.ScaleX = UiScale.ScaleY = Math.Clamp(App.Settings.UiScale, 0.8, 1.6);
    }

    private void UpdateStatus()
    {
        var kb = App.Keyboard;
        StatusText.Text = kb.IsBusy ? "Working..." : kb.Status;
        StatusDot.SetResourceReference(Shape.FillProperty,
            kb.IsBusy ? "Accent" : kb.IsConnected || kb.IsWireless ? "Good" : "Warn");
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag } && IsInitialized)
            Show(tag);
    }

    /// <summary>The one Live lighting page: its effects are a tab of Lighting, its flares the Flares page.</summary>
    private LivePage SharedLivePage()
    {
        if (!_pages.TryGetValue("live", out var page)) _pages["live"] = page = new LivePage();
        return (LivePage)page;
    }

    private void Show(string tag)
    {
        _page = tag;
        if (tag == "flares")
        {
            var live = SharedLivePage();
            live.ShowSection(Pages.LivePage.Section.Flares);
            if (!ReferenceEquals(PageHost.Content, live))
            {
                PageHost.Content = null;
                LightingHubPage.Detach(live);
                PageHost.Content = live;
            }
            return;
        }
        if (!_pages.TryGetValue(tag, out var page))
        {
            page = tag switch
            {
                "lighting" => new LightingHubPage(SharedLivePage, App.ActiveDevice.Live is not null),
                "builtin" => new LightingPage(),
                "perkey" => new PerKeyPage(),
                "keys" => new KeysPage(),
                "macros" => new MacrosPage(),
                "tester" => new TesterPage(),
                "stats" => new StatsPage(),
                "layers" => new LayersPage(),
                "keyboard" => new KeyboardPage(),
                "live" => new LivePage(),
                "profiles" => new ProfilesPage(),
                "settings" => new SettingsPage(),
                _ => new ScreenPage(),
            };
            _pages[tag] = page;
        }
        if (PageHost is not null) PageHost.Content = page;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        App.Settings.Save();
        App.Device.Save();
        if (App.Settings.CloseToTray)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        ((App)Application.Current).ExitApp();
    }
}
