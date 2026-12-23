using System.Diagnostics;
using System.Runtime.InteropServices;
using KeyboardStudio.Services.Live;

namespace KeyboardStudio.Services;

/// <summary>What an app action needs to know besides its id.</summary>
public enum ActionSetting
{
    None,
    /// <summary>A program name ("discord"), as <see cref="AutoSwitcher.NormalizeApp"/> gives it.</summary>
    App,
    /// <summary>A lighting profile's name.</summary>
    Profile,
    /// <summary>Minutes (the timer).</summary>
    Minutes,
    /// <summary>A sound output's name (empty: all in turn).</summary>
    Output,
    /// <summary>A file to open (a program or a shortcut).</summary>
    File,
}

/// <param name="Hold">Acts on press and again on release (push-to-talk); the others act on press only.</param>
/// <param name="KnobOnly">One click of the volume knob: not offered for keys.</param>
public sealed record AppAction(string Id, string Name, string Group, ActionSetting Setting = ActionSetting.None, bool Hold = false, bool KnobOnly = false);

/// <summary>
/// Things a layer key can do in Windows or the app instead of typing: the microphone, sound output and app volumes,
/// lighting profiles, the live effect, brightness, the timer, locking the PC and opening a program. Each shows a short
/// popup saying what happened. Runs on the UI thread.
/// </summary>
public static class AppActions
{
    public static readonly IReadOnlyList<AppAction> All =
    [
        new("mic", "Mic mute on/off", "Sound"),
        new("ptt", "Push-to-talk (mic on while held)", "Sound", Hold: true),
        new("output", "Switch sound output", "Sound", ActionSetting.Output),
        new("volup", "App volume up", "Sound", ActionSetting.App),
        new("voldown", "App volume down", "Sound", ActionSetting.App),
        new("mutefront", "Mute the app in front on/off", "Sound"),
        new("muteapp", "Mute an app on/off", "Sound", ActionSetting.App),
        new("voice", "Discord meter: others / me / both", "Sound"),
        new("nextprofile", "Next lighting profile", "Lighting"),
        new("prevprofile", "Previous lighting profile", "Lighting"),
        new("profile", "A lighting profile", "Lighting", ActionSetting.Profile),
        new("effect", "Live effect start/stop", "Lighting"),
        new("nexteffect", "Next live effect", "Lighting"),
        new("preveffect", "Previous live effect", "Lighting"),
        new("brighter", "Brighter", "Lighting"),
        new("dimmer", "Dimmer", "Lighting"),
        new("lights", "Lights off/on", "Lighting"),
        new("timer", "Timer start/stop", "Lighting", ActionSetting.Minutes),
        new("sleep", "Sleep", "PC"),
        new("restart", "Restart the PC", "PC"),
        new("shutdown", "Shut down the PC", "PC"),
        new("lock", "Lock the PC, lights off", "PC"),
        new("open", "Open a program", "PC", ActionSetting.File),
        new("knobup", "App volume up", "Sound", ActionSetting.App, KnobOnly: true),
        new("knobdown", "App volume down", "Sound", ActionSetting.App, KnobOnly: true),
        new("knobmute", "Mute the app in front on/off", "Sound", KnobOnly: true),
        new("rewind", "Rewind", "Sound", KnobOnly: true),
        new("forward", "Fast-forward", "Sound", KnobOnly: true),
        new("timemore", "Timer: more minutes", "Lighting", KnobOnly: true),
        new("timeless", "Timer: fewer minutes", "Lighting", KnobOnly: true),
        new("knobtimer", "Timer start/stop", "Lighting", KnobOnly: true),
    ];

    /// <summary>What one click of the knob changes an app's volume by: the same as Windows' own volume.</summary>
    private const float KnobStep = 0.02f;

    public static AppAction? Find(string? id) => All.FirstOrDefault(a => a.Id == id);

    /// <summary>"volup:discord" → (volup, discord); "mic" → (mic, null). Only the first colon splits (paths have them too).</summary>
    public static (string Id, string? Setting) Parse(string spec)
    {
        int i = spec.IndexOf(':');
        return i < 0 ? (spec, null) : (spec[..i], spec[(i + 1)..]);
    }

