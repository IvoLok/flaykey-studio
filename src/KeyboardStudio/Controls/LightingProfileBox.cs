using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using KeyboardStudio.Services;

namespace KeyboardStudio.Controls;

/// <summary>
/// The lighting profile being edited, as on the Macros page: pick another (switches to it), whether the changes are
/// saved and on the keyboard, Save (keeps them in the profile and puts them on the keyboard), Undo changes, New profile….
/// Used on the Effects and Per-key colors pages.
/// </summary>
public sealed class LightingProfileBox : Border
{
    private readonly ComboBox _box = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _state = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), FontWeight = FontWeights.SemiBold };
    private readonly Button _save = new() { Padding = new Thickness(14, 9, 14, 9), Margin = new Thickness(0, 10, 0, 0) };
    private readonly Button _undo = new() { Content = "Undo changes", Margin = new Thickness(0, 0, 6, 6) };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBlock _uses = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly Button _put = new() { Content = "Put on the keyboard", Margin = new Thickness(0, 0, 6, 6), ToolTip = "Write these colors to the keyboard once, so it shows them without the app too" };
    private readonly CheckBox _liveOnly = new() { Content = new TextBlock { Text = "Live only: the app shows per-key colors, nothing is written", TextWrapping = TextWrapping.Wrap }, Margin = new Thickness(0, 10, 0, 0) };
    private bool _loading;

    /// <summary>The lighting in the settings changed (switch, undo, new): the page shows it again.</summary>
    public event Action? Reloaded;

    /// <summary>On the Per-key colors page (else the Effects page): says when editing here changes what the profile uses.</summary>
    public bool ForPerKey { get; set; }

    public LightingProfileBox()
    {
        SetResourceReference(StyleProperty, "Card");
        _status.SetResourceReference(StyleProperty, "Hint");
        _uses.SetResourceReference(StyleProperty, "Hint");
        _save.SetResourceReference(StyleProperty, "Primary");
        AutomationProperties.SetName(_box, "Lighting profile being edited");
        AutomationProperties.SetAutomationId(_save, "lighting-save");
        AutomationProperties.SetName(_liveOnly, "Live only lighting");
        var title = new TextBlock { Text = "Lighting profile" };
        title.SetResourceReference(StyleProperty, "CardTitle");
        var newButton = new Button { Content = "New profile…", Margin = new Thickness(0, 0, 6, 6), ToolTip = "A new lighting profile from the colors you see now" };
        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(_put);
        buttons.Children.Add(_undo);
        buttons.Children.Add(newButton);
        var hint = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
            Text = "Your changes show on the keyboard as you make them (per-key colors over USB). Save keeps them in this profile and writes them to the keyboard.",
        };
        hint.SetResourceReference(StyleProperty, "Hint");
        var panel = new StackPanel();
        _liveOnly.ToolTip = "Per-key colors are drawn by KeyGlow over USB while it runs: saving and switching profiles write nothing. With the app closed (or the PC asleep) the keyboard shows the lighting stored on it.";
        foreach (var e in new UIElement[] { title, _box, _uses, _state, _save, buttons, _status, _liveOnly, hint }) panel.Children.Add(e);
        Child = panel;

        _box.SelectionChanged += async (_, _) => await PickAsync();
        _save.Click += async (_, _) => await SaveAsync();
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
        if (_box.Items.Count == 0) _box.Items.Add(new ComboBoxItem { Content = "(no profile yet: press New profile…)", Tag = null, IsEnabled = false });
        _box.SelectedItem = _box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string?)i.Tag == S.ActiveLightingProfile);
        _loading = false;

        // One lighting profile holds either per-key colors or an effect: say which, and what editing here does.
        bool perKey = S.ActiveLighting == LightingKind.PerKey;
        string effect = Sonix.Keyboard.LightMode.For(App.Model).FirstOrDefault(m => m.Id == S.Light.Mode)?.Name ?? "an effect";
        _uses.Text = (perKey ? "Uses per-key colors." : $"Uses the effect: {effect}.")
                     + (ForPerKey && !perKey ? " Painting here switches it to per-key colors."
                        : !ForPerKey && perKey ? " Picking an effect here switches it from per-key colors to that effect." : "");

        bool unsaved = S.Unsaved(SetupSection.Lighting);
        bool onKeyboard = S.StateOf(SetupSection.Lighting) == SectionState.Sent;
        bool live = ProfileManager.LiveOnly(Context);
        _state.Text = (unsaved ? "● Unsaved changes" : S.ActiveLightingProfile is { } n ? $"✓ Saved in “{n}”" : "Not in a profile")
                      + (onKeyboard ? " · on the keyboard" : live ? " · shown live by the app" : " · not written to the keyboard yet");
        _state.SetResourceReference(TextBlock.ForegroundProperty, unsaved || !onKeyboard && !live ? "Warn" : "Good");
        // Live only: Save keeps it in the profile and writes nothing; Put on the keyboard writes, when asked.
        _save.Content = unsaved ? "Save" : onKeyboard || live ? "Saved" : "Write to the keyboard";
        _save.IsEnabled = unsaved || !onKeyboard && !live;
        _put.Visibility = live && !onKeyboard ? Visibility.Visible : Visibility.Collapsed;
        _undo.IsEnabled = unsaved;
        _liveOnly.IsChecked = S.LiveOnlyLighting;
        _liveOnly.Visibility = Context?.Live is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task SaveAsync()
    {
        S.SaveSection(SetupSection.Lighting);
        string where = S.ActiveLightingProfile is { } n ? $"Saved in “{n}”" : "Saved";
        if (ProfileManager.LiveOnly(Context))
            _status.Text = $"{where}. Shown live by the app, nothing written (Put on the keyboard keeps it without the app).";
        else if (!App.Keyboard.IsConnected)
            _status.Text = $"{where}. The keyboard isn't connected: press the button again once it is.";
        else
        {
            _status.Text = $"{where}. Writing it to the keyboard…";
            Refresh();
            bool ok = await App.Keyboard.SendSetupAsync(Profile.Part(S.CurrentSetup(), ProfileKind.Lighting), "Lighting");
            _status.Text = ok ? $"{where} and on the keyboard." : App.Keyboard.Status;
        }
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
