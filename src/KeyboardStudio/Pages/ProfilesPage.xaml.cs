using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using KeyboardStudio.Controls;
using KeyboardStudio.Services;
using Microsoft.Win32;

namespace KeyboardStudio.Pages;

public partial class ProfilesPage : UserControl
{
    private readonly DeviceContext _device = App.ActiveDevice;

    private DeviceSettings Settings => _device.Settings;
    private KeyboardService Keyboard => _device.Service;

    public ProfilesPage()
    {
        InitializeComponent();
        AutoSwitchBox.IsChecked = Settings.AutoSwitchProfiles;
        // Static events: subscribe only while shown, so cached pages of another keyboard don't keep reacting.
        Loaded += (_, _) =>
        {
            DeviceSettings.Saved += OnSaved;
            BackupStore.Changed += OnBackupsChanged;
            ProfileManager.DataReplaced += OnReplaced;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            DeviceSettings.Saved -= OnSaved;
            BackupStore.Changed -= OnBackupsChanged;
            ProfileManager.DataReplaced -= OnReplaced;
        };
    }

    private void OnSaved(DeviceSettings s)
    {
        if (s != Settings) return;
        RefreshSections();
        RefreshProfiles();
    }

    private void OnBackupsChanged() => RefreshBackups();

    private void OnReplaced(DeviceContext d)
    {
        if (d == _device) Refresh();
    }

    private void Refresh()
    {
        RefreshSections();
        RefreshProfiles();
        RefreshBackups();
    }

    // ------------------------------------------------------------ on the keyboard

