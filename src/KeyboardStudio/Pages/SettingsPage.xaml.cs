using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using KeyboardStudio.Services;

namespace KeyboardStudio.Pages;

public partial class SettingsPage : UserControl
{
    private readonly bool _loading;

    public SettingsPage()
    {
        InitializeComponent();
        _loading = true;
        var s = App.Settings;
        ThemeDark.IsChecked = s.Theme != "Light";
        ThemeLight.IsChecked = s.Theme == "Light";
        foreach (var hex in ThemeManager.AccentPresets)
        {
            var c = ThemeManager.ParseColor(hex, Colors.White);
            var dot = new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Margin = new Thickness(0, 0, 8, 8),
                Background = new SolidColorBrush(c), Cursor = Cursors.Hand, ToolTip = hex,
            };
            dot.MouseLeftButtonUp += (_, _) => SetAccent(hex);
            AccentPanel.Children.Insert(AccentPanel.Children.Count - 1, dot);
        }
        AccentCustom.Color = ThemeManager.ParseColor(s.Accent, Colors.MediumPurple);
        ScaleSlider.Value = s.UiScale;
        Autostart.IsChecked = s.StartWithWindows;
        StartMin.IsChecked = s.StartMinimized;
        CloseTray.IsChecked = s.CloseToTray;
        DelaySlider.Value = s.CommandDelayMs;
        BatteryWarnBox.IsChecked = s.BatteryWarn;
        BatteryWarnSlider.Value = s.BatteryWarnPercent;
        BatteryPollSlider.Value = s.BatteryPollSeconds;
        AboutTitle.Text = $"FlayKey Studio {typeof(SettingsPage).Assembly.GetName().Version?.ToString(3)}";
        AboutText.Text = $"Open replacement for the {string.Join(" and ", Sonix.Keyboard.KeyboardModel.All.Select(m => m.Name))} drivers, " +
                         "built from a reverse-engineered protocol. Settings live in " + AppSettings.Folder;
        CheckUpdates.IsChecked = CheckNow.IsEnabled = s.CheckForUpdates;
        _loading = false;
        ShowUpdateState();
    }

    private void SetAccent(string hex)
    {
        App.Settings.Accent = hex;
        AccentCustom.Color = ThemeManager.ParseColor(hex, Colors.MediumPurple);
        ThemeManager.Apply(App.Settings);
        App.Settings.Save();
    }

    private void AccentCustom_Changed(object sender, RoutedEventArgs e)
    {
        var c = AccentCustom.Color;
        SetAccent($"#{c.R:X2}{c.G:X2}{c.B:X2}");
    }

    private void Theme_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.Settings.Theme = ThemeLight.IsChecked == true ? "Light" : "Dark";
        ThemeManager.Apply(App.Settings);
        App.Settings.Save();
    }

    private void Scale_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.Settings.UiScale = Math.Round(ScaleSlider.Value, 2);
        (Window.GetWindow(this) as MainWindow)?.ApplyScale();
        App.Settings.Save();
    }

    private void Behaviour_Click(object sender, RoutedEventArgs e)
    {
        var s = App.Settings;
        s.StartWithWindows = Autostart.IsChecked == true;
        s.StartMinimized = StartMin.IsChecked == true;
        s.CloseToTray = CloseTray.IsChecked == true;
        Services.Autostart.Set(s.StartWithWindows);
        s.Save();
    }

    private void Battery_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.Settings.BatteryWarn = BatteryWarnBox.IsChecked == true;
        App.Settings.BatteryWarnPercent = (int)BatteryWarnSlider.Value;
        App.Settings.BatteryPollSeconds = (int)BatteryPollSlider.Value;
        App.Settings.Save();
    }

    private void Delay_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.Settings.CommandDelayMs = (int)DelaySlider.Value;
        App.Settings.Save();
    }

    private void CheckUpdates_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        CheckNow.IsEnabled = CheckUpdates.IsChecked == true;
        ReleaseCheck.SetEnabled(CheckUpdates.IsChecked == true);
    }

    private async void CheckNow_Click(object sender, RoutedEventArgs e)
    {
        CheckNow.IsEnabled = false;
        CheckHint.Text = "Checking…";
        bool ok = await ReleaseCheck.CheckAsync();
        CheckHint.Text = !ok ? "Couldn't reach GitHub. Try again later."
            : ReleaseCheck.Available is { } v ? $"Version {v} is out. You have {ReleaseCheck.Current}."
            : $"You have the newest version ({ReleaseCheck.Current}).";
        CheckNow.IsEnabled = CheckUpdates.IsChecked == true;
    }

    private async void ShowUpdateState()
    {
        var folder = Updater.SourceFolder;
        // Updates are built from the project folder, so this row only shows where that folder is known
        // (installed with install.cmd, or picked before). Copies installed from the setup file don't have it.
        var shown = folder is null ? Visibility.Collapsed : Visibility.Visible;
        UpdatesRow.Visibility = shown;
        if (folder is null) return;
        UpdateHint.Text = $"From {folder}. Checking for changes…";
        var installed = Updater.InstalledAt;
        var newest = await Task.Run(() => Updater.NewestSource(folder));
        bool newer = installed is null || newest > installed.Value.AddSeconds(5);
        UpdateTitle.Text = installed is null ? "Install FlayKey Studio" : newer ? "Update available" : "Up to date";
        UpdateHint.Text = (installed is null ? "Not installed yet. "
                              : newer ? $"The code changed {newest:d MMM HH:mm}; the installed copy is from {installed:d MMM HH:mm}. "
                              : $"The installed copy ({installed:d MMM HH:mm}) has the latest code. ")
                          + $"Installing closes FlayKey, runs the tests, builds and installs from {folder}, then starts it again. Settings are kept.";
    }

    private void UpdateFolder_Click(object sender, RoutedEventArgs e) => PickSourceFolder();

    private string? PickSourceFolder()
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Pick the FlayKey Studio project folder (the one with scripts\\install.cmd)" };
        if (Updater.SourceFolder is { } current) dlg.InitialDirectory = current;
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return null;
        var folder = dlg.FolderName;
        // Also accept a folder inside the project, e.g. src or scripts.
        for (var d = new System.IO.DirectoryInfo(folder); d is not null; d = d.Parent)
            if (Updater.IsSourceFolder(d.FullName)) { folder = d.FullName; break; }
        if (!Updater.IsSourceFolder(folder))
        {
            MessageBox.Show(Window.GetWindow(this), "That folder doesn't have scripts\\install.cmd and src\\KeyboardStudio in it.", "FlayKey Studio",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
        App.Settings.SourceFolder = folder;
        App.Settings.Save();
        ShowUpdateState();
        return folder;
    }

    private void Update_Click(object sender, RoutedEventArgs e)
    {
        var folder = Updater.SourceFolder ?? PickSourceFolder();
        if (folder is null) return;
        if (App.Devices.Any(d => d.Service.IsBusy))
        {
            UpdateHint.Text = "The keyboard is busy (sending settings or a picture). Try again when it's done.";
            return;
        }
        var answer = MessageBox.Show(Window.GetWindow(this),
            "FlayKey Studio closes, a window runs the tests, builds and installs the new version, then FlayKey starts again. " +
            "If something fails, your current version stays and starts again.\n\nInstall the update now?",
            "Install update", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK) return;
        try
        {
            Updater.Start(folder);
        }
        catch (Exception ex)
        {
            UpdateHint.Text = "Couldn't start the update: " + ex.Message;
            return;
        }
        ((App)Application.Current).ExitApp();
    }

    private void OpenData_Click(object sender, RoutedEventArgs e)
    {
        System.IO.Directory.CreateDirectory(AppSettings.Folder);
        Process.Start(new ProcessStartInfo("explorer.exe", AppSettings.Folder) { UseShellExecute = true });
    }
}