    public static string Spec(string id, string? setting) => string.IsNullOrEmpty(setting) ? id : $"{id}:{setting}";

    /// <summary>A short description for key lists: "App volume up: discord".</summary>
    public static string Describe(string spec)
    {
        var (id, setting) = Parse(spec);
        string name = Find(id)?.Name ?? id;
        return setting is null ? name : Find(id)?.Setting == ActionSetting.File ? $"{name}: {System.IO.Path.GetFileNameWithoutExtension(setting)}"
            : Find(id)?.Setting == ActionSetting.Minutes ? $"{name} ({setting} min)" : $"{name}: {setting}";
    }

    /// <summary>A key with this action went down (<paramref name="down"/>) or up. Shows what happened in a popup.</summary>
    public static void Run(string spec, bool down)
    {
        var (id, setting) = Parse(spec);
        if (Find(id) is not { } action || (!down && !action.Hold)) return;
        string? text;
        try
        {
            text = id switch
            {
                "effect" or "nexteffect" or "preveffect" or "brighter" or "dimmer" or "lights" or "voice" when OffCable => "💡 Needs the USB cable",
                "mic" => Mic(null),
                "ptt" => PushToTalk(down),
                "output" => SwitchOutput(setting),
                "volup" => AppVolume(setting, +0.1f),
                "voldown" => AppVolume(setting, -0.1f),
                "knobup" => FrontIsSilent(setting) ? WindowsVolume(+1) : AppVolume(setting, +KnobStep),
                "knobdown" => FrontIsSilent(setting) ? WindowsVolume(-1) : AppVolume(setting, -KnobStep),
                "knobmute" => FrontIsSilent(Front) ? WindowsVolume(0) : MuteFront(),
                "rewind" => Seek(-1),
                "forward" => Seek(+1),
                "timemore" => TurnTimer(+1),
                "timeless" => TurnTimer(-1),
                "knobtimer" => Timer(_knobMinutes.ToString()),
                "mutefront" => MuteFront(),
                "muteapp" => MuteApp(setting),
                "voice" => NextVoiceSource(),
                "nextprofile" => NextProfile(null),
                "prevprofile" => NextProfile(null, -1),
                "profile" => NextProfile(setting),
                "effect" => Effect(next: false),
                "nexteffect" => Effect(next: true),
                "preveffect" => Effect(next: true, -1),
                "brighter" => Brightness(+0.25),
                "dimmer" => Brightness(-0.25),
                "lights" => Lights(),
                "timer" => Timer(setting),
                "lock" => Lock(),
                "sleep" => Sleep(),
                "restart" => Power("/r"),
                "shutdown" => Power("/s"),
                "open" => Open(setting),
                _ => null,
            };
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            text = $"{action.Name}: didn't work ({ex.Message.Split('\n')[0]})";
        }
        if (text is not null) Controls.LayerToast.Show(text);
    }

    // ------------------------------------------------------------------ sound

    private static DateTime _lastTalkPress = DateTime.MinValue;
    private static bool _talkOpen;

    /// <summary>Two presses this close together are a double tap.</summary>
    internal static readonly TimeSpan DoubleTap = TimeSpan.FromMilliseconds(400);

    /// <summary>
    /// Push-to-talk: the mic is on while the key is held and mutes when it's let go. A double tap turns push-to-talk
    /// off (the mic stays on); the next press is push-to-talk again.
    /// </summary>
    private static string? PushToTalk(bool down)
    {
        if (!down)
        {
            if (!_talkOpen) Mic(true);
            return null;
        }
        var now = DateTime.Now;
        _talkOpen = now - _lastTalkPress < DoubleTap;
        _lastTalkPress = _talkOpen ? DateTime.MinValue : now; // a third quick tap starts over
        Mic(false);
        return _talkOpen ? "🎙 Push-to-talk off: mic stays on" : "🎙 Mic on while held";
    }