    private void RefreshSections()
    {
        SectionGrid.Children.Clear();
        SectionGrid.RowDefinitions.Clear();
        var current = Settings.CurrentSetup();
        int row = 0;
        foreach (var s in KeyboardSetup.AllSections)
        {
            SectionGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var name = new TextBlock { Text = SectionLabel(s, current), Margin = new Thickness(0, 3, 12, 3) };
            Grid.SetRow(name, row);
            SectionGrid.Children.Add(name);

            var state = Settings.StateOf(s, current);
            var text = new TextBlock
            {
                Margin = new Thickness(0, 3, 0, 3), TextWrapping = TextWrapping.Wrap,
                Text = state switch
                {
                    SectionState.Sent => "✓ On the keyboard",
                    SectionState.NotSent => "● Changed here, not sent yet",
                    SectionState.NotOnAKey => "Nothing to send: the changed macros aren't on a key",
                    _ => "Unknown: not sent since backups were added",
                },
            };
            text.SetResourceReference(TextBlock.ForegroundProperty, state switch
            {
                SectionState.Sent => "Good",
                SectionState.NotSent => "Warn",
                _ => "Fg2",
            });
            AutomationProperties.SetName(text, $"{KeyboardSetup.Name(s)}: {text.Text}");
            // A label in the state's color: a faint fill of the same color behind the text.
            text.Margin = new Thickness(10, 2, 10, 3);
            var fill = new Border { CornerRadius = new CornerRadius(10), Opacity = 0.14 };
            fill.SetResourceReference(Border.BackgroundProperty, state switch
            {
                SectionState.Sent => "Good",
                SectionState.NotSent => "Warn",
                _ => "Fg2",
            });
            var chip = new Grid { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 3, 0, 3) };
            chip.Children.Add(fill);
            chip.Children.Add(text);
            name.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(chip, row);
            Grid.SetColumn(chip, 1);
            SectionGrid.Children.Add(chip);
            row++;
        }
        SendButton.IsEnabled = Settings.NotSent().Count > 0;
    }

    private static string SectionLabel(SetupSection s, KeyboardSetup current) => s switch
    {
        SetupSection.Lighting => current.Lighting == LightingKind.PerKey ? "Lighting (per-key colors)" : "Lighting (effect)",
        _ => KeyboardSetup.Name(s),
    };

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        SendStatus.Text = "Sending…";
        SendStatus.Text = await SendChanges.RunAsync(Window.GetWindow(this), _device) ?? "";
    }

    // ------------------------------------------------------------ profiles

    private static readonly (ProfileKind Kind, string Title, string Hint, string New)[] Groups =
    [
        (ProfileKind.General, "General profiles", "A pair: one lighting profile and one keys & macros profile. Switching writes only the part that differs.", "New general profile from current setup"),
        (ProfileKind.Lighting, "Lighting profiles", "Colors and effects. Give one apps to switch to it while they're in front.", "New lighting profile from current colors"),
        (ProfileKind.Keys, "Keys & macros profiles", "Key remaps, macros and keyboard options. Only switched by hand: each switch rewrites the keyboard's memory.", "New keys profile from current keys"),
    ];

    private void RefreshProfiles()
    {
        ProfileList.Children.Clear();
        foreach (var (kind, title, hint, newText) in Groups)
        {
            var group = new StackPanel { Margin = new Thickness(0, 6, 0, 8) };
            group.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 0) });
            group.Children.Add(new TextBlock { Text = hint, Style = (Style)FindResource("Hint"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
            foreach (var p in Settings.ProfilesOf(kind)) group.Children.Add(ProfileCard(p));
            var add = MakeButton(newText, () => NewProfile(kind), id: $"profile-new-{kind.ToString().ToLowerInvariant()}");
            add.HorizontalAlignment = HorizontalAlignment.Left;
            add.Margin = new Thickness(0, 2, 0, 0);
            group.Children.Add(add);
            ProfileList.Children.Add(group);
        }
    }

    private Border ProfileCard(Profile p)
    {
        var profile = p;
        bool active = p.Kind == ProfileKind.General ? Settings.ActiveProfile == p.Name : Settings.IsActive(p);
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(new TextBlock { Text = p.Name, FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal });
        string detail = p.Kind switch
        {
            ProfileKind.Lighting => p.Apps.Count == 0 ? "no apps" : "apps: " + string.Join(", ", p.Apps),
            ProfileKind.Keys => UsedBy(p) is { Count: > 0 } users ? "used by " + string.Join(", ", users) : "not used by a general profile",
            _ => "",
        };
        if (active || detail.Length > 0)
            info.Children.Add(new TextBlock { Style = (Style)FindResource("Hint"), TextWrapping = TextWrapping.Wrap, Text = (active ? "Active" : "") + (active && detail.Length > 0 ? " · " : "") + detail });
        if (p.Kind == ProfileKind.General) info.Children.Add(PairPicker(p, active));

        var buttons = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        bool fullyActive = active && (p.Kind != ProfileKind.General || Settings.PartsOf(p) is var (l, k) && (l is null || Settings.IsActive(l)) && (k is null || Settings.IsActive(k)));
        buttons.Children.Add(MakeButton(fullyActive ? "Active" : "Switch", async () => await Switch(profile), !fullyActive, primary: !fullyActive, id: $"profile-switch-{p.Kind}-{p.Name}"));
        if (p.Kind == ProfileKind.Lighting) buttons.Children.Add(MakeButton("Apps…", () => EditApps(profile)));
        buttons.Children.Add(MakeButton("Rename", () => Rename(profile)));
        buttons.Children.Add(MakeButton("Export…", () => ExportProfile(profile)));
        buttons.Children.Add(MakeButton("Delete", () => Delete(profile)));

        var dock = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Right);
        dock.Children.Add(buttons);
        dock.Children.Add(info);
        var card = new Border { Padding = new Thickness(12, 8, 8, 8), Margin = new Thickness(0, 0, 0, 6), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Child = dock };
        card.SetResourceReference(Border.BackgroundProperty, "Bg2");
        card.SetResourceReference(Border.BorderBrushProperty, active ? "Accent" : "Line");
        AutomationProperties.SetName(card, $"Profile {p.Name}");
        return card;
    }

    /// <summary>A general profile's two choices: which lighting profile and which keys profile it uses.</summary>
    private UIElement PairPicker(Profile g, bool active)
    {
        var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var kind in new[] { ProfileKind.Lighting, ProfileKind.Keys })
        {
            row.Children.Add(new TextBlock { Text = kind == ProfileKind.Lighting ? "Lighting" : "Keys & macros", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            var box = new ComboBox { MinWidth = 170, Margin = new Thickness(0, 0, 16, 0) };
            AutomationProperties.SetName(box, $"{g.Name}: {(kind == ProfileKind.Lighting ? "lighting" : "keys & macros")} profile");
            box.Items.Add(new ComboBoxItem { Content = "(keep the current one)", Tag = null });
            foreach (var p in Settings.ProfilesOf(kind)) box.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p.Name });
            string? chosen = kind == ProfileKind.Lighting ? g.LightingProfile : g.KeyProfile;
            box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string?)i.Tag == chosen) ?? box.Items[0];
            var pickKind = kind;
            box.SelectionChanged += async (_, _) =>
            {
                if (box.SelectedItem is not ComboBoxItem item) return;
                string? name = (string?)item.Tag;
                if (pickKind == ProfileKind.Lighting) g.LightingProfile = name;
                else g.KeyProfile = name;
                Settings.Save();
                // On the active general profile the choice goes onto the keyboard right away (only that part).
                if (active && Settings.Find(pickKind, name) is { } part) await Switch(part);
                else RefreshProfiles();
            };
            row.Children.Add(box);
        }
        return row;
    }

    private List<string> UsedBy(Profile p) =>
        Settings.ProfilesOf(ProfileKind.General).Where(g => (p.Kind == ProfileKind.Lighting ? g.LightingProfile : g.KeyProfile) == p.Name).Select(g => g.Name).ToList();

    private Button MakeButton(string text, Action click, bool enabled = true, bool primary = false, string? id = null)
    {
        var b = new Button { Content = text, Margin = new Thickness(6, 2, 0, 2), Padding = new Thickness(10, 5, 10, 5), IsEnabled = enabled };
        if (primary) b.Style = (Style)FindResource("Primary");
        if (id is not null) AutomationProperties.SetAutomationId(b, id);
        b.Click += (_, _) => click();
        return b;
    }

    private async Task Switch(Profile p)
    {
        // Leaving a keys & macros profile with macro changes not saved yet.
        if (p.Kind != ProfileKind.Lighting && Settings.MacrosUnsaved && Settings.PartsOf(p).Keys is { } keys && !Settings.IsActive(keys))
        {
            var answer = MessageBox.Show(Window.GetWindow(this), $"Save the macro changes in “{Settings.ActiveKeyProfile}” first?\n\nNo leaves that profile as it was saved.",
                "FlayKey Studio", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel) return;
            if (answer == MessageBoxResult.Yes) Settings.SaveMacros();
        }
        // Likewise for lighting changes not saved yet.
        if (p.Kind != ProfileKind.Keys && Settings.Unsaved(SetupSection.Lighting) && Settings.PartsOf(p).Lighting is { } light && !Settings.IsActive(light))
        {
            var answer = MessageBox.Show(Window.GetWindow(this), $"Save the lighting changes in “{Settings.ActiveLightingProfile}” first?\n\nNo leaves that profile as it was saved.",
                "FlayKey Studio", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel) return;
            if (answer == MessageBoxResult.Yes) Settings.SaveSection(SetupSection.Lighting);
        }
        if (Keyboard.IsConnected)
        {
            var sections = Keyboard.SectionsToSend(Profile.Part(Settings.SetupOf(p), p.Kind));
            ProfileStatus.Text = sections.Count == 0 ? $"Switching to \"{p.Name}\"…" : $"Switching to \"{p.Name}\": writing {List(sections)}…";
        }
        ProfileStatus.Text = (await ProfileManager.SwitchAsync(_device, p)).Message;
        RefreshProfiles();
    }

    private void NewProfile(ProfileKind kind)
    {
        int n = Settings.ProfilesOf(kind).Count();
        string suggested = kind switch
        {
            ProfileKind.Lighting => n == 0 ? "My colors" : $"Colors {n + 1}",
            ProfileKind.Keys => n == 0 ? "My keys" : $"Keys {n + 1}",
            _ => n == 0 ? "Default" : $"Profile {n + 1}",
        };
        var name = Prompt.Ask(Window.GetWindow(this), $"Name for the new {Profile.KindName(kind)} profile", suggested);
        if (string.IsNullOrWhiteSpace(name)) return;
        Settings.Save(); // keep the current edits in the profiles being left
        Profile p;
        if (kind == ProfileKind.General)
        {
            // A pair of what's on now; parts that have no profile yet get one, copied from the pages.
            var lighting = Settings.ActiveOf(ProfileKind.Lighting) ?? AddPart(ProfileKind.Lighting, $"{name} colors");
            var keys = Settings.ActiveOf(ProfileKind.Keys) ?? AddPart(ProfileKind.Keys, Settings.ProfilesOf(ProfileKind.Keys).Any() ? $"{name} keys" : "My keys");
            p = new Profile { Name = ProfileManager.UniqueName(Settings, name, kind), Kind = kind, LightingProfile = lighting.Name, KeyProfile = keys.Name };
            Settings.Profiles.Add(p);
        }
        else
        {
            p = AddPart(kind, name);
        }
        // It is a copy of what the pages show, so making it active changes nothing on the keyboard.
        Settings.Activate(kind, p.Name);
        AutoSwitcher.NoteManual(_device);
        Settings.Save();
        ProfileStatus.Text = $"Saved \"{p.Name}\". It's active now: edits on the other pages go into it.";
    }

    private Profile AddPart(ProfileKind kind, string name)
    {
        var p = new Profile { Name = ProfileManager.UniqueName(Settings, name, kind), Kind = kind, Setup = Profile.Part(Settings.CurrentSetup(), kind) };
        Settings.Profiles.Add(p);
        Settings.Activate(kind, p.Name);
        return p;
    }

    private void EditApps(Profile p)
    {
        var result = AppListDialog.Ask(Window.GetWindow(this), p.Name, p.Apps);
        if (result is null) return;
        // An app can only pick one lighting profile.
        foreach (var other in Settings.ProfilesOf(ProfileKind.Lighting).Where(o => o != p))
            other.Apps.RemoveAll(result.Contains);
        bool added = result.Except(p.Apps).Any();
        p.Apps = result;
        // Adding an app means it should switch: turn automatic switching on (it stays off if turned off by hand and
        // the list only lost apps or stayed the same).
        bool turnedOn = added && !Settings.AutoSwitchProfiles;
        if (turnedOn)
        {
            Settings.AutoSwitchProfiles = true;
            AutoSwitchBox.IsChecked = true;
            AutoSwitcher.NoteManual(_device);
        }
        Settings.Save();
        ProfileStatus.Text = result.Count == 0 ? $"\"{p.Name}\" has no apps." : $"\"{p.Name}\" is picked for: {string.Join(", ", result)}.";
        if (turnedOn) ProfileStatus.Text += " Automatic switching is on now.";
        else if (result.Count > 0 && !Settings.AutoSwitchProfiles) ProfileStatus.Text += " Turn on automatic switching below to use it.";
    }

    private void Rename(Profile p)
    {
        var name = Prompt.Ask(Window.GetWindow(this), "Rename profile", p.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        bool active = Settings.ActiveName(p.Kind) == p.Name;
        string old = p.Name;
        p.Name = ProfileManager.UniqueName(Settings, name, p.Kind, except: p);
        // General profiles point to their parts by name.
        foreach (var g in Settings.ProfilesOf(ProfileKind.General))
        {
            if (p.Kind == ProfileKind.Lighting && g.LightingProfile == old) g.LightingProfile = p.Name;
            if (p.Kind == ProfileKind.Keys && g.KeyProfile == old) g.KeyProfile = p.Name;
        }
        if (active)
        {
            if (p.Kind == ProfileKind.General) Settings.ActiveProfile = p.Name;
            else Settings.Activate(p.Kind, p.Name);
            AutoSwitcher.NoteManual(_device);
        }
        Settings.Save();
    }

    private void Delete(Profile p)
    {
        if (p.Kind != ProfileKind.General && UsedBy(p) is { Count: > 0 } users)
        {
            MessageBox.Show(Window.GetWindow(this), $"\"{p.Name}\" is used by {string.Join(", ", users.Select(u => $"\"{u}\""))}. Pick another {Profile.KindName(p.Kind)} profile there first.",
                "FlayKey Studio", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!Confirm($"Delete the profile \"{p.Name}\"?\n\nNothing on the keyboard changes.")) return;
        bool active = Settings.ActiveName(p.Kind) == p.Name;
        Settings.Profiles.Remove(p);
        if (active)
        {
            if (p.Kind == ProfileKind.General) Settings.ActiveProfile = null;
            else Settings.Activate(p.Kind, null);
        }
        Settings.Save();
        ProfileStatus.Text = $"Deleted \"{p.Name}\".";
    }

    private void ImportProfile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = SetupFile.Filter, Title = "Import a FlayKey Studio setup" };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            var f = SetupFile.Read(dlg.FileName, _device.Model);
            var name = string.IsNullOrWhiteSpace(f.Name) ? Path.GetFileNameWithoutExtension(dlg.FileName) : f.Name;
            var apps = f.Apps.Select(AutoSwitcher.NormalizeApp).Where(a => a.Length > 0).Distinct().ToList();
            var parts = new List<string>();
            Profile? lighting = null, keys = null;
            if (Profile.Part(f.Setup, ProfileKind.Lighting).Sections.Any())
            {
                foreach (var other in Settings.ProfilesOf(ProfileKind.Lighting)) other.Apps.RemoveAll(apps.Contains);
                lighting = new Profile { Name = ProfileManager.UniqueName(Settings, name, ProfileKind.Lighting), Kind = ProfileKind.Lighting, Setup = Profile.Part(f.Setup, ProfileKind.Lighting), Apps = apps };
                Settings.Profiles.Add(lighting);
                parts.Add($"lighting \"{lighting.Name}\"");
            }
            if (Profile.Part(f.Setup, ProfileKind.Keys).Sections.Any())
            {
                keys = new Profile { Name = ProfileManager.UniqueName(Settings, name, ProfileKind.Keys), Kind = ProfileKind.Keys, Setup = Profile.Part(f.Setup, ProfileKind.Keys) };
                Settings.Profiles.Add(keys);
                parts.Add($"keys & macros \"{keys.Name}\"");
            }
            if (lighting is not null && keys is not null)
            {
                var g = new Profile { Name = ProfileManager.UniqueName(Settings, name, ProfileKind.General), Kind = ProfileKind.General, LightingProfile = lighting.Name, KeyProfile = keys.Name };
                Settings.Profiles.Add(g);
                parts.Add($"general \"{g.Name}\" pairing them");
            }
            Settings.Save();
            ProfileStatus.Text = parts.Count == 0 ? "The file holds nothing to import." : $"Imported {string.Join(", ", parts)}. Nothing was sent; press Switch to use it.";
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            ProfileStatus.Text = "Couldn't import: " + ex.Message;
        }
    }

    private void ExportProfile(Profile p) =>
        Export(p.Name, p.Kind != ProfileKind.General && Settings.IsActive(p) ? Profile.Part(Settings.CurrentSetup(), p.Kind) : Settings.SetupOf(p), p.Apps, ProfileStatus);

    private void Export_Click(object sender, RoutedEventArgs e) =>
        Export(Settings.ActiveProfile ?? $"{_device.Model.ShortName} setup", Settings.CurrentSetup(), Settings.ActiveOf(ProfileKind.Lighting)?.Apps ?? new(), BackupStatus);

    private void Export(string name, KeyboardSetup setup, List<string> apps, TextBlock status)
    {
        var safe = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var dlg = new SaveFileDialog
        {
            Filter = SetupFile.Filter, DefaultExt = SetupFile.Extension, Title = "Export setup",
            FileName = $"{_device.Model.ShortName} - {safe}{SetupFile.Extension}",
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            new SetupFile { Model = _device.Model.Id, Name = name, Apps = apps.ToList(), Setup = setup }.Write(dlg.FileName);
            status.Text = $"Saved to {dlg.FileName}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            status.Text = "Couldn't save: " + ex.Message;
        }
    }

    private void AutoSwitch_Click(object sender, RoutedEventArgs e)
    {
        Settings.AutoSwitchProfiles = AutoSwitchBox.IsChecked == true;
        if (Settings.AutoSwitchProfiles) AutoSwitcher.NoteManual(_device);
        Settings.Save();
        if (Settings.AutoSwitchProfiles && !Settings.Profiles.Any(x => x.Apps.Count > 0))
            ProfileStatus.Text = "On. Use \"Apps…\" on a profile to pick the apps that switch to it.";
    }

    // ------------------------------------------------------------ backups

    private void RefreshBackups()
    {
        BackupList.Children.Clear();
        var backups = Keyboard.Backups.List();
        NoBackups.Visibility = backups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UndoButton.IsEnabled = backups.Count > 0;
        foreach (var b in backups.Take(20))
        {
            var backup = b;
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock { Text = $"{When(b.Time)}  ·  before \"{b.Reason}\"" });
            info.Children.Add(new TextBlock { Style = (Style)FindResource("Hint"), Text = "Changed: " + List(b.Changed) });
            var buttons = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            buttons.Children.Add(MakeButton("Restore", async () => await Restore(backup)));
            buttons.Children.Add(MakeButton("Save as profile", () => SaveAsProfile(backup)));
            var dock = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(buttons, Dock.Right);
            dock.Children.Add(buttons);
            dock.Children.Add(info);
            BackupList.Children.Add(dock);
        }
        if (backups.Count > 20)
            BackupList.Children.Add(new TextBlock { Style = (Style)FindResource("Hint"), Text = $"…and {backups.Count - 20} older ones." });
    }

    private static string When(DateTime t) =>
        t.Date == DateTime.Today ? $"Today {t:HH:mm}" : t.Date == DateTime.Today.AddDays(-1) ? $"Yesterday {t:HH:mm}" : t.ToString("g");

    private async void Undo_Click(object sender, RoutedEventArgs e)
    {
        var newest = Keyboard.Backups.List().FirstOrDefault();
        if (newest is not null) await Restore(newest);
    }

    private async Task Restore(Backup b)
    {
        // What the pages would show after restoring: the backup's sections over the current setup.
        var preview = Settings.CurrentSetup();
        foreach (var s in b.Setup.Sections) preview.CopySection(b.Setup, s);
        var sections = Keyboard.SectionsToSend(preview);
        var unsent = Settings.NotSent().Where(s => b.Setup.Has(s)).ToList();

        string msg = $"Go back to the setup from {When(b.Time)}?";
        msg += Keyboard.IsConnected
            ? sections.Count > 0 ? $"\n\nThis writes {List(sections)} to the keyboard. What's on it now is backed up first, so you can undo this too." : "\n\nThe keyboard already has it."
            : "\n\nThe keyboard isn't connected by USB, so it's only loaded into the app for now.";
        if (unsent.Count > 0) msg += $"\n\nYour unsent changes to {List(unsent)} will be replaced.";
        var actives = Enum.GetValues<ProfileKind>().Select(Settings.ActiveOf).OfType<Profile>().Select(p => $"\"{p.Name}\"").ToList();
        if (actives.Count > 0) msg += $"\n\nThe active profile{(actives.Count > 1 ? "s" : "")} {string.Join(" and ", actives)} will hold this setup.";
        if (!Confirm(msg)) return;

        BackupStatus.Text = "Restoring…";
        BackupStatus.Text = await ProfileManager.RestoreAsync(_device, b);
    }

    private void SaveAsProfile(Backup b)
    {
        var name = Prompt.Ask(Window.GetWindow(this), "Name for the profile", $"Backup {b.Time:yyyy-MM-dd HH.mm}");
        if (string.IsNullOrWhiteSpace(name)) return;
        // Sections the backup doesn't know come from the current setup, so the profile is complete.
        var setup = Settings.CurrentSetup();
        foreach (var s in b.Setup.Sections) setup.CopySection(b.Setup, s);
        // A lighting profile and a keys profile, paired by a general one.
        var lighting = new Profile { Name = ProfileManager.UniqueName(Settings, name, ProfileKind.Lighting), Kind = ProfileKind.Lighting, Setup = Profile.Part(setup, ProfileKind.Lighting) };
        var keys = new Profile { Name = ProfileManager.UniqueName(Settings, name, ProfileKind.Keys), Kind = ProfileKind.Keys, Setup = Profile.Part(setup, ProfileKind.Keys) };
        var p = new Profile { Name = ProfileManager.UniqueName(Settings, name), Kind = ProfileKind.General, LightingProfile = lighting.Name, KeyProfile = keys.Name };
        Settings.Profiles.AddRange([lighting, keys, p]);
        Settings.Save();
        BackupStatus.Text = $"Saved as general profile \"{p.Name}\" (with its own lighting and keys profiles). Nothing was sent.";
    }

    // ------------------------------------------------------------ helpers

    private static string List(IEnumerable<SetupSection> sections)
    {
        var names = sections.Select(s => KeyboardSetup.Name(s).ToLowerInvariant()).ToList();
        if (names.Count == 0) return "nothing";
        return names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];
    }

    private bool Confirm(string msg) =>
        MessageBox.Show(Window.GetWindow(this), msg, "FlayKey Studio", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;
}
