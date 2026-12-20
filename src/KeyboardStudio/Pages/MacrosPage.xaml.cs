using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Sonix.Keyboard;
using KeyboardStudio.Controls;
using KeyboardStudio.Services;

namespace KeyboardStudio.Pages;

public partial class MacrosPage : UserControl
{
    private bool _loading;
    private bool _recording;
    private readonly Stopwatch _sinceLast = new();
    private int _insertAt;
    private readonly HashSet<byte> _down = new();

    public MacrosPage()
    {
        InitializeComponent();
        DefaultDelay.Value = 30;
        DelaySlider.ValueChanged += (_, _) => SetSelectedDelays((int)DelaySlider.Value);
        // Back on the page: the profile may have been switched elsewhere meanwhile.
        IsVisibleChanged += (_, _) => { if (!IsVisible) StopRecording(); else RefreshList(MacroList.SelectedIndex); };
        RefreshList(0);
    }

    private static List<Macro> Macros => App.Device.Macros;

    private Macro? Current => MacroList.SelectedIndex >= 0 && MacroList.SelectedIndex < Macros.Count ? Macros[MacroList.SelectedIndex] : null;

    private static void Save() => App.Device.Save();

    // ------------------------------------------------------------ macro list

    private void RefreshList(int select)
    {
        _loading = true;
        MacroList.Items.Clear();
        for (int i = 0; i < Macros.Count; i++)
            MacroList.Items.Add($"{i,2}  {Macros[i].Name}   ({Macros[i].Steps.Count})");
        MacroList.SelectedIndex = Macros.Count == 0 ? -1 : Math.Clamp(select, 0, Macros.Count - 1);
        _loading = false;
        ShowMacro();
        UpdateMemory();
    }

    private void Macro_Selected(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        StopRecording();
        ShowMacro();
    }

    private void ShowMacro(int selectStep = -1)
    {
        var m = Current;
        EditorPanel.IsEnabled = m is not null;
        MacroTitle.Text = m?.Name ?? "Pick or create a macro";
        StepList.Items.Clear();
        if (m is null)
        {
            StepCount.Text = "";
            return;
        }
        foreach (var s in m.Steps)
            StepList.Items.Add($"{s.Describe(),-22} {s.DelayMs,5} ms");
        if (selectStep >= 0 && selectStep < StepList.Items.Count)
        {
            StepList.SelectedIndex = selectStep;
            StepList.ScrollIntoView(StepList.Items[selectStep]);
        }
        StepCount.Text = $"{m.Steps.Count} step(s)";
        int sel = MacroList.SelectedIndex;
        if (sel >= 0 && sel < MacroList.Items.Count)
        {
            _loading = true;
            // Replacing the selected item unselects it, which would leave every button acting on no macro.
            MacroList.Items[sel] = $"{sel,2}  {m.Name}   ({m.Steps.Count})";
            MacroList.SelectedIndex = sel;
            _loading = false;
        }
    }