    /// <summary>Mutes (true), unmutes (false) or toggles (null) the default microphone, for apps and for calls.</summary>
    private static string? Mic(bool? mute)
    {
        bool? now = null;
        foreach (int role in new[] { 0, 2 }) // console and communications: Discord and games may use either
        {
            if (CoreAudio.DefaultEndpoint(CoreAudio.Capture, role) is not { } device || CoreAudio.Activate<IAudioEndpointVolume>(device) is not { } volume) continue;
            if (now is null)
            {
                volume.GetMute(out bool muted);
                now = mute ?? !muted;
            }
            var none = Guid.Empty;
            volume.SetMute(now.Value, ref none);
        }
        return now is null ? "No microphone found" : now.Value ? "🎙 Mic muted" : "🎙 Mic on";
    }

    /// <summary>The output that was on before a key switched to its own one, to go back to.</summary>
    private static string? _previousOutput;

    /// <summary>
    /// Makes a playback device the default (for everything, calls too): the key's own output, or back to the one before
    /// when it's already on (headset ⇄ speakers); without one, the next connected output.
    /// </summary>
    private static string SwitchOutput(string? name)
    {
        var outputs = CoreAudio.ActiveOutputs();
        string? current = CoreAudio.DefaultEndpoint(CoreAudio.Render) is { } d ? CoreAudio.Id(d) : null;
        (string Id, string Name) next;
        if (!string.IsNullOrEmpty(name))
        {
            var mine = outputs.FirstOrDefault(o => o.Name == name);
            if (mine.Id is null) return $"{name} isn't connected";
            if (mine.Id != current)
            {
                _previousOutput = current;
                next = mine;
            }
            else if (outputs.FirstOrDefault(o => o.Id == _previousOutput && o.Id != current) is { Id: not null } back) next = back;
            else return $"🔊 {mine.Name} (already on)";
        }
        else
        {
            if (outputs.Count < 2) return "Only one sound output is connected";
            next = outputs[(outputs.FindIndex(o => o.Id == current) + 1) % outputs.Count];
        }
        var policy = (IPolicyConfig)new PolicyConfigCom();
        foreach (int role in new[] { 0, 1, 2 }) policy.SetDefaultEndpoint(next.Id, role);
        return $"🔊 {next.Name}";
    }

    /// <summary>The setting that means "whichever app is in front" for an app volume (the knob's job).</summary>
    public const string Front = "@front";

    /// <summary>Every sound of one program, on every output (it may play on another one than Windows' default): what to read the level from first.</summary>
    private static List<ISimpleAudioVolume> Sessions(string program)
    {
        var found = new List<(ISimpleAudioVolume Volume, bool Playing, bool Default)>();
        string? main = CoreAudio.DefaultEndpoint(CoreAudio.Render) is { } d ? CoreAudio.Id(d) : null;
        foreach (var device in CoreAudio.Outputs())
        {
            if (CoreAudio.Activate<IAudioSessionManager2>(device) is not { } manager) continue;
            if (manager.GetSessionEnumerator(out var sessions) != 0 || sessions.GetCount(out int count) != 0) continue;
            bool isDefault = CoreAudio.Id(device) == main;
            for (int i = 0; i < count; i++)
            {
                if (sessions.GetSession(i, out var session) != 0 || session is not IAudioSessionControl2 control || session is not ISimpleAudioVolume volume) continue;
                if (control.GetProcessId(out uint pid) != 0 || pid == 0) continue;
                if (ProgramOf(pid) == program) found.Add((volume, control.GetState(out int state) == 0 && state == 1, isDefault));
            }
        }
        return found.OrderByDescending(f => f.Playing).ThenByDescending(f => f.Default).Select(f => f.Volume).ToList();
    }

    private static string? ProgramOf(uint pid)
    {
        try
        {
            using var p = Process.GetProcessById((int)pid);
            return AutoSwitcher.NormalizeApp(p.ProcessName);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return null; } // ended meanwhile
    }

