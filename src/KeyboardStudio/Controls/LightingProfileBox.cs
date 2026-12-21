using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using KeyboardStudio.Services;

namespace KeyboardStudio.Controls;

/// <summary>
/// The lighting profile being edited, as one strip at the top of the Per-key colors and Built-in effects tabs: pick
/// another (switches to it), whether the changes are saved, Save (into the profile only: the bar at the bottom of the
/// window writes to the keyboard), Undo, New…, and Live only with "Put on the keyboard" (the one write of its own,
/// since live-only lighting is never offered by the bar).
/// </summary>
public sealed class LightingProfileBox : Border
{
    private readonly ComboBox _box = new() { Width = 220, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _state = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), FontWeight = FontWeights.SemiBold };
    private readonly Button _save = new() { Content = "Save", MinWidth = 72, Margin = new Thickness(8, 0, 0, 0) };
    private readonly Button _undo = new() { Content = "Undo", Margin = new Thickness(8, 0, 0, 0), ToolTip = "Back to what is saved in this profile" };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
    private readonly TextBlock _uses = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
    private readonly Button _put = new()
    {
        Content = "Put on the keyboard", Padding = new Thickness(18, 8, 18, 8), Margin = new Thickness(12, 0, 0, 0),
        ToolTip = "Write these colors to the keyboard once, so it shows them with the app closed too",
    };
    private readonly CheckBox _liveOnly = new()
    {
        Content = "Live only", Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        ToolTip = "On: the app shows your per-key colors while it runs, and saving or switching profiles writes nothing to the keyboard. With the app closed, the keyboard shows what is stored on it.",
    };
    private bool _loading;

    /// <summary>The lighting in the settings changed (switch, undo, new): the page shows it again.</summary>
    public event Action? Reloaded;

    /// <summary>On the Per-key colors page (else the Effects page): says when editing here changes what the profile uses.</summary>
    public bool ForPerKey { get; set; }

    /// <summary>On the Live effects tab: a profile that keeps no live effect yet can take the one playing (Save).</summary>
    public bool ForLive { get; set; }

    public LightingProfileBox()
    {
        SetResourceReference(StyleProperty, "Card");
        _status.SetResourceReference(StyleProperty, "Hint");
        // The status line takes no room while it has nothing to say.
        System.ComponentModel.DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock))
            .AddValueChanged(_status, (_, _) => _status.Visibility = string.IsNullOrEmpty(_status.Text) ? Visibility.Collapsed : Visibility.Visible);
        _uses.SetResourceReference(StyleProperty, "Hint");
        _put.SetResourceReference(StyleProperty, "Primary");
        AutomationProperties.SetName(_box, "Lighting profile being edited");
        AutomationProperties.SetAutomationId(_save, "lighting-save");
        AutomationProperties.SetAutomationId(_put, "lighting-put");
        AutomationProperties.SetName(_liveOnly, "Live only lighting");
        var title = new TextBlock { Text = "Profile", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), FontWeight = FontWeights.SemiBold };
        var newButton = new Button { Content = "New…", Margin = new Thickness(8, 0, 0, 0), ToolTip = "A new lighting profile from what you see now" };
        // One row: [Profile ▾  state  uses]  ...  [Save Undo New…  Live only  Put on the keyboard]; it wraps on narrow windows.
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var e in new UIElement[] { _save, _undo, newButton, _liveOnly, _put }) right.Children.Add(e);
        var left = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var e in new UIElement[] { title, _box, _state, _uses }) left.Children.Add(e);
        var row = new DockPanel();
        DockPanel.SetDock(right, Dock.Right);
        row.Children.Add(right);
        row.Children.Add(left);
        var panel = new StackPanel();
        panel.Children.Add(row);
        panel.Children.Add(_status);
        Padding = new Thickness(16, 12, 16, 12);
        Child = panel;

        _box.SelectionChanged += async (_, _) => await PickAsync();
        _save.Click += (_, _) => Save();
        _undo.Click += async (_, _) => await UndoAsync();
        _put.Click += async (_, _) => await PutAsync();
        _liveOnly.Click += (_, _) => { S.LiveOnlyLighting = _liveOnly.IsChecked == true; S.Save(); Refresh(); };
        newButton.Click += (_, _) => New();
        IsVisibleChanged += (_, _) => { if (IsVisible) Refresh(); };
        // Saved anywhere (the other lighting page, the Profiles page, a switch): show it here too.
        void OnSaved(DeviceSettings s) { if (s == S) Dispatcher.BeginInvoke(Refresh); }
        Loaded += (_, _) => DeviceSettings.Saved += OnSaved;
        Unloaded += (_, _) => DeviceSettings.Saved -= OnSaved;
        Refresh();
    }

    private static DeviceSettings S => App.Device;
    private static DeviceContext? Context => App.Devices.FirstOrDefault(d => d.Settings == App.Device);

    /// <summary>Shows the profiles and the saved / on-the-keyboard state; call after every change on the page.</summary>
    public void Refresh()
    {
        _loading = true;
        _box.Items.Clear();
        foreach (var p in S.ProfilesOf(ProfileKind.Lighting)) _box.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p.Name });
        if (_box.Items.Count == 0) _box.Items.Add(new ComboBoxItem { Content = "(none yet)", Tag = null, IsEnabled = false });
        _box.SelectedItem = _box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string?)i.Tag == S.ActiveLightingProfile);
        _loading = false;

        // One lighting profile holds either per-key colors or an effect: say which, and what editing here does.
        bool perKey = S.ActiveLighting == LightingKind.PerKey;
        string effect = Sonix.Keyboard.LightMode.For(App.Model).FirstOrDefault(m => m.Id == S.Light.Mode)?.Name ?? "an effect";
        _uses.Text = ForLive
            ? S.ActiveOf(ProfileKind.Lighting) is not { } lp ? "" : lp.Setup.Live is null ? "Keeps no live effect yet" : "Keeps its own live effect"
            : perKey ? "Per-key colors" : $"Effect: {effect}";
        _uses.ToolTip = ForLive ? "Switching to this profile plays its live effect (or stops it). Flares stay the same in every profile."
            : ForPerKey && !perKey ? "Painting switches this profile to per-key colors."
            : !ForPerKey && perKey ? "Picking an effect switches this profile to that effect." : null;

        // A profile from before live effects were kept: on the Live tab, Save adds the effect to it.
        bool noLook = ForLive && S.ActiveOf(ProfileKind.Lighting) is { Setup.Live: null };
        bool unsaved = S.Unsaved(SetupSection.Lighting) || noLook;
        bool onKeyboard = S.StateOf(SetupSection.Lighting) == SectionState.Sent;
        bool live = ProfileManager.LiveOnly(Context);
        bool inProfile = S.ActiveLightingProfile is not null;
        _state.Text = unsaved ? "● Unsaved" : !inProfile ? "Not in a profile" : onKeyboard ? "✓ Saved · on the keyboard" : live ? "✓ Saved · shown live" : "✓ Saved";
        _state.SetResourceReference(TextBlock.ForegroundProperty, unsaved || !inProfile ? "Warn" : "Good");
        // Save only stores in the profile; writing is the bar at the bottom of the window (or Put on the keyboard, live only).
        _save.Content = unsaved ? "Save" : "Saved";
        _save.IsEnabled = unsaved && inProfile;
        _save.ToolTip = inProfile ? "Keep these changes in the profile" : "Make a profile first (New…)";
        // Both are about the keyboard's own lighting: the Live tab writes nothing.
        _put.Visibility = !ForLive && live && !onKeyboard ? Visibility.Visible : Visibility.Collapsed;
        _undo.IsEnabled = unsaved && !noLook;
        _liveOnly.IsChecked = S.LiveOnlyLighting;
        _liveOnly.Visibility = !ForLive && Context?.Live is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Into the profile only: writing to the keyboard is the bar at the bottom of the window.</summary>
    private void Save()
    {
        S.SaveSection(SetupSection.Lighting);
        _status.Text = "";
        Refresh();
    }

    private async Task UndoAsync()
    {
        if (MessageBox.Show(Window.GetWindow(this), "Undo every lighting change since the last Save?", "KeyGlow Studio",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        S.UndoSection(SetupSection.Lighting);
        Reloaded?.Invoke();
        // Changes that were already written (Apply changes instantly): the saved lighting goes back on the keyboard too.
        if (S.StateOf(SetupSection.Lighting) == SectionState.NotSent && App.Keyboard.IsConnected && !ProfileManager.LiveOnly(Context))
        {
            _status.Text = "Back to the saved lighting. Putting it back on the keyboard…";
            Refresh();
            bool ok = await App.Keyboard.SendSetupAsync(Profile.Part(S.CurrentSetup(), ProfileKind.Lighting), "Lighting");
            _status.Text = ok ? "Back to the saved lighting, on the keyboard too." : App.Keyboard.Status;
        }
        else _status.Text = "Back to the saved lighting.";
        Refresh();
    }

    /// <summary>Live only: writes the colors once, so the keyboard shows them without the app too.</summary>
    private async Task PutAsync()
    {
        if (!App.Keyboard.IsConnected)
        {
            _status.Text = "The keyboard isn't connected by USB.";
            return;
        }
        _status.Text = "Writing these colors to the keyboard…";
        bool ok = await App.Keyboard.SendSetupAsync(Profile.Part(S.CurrentSetup(), ProfileKind.Lighting), "Lighting");
        _status.Text = ok ? "On the keyboard: it shows these colors without the app too." : App.Keyboard.Status;
        Refresh();
    }

    /// <summary>Unsaved lighting before leaving the profile: save it, leave it, or stay. False means stay.</summary>
    private bool AskToSave()
    {
        if (!S.Unsaved(SetupSection.Lighting)) return true;
        var answer = MessageBox.Show(Window.GetWindow(this), $"Save the lighting changes in “{S.ActiveLightingProfile}” first?\n\nNo leaves that profile as it was saved.",
            "KeyGlow Studio", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Cancel) return false;
        if (answer == MessageBoxResult.Yes) S.SaveSection(SetupSection.Lighting);
        return true;
    }

    private async Task PickAsync()
    {
        if (_loading || _box.SelectedItem is not ComboBoxItem { Tag: string name } || name == S.ActiveLightingProfile) return;
        if (Context is not { } d || S.Find(ProfileKind.Lighting, name) is not { } target || !AskToSave())
        {
            Refresh();
            return;
        }
        _status.Text = $"Switching to “{name}”…";
        _box.IsEnabled = false;
        try { _status.Text = (await ProfileManager.SwitchAsync(d, target)).Message; }
        finally { _box.IsEnabled = true; }
        Reloaded?.Invoke();
        Refresh();
    }

    private void New()
    {
        if (!AskToSave()) return;
        int n = S.ProfilesOf(ProfileKind.Lighting).Count();
        var name = Prompt.Ask(Window.GetWindow(this), "Name for the new lighting profile", n == 0 ? "My colors" : $"Colors {n + 1}");
        if (string.IsNullOrWhiteSpace(name)) return;
        var p = new Profile { Name = ProfileManager.UniqueName(S, name, ProfileKind.Lighting), Kind = ProfileKind.Lighting, Setup = Profile.Part(S.CurrentSetup(), ProfileKind.Lighting) };
        S.Profiles.Add(p);
        S.Activate(ProfileKind.Lighting, p.Name);
        // Picked here, so the general profile in use takes it too (as when switching).
        if (S.Active is { } g) g.LightingProfile = p.Name;
        if (Context is { } d) AutoSwitcher.NoteManual(d);
        S.Save();
        _status.Text = $"Made “{p.Name}” from the lighting you see now.";
        Refresh();
    }
}