    private void UpdateMemory()
    {
        int used = MacroCodec.Used(Macros);
        MemoryBar.Value = Math.Min(used, MacroCodec.BudgetBytes);
        MemoryBar.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, used > MacroCodec.BudgetBytes ? "Bad" : used > MacroCodec.BudgetBytes * 0.85 ? "Warn" : "Accent");
        MemoryText.Text = $"{used} of {MacroCodec.BudgetBytes} bytes used · {Macros.Count} of {MacroCodec.MaxMacros} macros"
                          + (used > MacroCodec.BudgetBytes ? " · too big, remove steps" : "");
        ShowProfile();
    }

    private void Changed(int selectStep = -1)
    {
        Save();
        ShowMacro(selectStep);
        UpdateMemory();
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (Macros.Count == 0)
        {
            Status.Text = "There are no macros to export yet.";
            return;
        }
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Filter = Services.MacroFile.Filter, DefaultExt = Services.MacroFile.Extension, Title = "Export macros",
            FileName = $"{App.Model.ShortName} macros{Services.MacroFile.Extension}",
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            new Services.MacroFile { Macros = Macros }.Write(dlg.FileName);
            Status.Text = $"Exported {Macros.Count} macro{(Macros.Count == 1 ? "" : "s")} to {System.IO.Path.GetFileName(dlg.FileName)}.";
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Status.Text = "Couldn't save the file: " + ex.Message;
        }
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = Services.MacroFile.Filter, Title = "Import macros" };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        Services.MacroFile file;
        try
        {
            file = Services.MacroFile.Read(dlg.FileName);
        }
        catch (Exception ex) when (ex is System.IO.InvalidDataException or System.IO.IOException or UnauthorizedAccessException)
        {
            Status.Text = ex.Message;
            return;
        }
        if (file.Macros.Count == 0)
        {
            Status.Text = "The file has no macros.";
            return;
        }
        if (Services.MacroFile.WhyNotFits(Macros, file.Macros) is { } why)
        {
            Status.Text = "Not imported. " + why;
            return;
        }
        int first = Macros.Count;
        Macros.AddRange(file.Macros);
        Save();
        RefreshList(first);
        Status.Text = $"Added {file.Macros.Count} macro{(file.Macros.Count == 1 ? "" : "s")} as slots {first}–{Macros.Count - 1}. Upload to put them on the keyboard.";
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        if (Macros.Count >= MacroCodec.MaxMacros) return;
        var name = Prompt.Ask(Window.GetWindow(this), "Name for the new macro", $"Macro {Macros.Count + 1}");
        if (string.IsNullOrWhiteSpace(name)) return;
        Macros.Add(new Macro { Name = name.Trim() });
        Save();
        RefreshList(Macros.Count - 1);
    }

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { } m) return;
        var name = Prompt.Ask(Window.GetWindow(this), "Rename macro", m.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        m.Name = name.Trim();
        Changed();
    }

    private void Duplicate_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { } m || Macros.Count >= MacroCodec.MaxMacros) return;
        Macros.Add(new Macro { Name = m.Name + " copy", Steps = m.Steps.ToList() });
        Save();
        RefreshList(Macros.Count - 1);
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        int i = MacroList.SelectedIndex;
        if (Current is not { } m) return;
        int users = KeysUsing(i);
        var msg = users > 0
            ? $"Delete \"{m.Name}\"? {users} key(s) play it; they go back to their normal function."
            : $"Delete \"{m.Name}\"?";
        if (MessageBox.Show(Window.GetWindow(this), msg, "KeyGlow Studio", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        Macros.RemoveAt(i);
        RemapSlots(old => old == i ? null : old > i ? old - 1 : old);
        Save();
        RefreshList(i);
    }

    private void MacroUp_Click(object sender, RoutedEventArgs e) => MoveMacro(-1);

    private void MacroDown_Click(object sender, RoutedEventArgs e) => MoveMacro(1);

    private void MoveMacro(int dir)
    {
        int i = MacroList.SelectedIndex, j = i + dir;
        if (i < 0 || j < 0 || j >= Macros.Count) return;
        (Macros[i], Macros[j]) = (Macros[j], Macros[i]);
        RemapSlots(old => old == i ? j : old == j ? i : old);
        Save();
        RefreshList(j);
    }

    private static int KeysUsing(int slot) =>
        App.Device.KeyMapTop.Values.Concat(App.Device.KeyMapFn.Values).Count(a => a.Kind == KeyActionKind.Macro && a.MacroIndex == slot);

    /// <summary>Keeps key assignments pointing at the same macro after the list changes (null = macro deleted).</summary>
    private static void RemapSlots(Func<int, int?> map)
    {
        foreach (var layer in new[] { App.Device.KeyMapTop, App.Device.KeyMapFn })
        {
            foreach (var (index, action) in layer.ToList())
            {
                if (action.Kind != KeyActionKind.Macro) continue;
                if (map(action.MacroIndex) is int n) layer[index] = action with { MacroIndex = n };
                else layer.Remove(index);
            }
        }
    }

    // ------------------------------------------------------------ steps

    private void Step_Selected(object sender, SelectionChangedEventArgs e)
    {
        if (Current is not { } m || StepList.SelectedIndex < 0 || StepList.SelectedIndex >= m.Steps.Count) return;
        _loading = true;
        DelaySlider.Value = Math.Min(m.Steps[StepList.SelectedIndex].DelayMs, (int)DelaySlider.Maximum);
        _loading = false;
    }

    private void SetSelectedDelays(int ms)
    {
        if (_loading || Current is not { } m) return;
        var rows = StepList.SelectedItems.Cast<object>().Select(o => StepList.Items.IndexOf(o)).Where(i => i >= 0 && i < m.Steps.Count).ToList();
        if (rows.Count == 0) return;
        foreach (var i in rows) m.Steps[i] = m.Steps[i] with { DelayMs = ms };
        int keep = StepList.SelectedIndex;
        Changed(keep);
    }

    private void DelayAll_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { } m) return;
        for (int i = 0; i < m.Steps.Count; i++) m.Steps[i] = m.Steps[i] with { DelayMs = (int)DelaySlider.Value };
        Changed();
    }

    /// <summary>Where new steps go: after the selected row, or at the end.</summary>
    private int InsertIndex(Macro m) => StepList.SelectedIndex >= 0 ? Math.Min(StepList.SelectedIndex + 1, m.Steps.Count) : m.Steps.Count;

    private void Insert(IEnumerable<MacroStep> steps)
    {
        if (Current is not { } m) return;
        int at = InsertIndex(m);
        var list = steps.ToList();
        m.Steps.InsertRange(at, list);
        Changed(at + list.Count - 1);
    }

    private void AddText_Click(object sender, RoutedEventArgs e)
    {
        var text = Prompt.Ask(Window.GetWindow(this), "Text to type (US layout; characters without a key are skipped)");
        if (string.IsNullOrEmpty(text)) return;
        Insert(Macro.TextSteps(text, (int)DefaultDelay.Value));
    }

    private void AddKey_Click(object sender, RoutedEventArgs e)
    {
        var name = Prompt.Ask(Window.GetWindow(this), "Key or shortcut, e.g. Enter, F5, Ctrl+Shift+Esc");
        if (string.IsNullOrWhiteSpace(name)) return;
        try
        {
            var a = KeyAction.Parse("key:" + name);
            Insert(Macro.ComboSteps(a.Modifiers, a.Code, (int)DefaultDelay.Value));
        }
        catch (FormatException ex)
        {
            Status.Text = ex.Message;
        }
    }

    private void AddClick_Click(object sender, RoutedEventArgs e)
    {
        byte mask = byte.Parse((string)((Button)sender).Tag);
        int d = (int)DefaultDelay.Value;
        Insert([new MacroStep(MacroAction.MouseDown, mask, d), new MacroStep(MacroAction.MouseUp, mask, d)]);
    }

    private void DeleteStep_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { } m) return;
        var rows = StepList.SelectedItems.Cast<object>().Select(o => StepList.Items.IndexOf(o)).Where(i => i >= 0).OrderByDescending(i => i).ToList();
        foreach (var i in rows) m.Steps.RemoveAt(i);
        Changed(rows.Count > 0 ? Math.Min(rows.Min(), m.Steps.Count - 1) : -1);
    }

    private void StepUp_Click(object sender, RoutedEventArgs e) => MoveStep(-1);

    private void StepDown_Click(object sender, RoutedEventArgs e) => MoveStep(1);

    private void MoveStep(int dir)
    {
        if (Current is not { } m) return;
        int i = StepList.SelectedIndex, j = i + dir;
        if (i < 0 || j < 0 || j >= m.Steps.Count) return;
        (m.Steps[i], m.Steps[j]) = (m.Steps[j], m.Steps[i]);
        Changed(j);
    }

    private void ClearSteps_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { } m || m.Steps.Count == 0) return;
        if (MessageBox.Show(Window.GetWindow(this), $"Remove all {m.Steps.Count} steps of \"{m.Name}\"?", "KeyGlow Studio", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        m.Steps.Clear();
        Changed();
    }

    // ------------------------------------------------------------ recording

    private void Record_Click(object sender, RoutedEventArgs e)
    {
        if (_recording) StopRecording();
        else StartRecording();
    }

    private void StartRecording()
    {
        if (Current is not { } m) return;
        _recording = true;
        _insertAt = InsertIndex(m);
        _down.Clear();
        _sinceLast.Reset();
        RecordButton.Content = "■ Stop";
        RecordText.Text = "Recording… type now. Windows still reacts to the Win key and Alt+Tab, so avoid those here.";
        RecordBox.SetResourceReference(Border.BorderBrushProperty, "Bad");
        Focus();
        Keyboard.Focus(this);
    }

    private void StopRecording()
    {
        if (!_recording) return;
        _recording = false;
        RecordButton.Content = "● Record";
        RecordText.Text = "Record: press Record, then type on any keyboard. Steps are added at the selected row.";
        RecordBox.SetResourceReference(Border.BorderBrushProperty, "Line");
        // Release anything still held so the macro never leaves a key stuck down.
        if (Current is { } m && _down.Count > 0)
        {
            foreach (var code in _down) m.Steps.Insert(_insertAt++, new MacroStep(MacroAction.KeyUp, code, (int)DefaultDelay.Value));
            _down.Clear();
            Changed(_insertAt - 1);
        }
    }

    private static int Vk(KeyEventArgs e) => KeyInterop.VirtualKeyFromKey(e.Key == Key.System ? e.SystemKey : e.Key);

    private void Record(MacroAction action, byte code)
    {
        if (Current is not { } m) return;
        // The pause belongs to the previous step (stock records store "delay after").
        int gap = RecordDelays.IsChecked == true && _sinceLast.IsRunning
            ? (int)Math.Clamp(_sinceLast.ElapsedMilliseconds, MacroCodec.MinDelayMs, MacroCodec.MaxDelayMs)
            : (int)DefaultDelay.Value;
        if (_insertAt > 0 && _insertAt <= m.Steps.Count && _sinceLast.IsRunning)
            m.Steps[_insertAt - 1] = m.Steps[_insertAt - 1] with { DelayMs = gap };
        m.Steps.Insert(_insertAt++, new MacroStep(action, code, (int)DefaultDelay.Value));
        _sinceLast.Restart();
        Changed(_insertAt - 1);
    }

    private void Page_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_recording) return;
        e.Handled = true;
        if (e.IsRepeat) return;
        byte code = HidKeys.FromVirtualKey(Vk(e));
        if (code == 0 || !_down.Add(code)) return;
        Record(MacroAction.KeyDown, code);
    }

    private void Page_PreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (!_recording) return;
        e.Handled = true;
        byte code = HidKeys.FromVirtualKey(Vk(e));
        if (code == 0 || !_down.Remove(code)) return;
        Record(MacroAction.KeyUp, code);
    }

    // ------------------------------------------------------------ upload

    // ------------------------------------------------------------ profile and saving

    private static DeviceContext? Context => App.Devices.FirstOrDefault(d => d.Settings == App.Device);

    /// <summary>The keys &amp; macros profile picker, whether the macros are saved, and whether they are on the keyboard.</summary>
    private void ShowProfile()
    {
        var s = App.Device;
        _loading = true;
        KeysProfileBox.Items.Clear();
        foreach (var p in s.ProfilesOf(ProfileKind.Keys)) KeysProfileBox.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p.Name });
        if (KeysProfileBox.Items.Count == 0) KeysProfileBox.Items.Add(new ComboBoxItem { Content = "(no profile yet: press New profile…)", Tag = null, IsEnabled = false });
        KeysProfileBox.SelectedItem = KeysProfileBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string?)i.Tag == s.ActiveKeyProfile);
        _loading = false;

        bool unsaved = s.MacrosUnsaved;
        bool onKeyboard = s.MacrosHash() == s.MacrosAppliedHash;
        string name = s.ActiveKeyProfile is { } n ? $"“{n}”" : "no profile";
        ProfileState.Text = (unsaved ? "● Unsaved changes" : s.ActiveKeyProfile is null ? "Not in a profile" : $"✓ Saved in {name}")
                            + (onKeyboard ? " · on the keyboard" : " · not on the keyboard yet");
        ProfileState.SetResourceReference(TextBlock.ForegroundProperty, unsaved || !onKeyboard ? "Warn" : "Good");
        SaveText.Text = unsaved ? "Save" : onKeyboard ? "Saved" : "Put on the keyboard";
        SaveButton.IsEnabled = unsaved || !onKeyboard;
        UndoButton.IsEnabled = unsaved;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        StopRecording();
        if (MacroCodec.Used(Macros) > MacroCodec.BudgetBytes)
        {
            Status.Text = "Too many steps for the keyboard's memory. Remove some first.";
            return;
        }
        App.Device.SaveMacros();
        string where = App.Device.ActiveKeyProfile is { } n ? $"Saved in “{n}”" : "Saved";
        if (!App.Keyboard.IsConnected)
            Status.Text = $"{where}. The keyboard isn't connected: press the button again once it is.";
        else
        {
            Status.Text = $"{where}. Putting them on the keyboard…";
            ShowProfile();
            // The service records what was sent and keeps a backup of the previous macros.
            bool ok = await App.Keyboard.SetMacrosAsync(Macros.ToList());
            Status.Text = ok ? $"{where} and on the keyboard ({Macros.Count} macro(s))." : App.Keyboard.Status;
        }
        ShowProfile();
        UpdateMemory();
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        StopRecording();
        if (!Confirm("Undo every change since the last Save?")) return;
        App.Device.UndoMacros();
        RefreshList(MacroList.SelectedIndex);
        Status.Text = "Back to the saved macros.";
    }

    /// <summary>Unsaved macros before leaving the profile: save them, leave them, or stay. False means stay.</summary>
    private bool AskToSave(string leaving)
    {
        if (!App.Device.MacrosUnsaved) return true;
        var answer = MessageBox.Show(Window.GetWindow(this), $"Save the macro changes in “{App.Device.ActiveKeyProfile}” first?\n\nNo leaves that profile as it was saved.",
            "KeyGlow Studio", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Cancel) return false;
        if (answer == MessageBoxResult.Yes) App.Device.SaveMacros();
        Status.Text = answer == MessageBoxResult.Yes ? $"Saved the changes in “{leaving}”." : "";
        return true;
    }

    private async void KeysProfile_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || KeysProfileBox.SelectedItem is not ComboBoxItem { Tag: string name } || name == App.Device.ActiveKeyProfile) return;
        StopRecording();
        if (Context is not { } d || App.Device.Find(ProfileKind.Keys, name) is not { } target || !AskToSave(App.Device.ActiveKeyProfile ?? ""))
        {
            ShowProfile();
            return;
        }
        Status.Text = $"Switching to “{name}”…";
        KeysProfileBox.IsEnabled = false;
        try { Status.Text = (await ProfileManager.SwitchAsync(d, target)).Message; }
        finally { KeysProfileBox.IsEnabled = true; }
        RefreshList(0);
        ShowProfile();
    }

    private void NewKeys_Click(object sender, RoutedEventArgs e)
    {
        StopRecording();
        var s = App.Device;
        string leaving = s.ActiveKeyProfile ?? "";
        if (!AskToSave(leaving)) return;
        int n = s.ProfilesOf(ProfileKind.Keys).Count();
        var name = Prompt.Ask(Window.GetWindow(this), "Name for the new keys & macros profile", n == 0 ? "My keys" : $"Keys {n + 1}");
        if (string.IsNullOrWhiteSpace(name)) return;
        var copy = MessageBox.Show(Window.GetWindow(this), "Start with a copy of the macros you see now?\n\nNo starts with no macros. Your key remaps and keyboard options are copied either way.",
            "New keys & macros profile", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (copy == MessageBoxResult.Cancel) return;
        if (copy == MessageBoxResult.No) s.Macros = new();
        var p = new Profile { Name = ProfileManager.UniqueName(s, name, ProfileKind.Keys), Kind = ProfileKind.Keys, Setup = Profile.Part(s.CurrentSetup(), ProfileKind.Keys) };
        s.Profiles.Add(p);
        s.Activate(ProfileKind.Keys, p.Name);
        // Picked here, so the general profile in use takes it too (as when switching).
        if (s.Active is { } g) g.KeyProfile = p.Name;
        s.Save();
        RefreshList(0);
        Status.Text = $"Made “{p.Name}”. Make its macros, then press Save to put them on the keyboard.";
    }

    private bool Confirm(string text) =>
        MessageBox.Show(Window.GetWindow(this), text, "KeyGlow Studio", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
}