    /// <summary>The program of the window in front. Browsers and games often play from a helper process of the same name.</summary>
    private static string? FrontProgram()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
        return pid == 0 ? null : ProgramOf(pid);
    }

    private static string AppVolume(string? app, float step)
    {
        if (string.IsNullOrWhiteSpace(app)) return "Pick the app for this key on the Layers page";
        if (app == Front && (app = FrontProgram()) is null) return "No app in front";
        string name = AutoSwitcher.NormalizeApp(app);
        var sessions = Sessions(name);
        if (sessions.Count == 0) return $"{app} isn't playing anything";
        var none = Guid.Empty;
        sessions[0].GetMasterVolume(out float level);
        sessions[0].GetMute(out bool muted);
        level = (float)Math.Round(Math.Clamp(level + step, 0, 1), 2);
        foreach (var s in sessions) s.SetMasterVolume(level, ref none);
        ShowOnKeys(name, level, muted, Math.Sign(step));
        return $"🔊 {app}: {level * 100:0}%";
    }

    /// <summary>Mutes or unmutes every sound of one program by name ("discord").</summary>
    private static string MuteApp(string? app)
    {
        if (string.IsNullOrWhiteSpace(app)) return "Pick the program on the Layers page";
        var sessions = Sessions(AutoSwitcher.NormalizeApp(app));
        if (sessions.Count == 0) return $"{app} isn't playing anything";
        sessions[0].GetMute(out bool muted);
        sessions[0].GetMasterVolume(out float level);
        var none = Guid.Empty;
        foreach (var s in sessions) s.SetMute(!muted, ref none);
        ShowOnKeys(AutoSwitcher.NormalizeApp(app), level, !muted, 0);
        return !muted ? $"🔇 {app} muted" : $"🔊 {app} on";
    }

    /// <summary>The knob follows the app in front, but that app has no sound (or there is none).</summary>
    private static bool FrontIsSilent(string? app) => app == Front && (FrontProgram() is not { } name || Sessions(name).Count == 0);

    /// <summary>
    /// One click of the Windows volume (0: mute on/off), with the same key the knob sends, so Windows shows its own
    /// volume popup. The knob's own handling skips keys the app sends.
    /// </summary>
    private static string? WindowsVolume(int turn)
    {
        var key = new Sonix.Keyboard.KeyAction { Kind = Sonix.Keyboard.KeyActionKind.Media, Usage = turn > 0 ? (ushort)0xE9 : turn < 0 ? (ushort)0xEA : (ushort)0xE2 };
        Layers.KeyOutput.Send([new Layers.ActionKey(key, true), new Layers.ActionKey(key, false)]);
        if (turn != 0)
            foreach (var d in App.Devices) if (d.Live is { WantsVolumeKeys: true } live) live.VolumeKey(turn > 0); // flashes past max or min
        return null;
    }

    private static string? Seek(int direction)
    {
        MediaSeek.Turn(direction, Controls.LayerToast.Show);
        return null;
    }

    /// <summary>The programs that have a sound open in Windows right now (playing or not).</summary>
    public static IEnumerable<string> SoundApps()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var device in CoreAudio.Outputs())
            {
                if (CoreAudio.Activate<IAudioSessionManager2>(device) is not { } manager) continue;
                if (manager.GetSessionEnumerator(out var sessions) != 0 || sessions.GetCount(out int count) != 0) continue;
                for (int i = 0; i < count; i++)
                    if (sessions.GetSession(i, out var session) == 0 && session is IAudioSessionControl2 control
                        && control.GetProcessId(out uint pid) == 0 && pid != 0 && ProgramOf(pid) is { Length: > 0 } name) names.Add(name);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException) { } // an output went away: what was found so far
        return names;
    }

    private static string MuteFront() => FrontProgram() is { } name ? MuteApp(name) : "No app in front";

    /// <summary>The number row shows the app's new volume (if the volume alert is on).</summary>
    private static void ShowOnKeys(string app, float level, bool muted, int turn)
    {
        foreach (var d in App.Devices) d.Live?.ShowAppVolume(app, level, muted, turn);
    }

    private static string NextVoiceSource()
    {
        string? text = null;
        foreach (var d in App.Devices.Where(d => d.Live is not null))
        {
            var s = d.Settings.Live;
            var next = s.DiscordVoiceSource switch { VoiceSource.Others => VoiceSource.Mine, VoiceSource.Mine => VoiceSource.Both, _ => VoiceSource.Others };
            d.Settings.Live = s with { DiscordVoiceSource = next };
            d.Live!.Settings = d.Settings.Live;
            d.Settings.Save();
            text = next switch { VoiceSource.Mine => "Number pad: your voice", VoiceSource.Both => "Number pad: everyone", _ => "Number pad: the others" };
            if (!s.DiscordVoice) text += " (turn on Someone's talking in Flares)";
        }
        Live.FlareToggles.NotifyChanged();
        return text ?? "Live lighting isn't available on this keyboard";
    }

    // ------------------------------------------------------------------ lighting

    private static DeviceContext Active => App.ActiveDevice;

    /// <summary>The keyboard is in 2.4G mode or away: the app can't draw on it, so these keys would seem to do nothing.</summary>
    private static bool OffCable => Active.Live is not null && !Active.Service.IsConnected;

    private static string NextProfile(string? name, int step = 1)
    {
        var s = Active.Settings;
        var profiles = s.ProfilesOf(ProfileKind.Lighting).ToList();
        if (profiles.Count == 0) return "No lighting profiles yet";
        var target = name is not null ? s.Find(ProfileKind.Lighting, name)
            : profiles[((profiles.FindIndex(p => p.Name == s.ActiveLightingProfile) + step) % profiles.Count + profiles.Count) % profiles.Count];
        if (target is null) return $"No lighting profile called {name}";
        if (s.Unsaved(SetupSection.Lighting)) s.SaveSection(SetupSection.Lighting); // as an app switch does: edits stay in the profile left
        _ = ProfileManager.SwitchAsync(Active, target);
        return OffCable ? $"💡 {target.Name} (shows on the USB cable)" : $"💡 {target.Name}";
    }

    private static string Effect(bool next, int direction = 1)
    {
        if (Active.Live is not { } live) return "Live lighting isn't available on this keyboard";
        var s = Active.Settings.Live;
        if (next)
        {
            var (effect, on) = EffectHotkeys.Step(s.HotkeyEffects, s.Effect, live.EffectOn, direction);
            if (on && effect != s.Effect)
            {
                s = s with { Effect = effect };
                Active.Settings.Live = s;
                Active.Settings.Save();
                live.Settings = s;
            }
            live.EffectOn = on;
        }
        else live.EffectOn = !live.EffectOn;
        TypingWatcher.Check();
        return live.EffectOn ? $"✨ {LiveEngine.Describe(s)}" : "✨ Effect off";
    }

    private static string Brightness(double step)
    {
        if (Active.Live is not { } live) return "Live lighting isn't available on this keyboard";
        live.KeyBrightness = Math.Round(live.KeyBrightness + step, 2);
        return live.KeyBrightness <= 0 ? "Lights off" : $"Brightness {live.KeyBrightness * 100:0}%";
    }

    private static string Lights()
    {
        if (Active.Live is not { } live) return "Live lighting isn't available on this keyboard";
        live.KeyBrightness = live.KeyBrightness > 0 ? 0 : 1;
        return live.KeyBrightness > 0 ? "Lights on" : "Lights off";
    }

    // ------------------------------------------------------------------ PC

    private static string Timer(string? minutes)
    {
        if (Active.Live is not { } live) return "Live lighting isn't available on this keyboard";
        if (live.TimerRunning)
        {
            live.CancelTimer();
            return "⏱ Timer stopped";
        }
        int m = int.TryParse(minutes, out int v) && v is > 0 and <= 600 ? v : 25;
        live.StartTimer(TimeSpan.FromMinutes(m));
        return $"⏱ Timer: {m} min";
    }

    /// <summary>The minutes set with the knob, for its next press.</summary>
    private static int _knobMinutes = 25;
    private static (int Turn, long At) _lastTimerTurn;

    /// <summary>One click of the knob: sets the minutes, or changes the time left while the timer runs.</summary>
    private static string TurnTimer(int turn)
    {
        if (Active.Live is not { } live) return "Live lighting isn't available on this keyboard";
        long now = Environment.TickCount64;
        bool fast = _lastTimerTurn.Turn == turn && now - _lastTimerTurn.At < 70;
        _lastTimerTurn = (turn, now);
        if (live.ChangeTimer(TimeSpan.FromMinutes(turn * (fast ? 5 : 1))) is { } left) return $"⏱ {Math.Ceiling(left.TotalMinutes - 0.01):0} min left";
        _knobMinutes = NextMinutes(_knobMinutes, turn, fast);
        return $"⏱ {_knobMinutes} min · press to start";
    }

    /// <summary>One minute more or less; turned fast, the next multiple of five. From 1 minute to 3 hours.</summary>
    internal static int NextMinutes(int minutes, int turn, bool fast) =>
        Math.Clamp(!fast ? minutes + turn : turn > 0 ? (minutes / 5 + 1) * 5 : ((minutes + 4) / 5 - 1) * 5, 1, 180);

    private static string? Lock()
    {
        foreach (var d in App.Devices) if (d.Live is { } live) live.DarkUntilUnlock = true;
        LockWorkStation();
        return null;
    }

    private static int _sleeping;

    /// <summary>
    /// Sleep (not hibernate), like Start → Power → Sleep. Windows can take several seconds to start, so the popup shows
    /// at once. The call only returns after waking up: it runs on its own, and more presses until then do nothing.
    /// </summary>
    private static string? Sleep()
    {
        if (Interlocked.Exchange(ref _sleeping, 1) == 1) return null;
        _ = Task.Run(() =>
        {
            bool ok = false;
            try { ok = SetSuspendState(false, false, false); }
            finally { Volatile.Write(ref _sleeping, 0); }
            if (!ok) System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => Controls.LayerToast.Show("Sleep: Windows didn't allow it"));
        });
        return "Going to sleep…";
    }

    /// <summary>
    /// A normal shutdown or restart (/s or /r), like the Start menu's: not forced, so an app with unsaved work still
    /// gets to ask first.
    /// </summary>
    private static string Power(string how)
    {
        Process.Start(new ProcessStartInfo("shutdown.exe", $"{how} /t 0") { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
        return how == "/r" ? "⏻ Restarting…" : "⏻ Shutting down…";
    }

    [DllImport("powrprof.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetSuspendState([MarshalAs(UnmanagedType.Bool)] bool hibernate, [MarshalAs(UnmanagedType.Bool)] bool force, [MarshalAs(UnmanagedType.Bool)] bool disableWakeEvent);

    private static string Open(string? file)
    {
        if (string.IsNullOrWhiteSpace(file)) return "Pick the program for this key on the Layers page";
        var before = TopWindows();
        Process.Start(new ProcessStartInfo(file) { UseShellExecute = true })?.Dispose();
        // Windows keeps a program started from the background behind the window in front (it looked like nothing
        // happened): wait for its new window and bring it forward.
        _ = Task.Run(async () =>
        {
            for (int i = 0; i < 50; i++)
            {
                await Task.Delay(100);
                var fresh = TopWindows().Except(before).FirstOrDefault();
                if (fresh == IntPtr.Zero) continue;
                ToFront(fresh);
                return;
            }
        });
        return $"▶ {System.IO.Path.GetFileNameWithoutExtension(file)}";
    }

    /// <summary>The visible top-level windows with a title, newest first (the order Windows keeps them in).</summary>
    private static List<IntPtr> TopWindows()
    {
        var list = new List<IntPtr>();
        EnumWindows((h, _) =>
        {
            if (IsWindowVisible(h) && GetWindowTextLength(h) > 0) list.Add(h);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// <summary>Brings a window to the front, also from the background (borrowing the front window's input for a moment).</summary>
    private static void ToFront(IntPtr window)
    {
        var front = GetForegroundWindow();
        if (front == window) return;
        uint frontThread = GetWindowThreadProcessId(front, out _), mine = GetCurrentThreadId();
        bool attached = frontThread != 0 && frontThread != mine && AttachThreadInput(mine, frontThread, true);
        try
        {
            if (IsIconic(window)) ShowWindow(window, 9); // SW_RESTORE
            BringWindowToTop(window);
            SetForegroundWindow(window);
        }
        finally
        {
            if (attached) AttachThreadInput(mine, frontThread, false);
        }
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int cmd);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint attach, uint attachTo, bool on);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LockWorkStation();
}
