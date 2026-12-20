using System.Diagnostics;
using Sonix.Keyboard;
using Sonix.Keyboard.Layout;

namespace KeyboardStudio.Services.Live;

public enum LiveEffect
{
    Off,
    Music,
    RainbowWave,
    Breathing,
    Starlight,
    Ripples,
    /// <summary>The whole keyboard goes from the idle color to the busy color with the CPU load.</summary>
    CpuLoad,
    /// <summary>The keyboard shows a blurred copy of the screen.</summary>
    Ambient,
    /// <summary>Pressed keys light up and fade.</summary>
    TypingGlow,
    /// <summary>A ring spreads across the keyboard from each pressed key.</summary>
    TypingRipple,
    /// <summary>Each press splashes a spot of a new color.</summary>
    TypingSplash,
    /// <summary>The keyboard goes from the slow to the fast color with the typing speed; F1–F12 show it as a bar.</summary>
    TypingSpeed,
    /// <summary>Keys warm up with use and cool down slowly: a live heatmap.</summary>
    TypingHeat,
    /// <summary>The whole keyboard in the accent color chosen in Windows, following it when it changes.</summary>
    WindowsAccent,
}

/// <summary>How the voice meter is colored.</summary>
public enum VoiceColors
{
    /// <summary>Discord's color from the app colors (the same as its message pulse).</summary>
    App,
    One,
    /// <summary>From the bottom color to the top color up each column.</summary>
    Two,
}

public enum MusicStyle
{
    /// <summary>Spectrum bars: low notes on the left, rising from the bottom row.</summary>
    Bars,
    /// <summary>The whole keyboard pulses with the beat.</summary>
    Pulse,
    /// <summary>No graph: the whole keyboard fades from the quiet color to the loud color with the volume.</summary>
    Color,
    /// <summary>Spectrum bars whose color goes from the quiet color to the loud color with the volume.</summary>
    BarsColor,
}

/// <summary>Live-lighting choices for one keyboard, saved with its settings. Immutable: the engine thread reads a snapshot.</summary>
public sealed record LiveSettings
{
    public LiveEffect Effect { get; init; } = LiveEffect.Off;
    public MusicStyle Style { get; init; } = MusicStyle.Bars;
    /// <summary>1..10.</summary>
    public int Speed { get; init; } = 5;
    /// <summary>10..100 (%), sent as the stock brightness factor.</summary>
    public int Brightness { get; init; } = 100;
    /// <summary>1..10, music only.</summary>
    public int Sensitivity { get; init; } = 5;
    /// <summary>Music only: show the visualizer only while sound is playing; otherwise the keyboard keeps its own lighting.</summary>
    public bool OnlyWhenPlaying { get; init; } = true;
    public string Color1 { get; init; } = "#00E5FF";
    public string Color2 { get; init; } = "#B48CFF";
    /// <summary>Start the effect when KeyGlow Studio starts (it then runs from the tray).</summary>
    public bool StartWithApp { get; init; }
    public bool MicMuteAlert { get; init; }
    public bool VolumeAlert { get; init; }
    /// <summary>While Caps Lock is on, the letter keys and Caps Lock light up amber.</summary>
    public bool CapsLockAlert { get; init; }
    /// <summary>Keys with a remap on the normal layer are shown in cyan.</summary>
    public bool RemapHighlight { get; init; }
    /// <summary>When an app asks for attention (its taskbar button blinks), the keyboard pulses in that app's color.</summary>
    public bool AttentionAlert { get; init; }
    /// <summary>App (program name, as <see cref="AutoSwitcher.NormalizeApp"/> gives it) → pulse color; others pulse <see cref="AttentionColor"/>.</summary>
    public Dictionary<string, string> AttentionColors { get; init; } = DefaultAttentionColors();
    public string AttentionColor { get; init; } = "#2659FF";
    /// <summary>Pulse again this often (seconds) until the app is opened; 0 pulses once.</summary>
    public int AttentionRepeatSeconds { get; init; } = 30;
    /// <summary>Discord's message sound pulses the keyboard in Discord's attention color (Discord doesn't blink its taskbar button in games).</summary>
    public bool DiscordSoundAlert { get; init; }
    /// <summary>Holding Ctrl, Win or Alt (Ctrl+Shift too) lights the keys of common shortcuts, see <see cref="Shortcuts"/>.</summary>
    public bool ShortcutHelper { get; init; }
    public string ShortcutColor { get; init; } = "#4DFF73";
    /// <summary>The held modifier keys.</summary>
    public string HeldKeyColor { get; init; } = "#FFFFFF";
    /// <summary>Brightness of the other keys while the shortcuts show, 0..60 (%).</summary>
    public int ShortcutDim { get; init; } = 8;
    /// <summary>Shortcuts not to light up, by <see cref="Shortcuts.Id"/>.</summary>
    public List<string> HiddenShortcuts { get; init; } = [];
    /// <summary>When the input language isn't <see cref="MainLanguage"/>, the keys that switch language light up.</summary>
    public bool LanguageAlert { get; init; }
    /// <summary>Culture name of the main input language ("en-US"); null means Windows' default input language.</summary>
    public string? MainLanguage { get; init; }
    /// <summary>Culture name ("bg-BG") → color of the language-switch keys while typing in it; others <see cref="LanguageColor"/>.</summary>
    public Dictionary<string, string> LanguageColors { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public string LanguageColor { get; init; } = "#FF33B3";
    /// <summary>The C key flashes when something is copied to the clipboard.</summary>
    public bool ClipboardAlert { get; init; }
    public string ClipboardColor { get; init; } = "#33FF4D";
    /// <summary>While Num Lock is off, the number pad glows.</summary>
    public bool NumLockAlert { get; init; }
    public string NumLockColor { get; init; } = "#FF9E00";
    /// <summary>While Scroll Lock is on, the number pad shows CPU, GPU and RAM use as three columns, see <see cref="LiveEngine.PadMeterKey"/>.</summary>
    public bool StatsPad { get; init; }
    public string StatsLowColor { get; init; } = "#33FF4D";
    public string StatsHighColor { get; init; } = "#FF3B30";
    /// <summary>CPU temperature and voltage from HWiNFO: the keyboard pulses red when either reaches its limit.</summary>
    public bool CpuSensorAlert { get; init; }
    /// <summary>Volts; Intel's fixed microcode keeps 13th/14th gen requests at or below 1.55 V.</summary>
    public double VoltLimit { get; init; } = 1.50;
    /// <summary>°C; these CPUs throttle at 100 °C.</summary>
    public int TempLimit { get; init; } = 95;
    /// <summary>
    /// While you're away (Windows locked, the screen off, or no input for <see cref="AwayIdleMinutes"/>), the keyboard
    /// dims to <see cref="LockedLevel"/>. The name is from when it only followed the lock.
    /// </summary>
    public bool LockedGlow { get; init; }
    /// <summary>0..60 (%); 0 turns the lights off.</summary>
    public int LockedLevel { get; init; } = 15;
    /// <summary>Minutes without a key press or mouse move that count as away; 0 means only the lock and the screen count.</summary>
    public int AwayIdleMinutes { get; init; } = 10;
    /// <summary>Between <see cref="NightStart"/> and <see cref="NightEnd"/> (hours, may pass midnight) everything is dimmed to <see cref="NightLevel"/>.</summary>
    public bool NightDim { get; init; }
    public int NightStart { get; init; } = 23;
    public int NightEnd { get; init; } = 7;
    /// <summary>5..80 (%).</summary>
    public int NightLevel { get; init; } = 30;
    /// <summary>The number pad shows a moving level meter while someone talks in Discord voice chat.</summary>
    public bool DiscordVoice { get; init; }
    public VoiceColors DiscordVoiceColors { get; init; } = VoiceColors.App;
    /// <summary>The color with <see cref="VoiceColors.One"/>, the bottom color with <see cref="VoiceColors.Two"/>.</summary>
    public string DiscordVoiceColor { get; init; } = "#5865F2";
    /// <summary>The top color with <see cref="VoiceColors.Two"/>.</summary>
    public string DiscordVoiceColor2 { get; init; } = "#FF33B3";
    /// <summary>While World of Warcraft is in front, the keys bound to action bars light up in each bar's color.</summary>
    public bool WowKeybinds { get; init; }
    /// <summary>Colors of action bars 1..8 and of other spells (stance, pet, macros), see <see cref="WowBindings.Bars"/>.</summary>
    public List<string> WowBarColors { get; init; } = DefaultWowColors();
    /// <summary>Brightness of the unbound keys while WoW is in front, 0..60 (%).</summary>
    public int WowDim { get; init; } = 10;
    /// <summary>Ctrl+Alt+→ and Ctrl+Alt+← switch between <see cref="HotkeyEffects"/> (all effects when empty) and off.</summary>
    public bool EffectHotkeys { get; init; }
    public List<LiveEffect> HotkeyEffects { get; init; } = [];

    public static List<string> DefaultWowColors() =>
        ["#FF3B30", "#FF9E00", "#FFE600", "#33FF4D", "#00E5FF", "#2659FF", "#B48CFF", "#FF33B3", "#FFFFFF"];

    /// <summary>The color of WoW action bar <paramref name="bar"/> (1..9).</summary>
    internal string WowColor(int bar) =>
        WowBarColors is { } list && bar >= 1 && bar <= list.Count ? list[bar - 1] : DefaultWowColors()[Math.Clamp(bar, 1, 9) - 1];
    /// <summary>While a timer runs, F1–F12 show the time left as a bar that drains from the right.</summary>
    public bool TimerBar { get; init; } = true;
    public string TimerColor { get; init; } = "#FFB000";
    /// <summary>The whole keyboard flashes in this color when the time is up.</summary>
    public string TimerFlashColor { get; init; } = "#FFFFFF";
    /// <summary>While Steam downloads, F1–F12 fill up with its progress; they flash <see cref="SteamDoneColor"/> when it finishes.</summary>
    public bool SteamDownloadBar { get; init; }
    public string SteamColor { get; init; } = "#66C0F4";
    public string SteamDoneColor { get; init; } = "#33FF4D";

    /// <summary>Whether any alert is on (they need the keyboard's own colors as a base).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool AnyAlert => MicMuteAlert || VolumeAlert || CapsLockAlert || RemapHighlight || AttentionAlert || ShortcutHelper
                            || LanguageAlert || ClipboardAlert || NumLockAlert || LockedGlow || SteamDownloadBar || DiscordSoundAlert || StatsPad || CpuSensorAlert
                            || NightDim || DiscordVoice || WowKeybinds;

    public static Dictionary<string, string> DefaultAttentionColors() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["discord"] = "#5865F2",
        ["whatsapp"] = "#25D366",
        ["whatsapp.root"] = "#25D366",
        ["telegram"] = "#2AABEE",
        ["slack"] = "#E01E5A",
        ["ms-teams"] = "#6264A7",
        ["signal"] = "#3A76F0",
        ["steamwebhelper"] = "#66C0F4",
    };
}

/// <summary>
/// Streams live colors to one keyboard (<see cref="RealtimeFrame"/>) from a background thread, about 25 frames a second.
/// Nothing is stored on the keyboard: when no effect and no alert is showing, nothing is sent and the keyboard goes
/// back to its own lighting by itself about a second later.
/// </summary>
public sealed partial class LiveEngine : IDisposable
{
    private const int FrameMs = 40; // 25 fps; the stock app's fastest is 30 ms
    /// <summary>How long the visualizer keeps going after the sound stops (gaps between songs, quiet passages).</summary>
    private static readonly TimeSpan MusicHold = TimeSpan.FromSeconds(2);

    /// <summary>
    /// The keyboard keeps showing the last streamed frame for a few seconds before it goes back to its own lighting.
    /// When an alert or effect ends, frames of the user's own key colors are sent for this long, so their colors come
    /// back at once and the keyboard's own switch-back later changes nothing visible.
    /// </summary>
    private static readonly TimeSpan Handover = TimeSpan.FromSeconds(1);
    private readonly DeviceContext _device;
    private readonly List<LayoutKey> _keys;
    private readonly float _minX, _maxX, _minY, _maxY;
    private readonly Thread _thread;
    private volatile bool _running = true;
    private volatile LiveSettings _cfg;
    private volatile bool _effectOn;
    private DateTime? _timerEnd;
    private DateTime? _flashUntil;

    /// <summary>Raised on the engine thread after each frame (preview and status); keep handlers cheap.</summary>
    public event Action<IReadOnlyDictionary<int, (byte R, byte G, byte B)>?, string>? Frame;

    public LiveEngine(DeviceContext device)
    {
        _device = device;
        _keys = KeyboardLayout.Load(device.Model).Keys.GroupBy(k => k.Led).Select(g => g.First()).ToList();
        _minX = _keys.Min(k => k.X + k.W / 2f);
        _maxX = _keys.Max(k => k.X + k.W / 2f);
        _minY = _keys.Min(k => k.Y + k.H / 2f);
        _maxY = _keys.Max(k => k.Y + k.H / 2f);
        _cfg = device.Settings.Live;
        _effectOn = _cfg.StartWithApp && _cfg.Effect != LiveEffect.Off;
        _thread = new Thread(Loop) { IsBackground = true, Name = $"Live lighting {device.Model.Id}", Priority = ThreadPriority.AboveNormal };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    public LiveSettings Settings
    {
        get => _cfg;
        set => _cfg = value;
    }

    /// <summary>Whether the chosen effect is playing (alerts work either way).</summary>
    public bool EffectOn
    {
        get => _effectOn;
        set => _effectOn = value;
    }

    /// <summary>Whether the volume alert wants to hear the volume keys (to flash when they hit the end of the scale).</summary>
    public bool WantsVolumeKeys => _running && _cfg.VolumeAlert;

    /// <summary>
    /// A volume key went down (from the UI thread). At 100% or 0% Windows doesn't change the volume, so there is nothing
    /// to see from the level alone: this lets the number row flash white (already at max) or red (already at 0).
    /// </summary>
    public void VolumeKey(bool up) => _volumeKey = up ? 1 : -1;

    private volatile int _volumeKey;

    /// <summary>
    /// Whether a full-keyboard overlay (the WoW keybinds) is being shown right now, drawn over the profile's colors as the
    /// app knows them. While it is, writing those colors to the keyboard would only interrupt it (see AutoSwitcher).
    /// </summary>
    public bool CoversKeyboard => _running && DateTime.Now - _covers < TimeSpan.FromMilliseconds(300) && _device.Service.IsConnected;

    private DateTime _covers = DateTime.MinValue;

    /// <summary>Whether the engine can draw on the keyboard right now (running, connected by USB).</summary>
    public bool CanDraw => _running && _device.Service.IsConnected;

    /// <summary>
    /// An app's lighting profile is shown live instead of written (see AutoSwitcher): its per-key colors, already loaded
    /// into the settings, are drawn until this is turned off, then the keyboard's own colors come back.
    /// </summary>
    public volatile bool AppLighting;

    public DateTime? TimerEnd => _timerEnd;

    public void StartTimer(TimeSpan length)
    {
        _timerLength = length;
        _timerEnd = DateTime.Now + length;
    }

    public void CancelTimer() => _timerEnd = null;

    /// <summary>Shows the CPU warning blinking for 3 s (if that alert is on), to see what it looks like.</summary>
    public void TestSensorWarning() => _sensorWarnUntil = DateTime.Now.AddSeconds(3);

    /// <summary>Flashes the whole keyboard in <paramref name="colorHex"/> (white if null): the timer alert, also used by the test button.</summary>
    public void Flash(string? colorHex = null)
    {
        _flashHex = colorHex;
        _flashUntil = DateTime.Now.AddSeconds(1.8);
    }

    /// <summary>The Steam download shown on F1–F12 (null when none, or the bar is off).</summary>
    public SteamDownload? SteamNow => _steamNow;

    /// <summary>A pretend download for choosing colors: F1–F12 fill over 4 s, then flash the done color.</summary>
    public void TestSteamBar() => _steamTestStart = DateTime.Now;

    private TimeSpan _timerLength;
    private volatile string? _flashHex;
    private volatile SteamDownload? _steamNow;
    private DateTime? _steamTestStart;
    private DateTime? _rowFlashUntil;
    private Rgb _rowFlashColor;
    private DateTime _volumeMaxUntil = DateTime.MinValue, _volumeMinUntil = DateTime.MinValue;
    private readonly SteamDownloads _steam = new();
    private static readonly TimeSpan SteamTestLength = TimeSpan.FromSeconds(4);
    /// <summary>When a timer and a download both show, the F row switches between them this often.</summary>
    private const double BarSwitchSeconds = 4;

    /// <summary>
    /// Two soft pulses: an app asked for attention (or the test button), in <paramref name="colorHex"/> (that app's
    /// color) or the default one. Shown only if that alert is on.
    /// </summary>
    public void Attention(string? colorHex = null)
    {
        _attentionHex = colorHex;
        _attentionUntil = DateTime.Now.AddSeconds(1.6);
    }

    /// <summary>Something was copied to the clipboard: the C key blinks (if that alert is on).</summary>
    public void ClipboardCopied() => Interlocked.Exchange(ref _copiedTicks, DateTime.Now.Ticks);

    /// <summary>Whether Windows is locked (set from the session notifications on the UI thread).</summary>
    public bool Locked
    {
        get => _locked;
        set
        {
            if (value && !_locked) _awaySignal = DateTime.Now;
            _locked = value;
        }
    }

    /// <summary>When Windows locked or the screen went off.</summary>
    private DateTime _awaySignal = DateTime.MinValue;

    private volatile bool _locked;

    /// <summary>Whether the screen is off (set from Windows' display notifications on the UI thread).</summary>
    public bool DisplayOff
    {
        get => _displayOff;
        set
        {
            if (value && !_displayOff) _awaySignal = DateTime.Now;
            _displayOff = value;
        }
    }

    private volatile bool _displayOff;

    /// <summary>
    /// Whether you count as away: Windows locked or the screen off, at once (the Win+L press itself doesn't count), but
    /// not after a key press on the lock screen (until a few seconds without input), or no input for the chosen minutes.
    /// <paramref name="sinceSignal"/>: seconds since it locked or the screen went off.
    /// </summary>
    internal static bool IsAway(LiveSettings cfg, bool locked, bool displayOff, double idleSeconds, double sinceSignal = double.PositiveInfinity) =>
        cfg.LockedGlow && ((locked || displayOff) && idleSeconds >= Math.Min(3, sinceSignal - 0.5) || cfg.AwayIdleMinutes > 0 && idleSeconds >= cfg.AwayIdleMinutes * 60);

    private volatile string? _attentionHex;
    private long _copiedTicks; // DateTime ticks of the last copy, 0 = none (set on the UI thread, read by the loop)
    /// <summary>How long the copy flash lasts, in seconds: two blinks, then a fade back.</summary>
    internal const double CopyFlashLength = 1.0;
    private static readonly Rgb ShortcutGreen = new(0.3, 1, 0.45);
    private static readonly Rgb LanguagePink = new(1, 0.2, 0.7);
    private static readonly Rgb ClipboardGreen = new(0.2, 1, 0.3);
    /// <summary>How long a modifier is held before the shortcut helper shows (a quick Ctrl+C shows nothing).</summary>
    private static readonly TimeSpan ShortcutHold = TimeSpan.FromMilliseconds(450);

    private DateTime? _attentionUntil;
    private static readonly Rgb Amber = new(1, 0.62, 0);
    private static readonly Rgb Remapped = new(0, 0.85, 1);
    private static readonly Rgb AttentionBlue = new(0.15, 0.35, 1); // the default; LiveSettings.AttentionColor

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetKeyState(int virtualKey);

    /// <summary>The Caps Lock toggle (the same call Console.CapsLock uses; works from a background thread).</summary>
    private static bool CapsLockOn() => (GetKeyState(0x14) & 1) != 0;

    /// <summary>LEDs of keys with a remap on the normal layer. The UI thread may be editing the map, so a failed copy just skips a frame.</summary>
    private IReadOnlyCollection<int> RemappedLeds()
    {
        try
        {
            return _device.Settings.KeyMapTop.Keys.ToArray();
        }
        catch (InvalidOperationException)
        {
            return [];
        }
    }

    /// <summary>Effects that make sense as a still picture (music and starlight depend on what happened before).</summary>
    public static bool CanSnapshot(LiveEffect e) => e is LiveEffect.RainbowWave or LiveEffect.Breathing or LiveEffect.Ripples;

    /// <summary>
    /// A still frame of <paramref name="cfg"/>'s effect for "save as my key colors" (breathing at its brightest), with the
    /// brightness already applied. Pure: safe to call from the UI thread while the engine runs.
    /// </summary>
    public Dictionary<int, (byte R, byte G, byte B)>? Snapshot(LiveSettings cfg)
    {
        if (!CanSnapshot(cfg.Effect)) return null;
        double speed = Math.Clamp(cfg.Speed, 1, 10) / 5.0;
        double t = cfg.Effect == LiveEffect.Breathing ? 2 / speed : 0;
        var colors = new Dictionary<int, Rgb>();
        RenderEffect(cfg, t, colors, null);
        double k = Math.Clamp(cfg.Brightness, 10, 100) / 100.0;
        return colors.ToDictionary(kv => kv.Key, kv => (kv.Value * k).ToBytes());
    }

    // ------------------------------------------------------------------ loop

    private void Loop()
    {
        LoopbackCapture? audio = null;
        var levels = new EndpointLevels();
        var spectrum = new Spectrum();
        var clock = Stopwatch.StartNew();
        float? lastVolume = null;
        bool? lastSpeakerMute = null;
        DateTime volumeShownUntil = DateTime.MinValue;
        DateTime lastSound = DateTime.MinValue;
        string lastState = "";
        DateTime handoverUntil = DateTime.MinValue;
        bool? lastCaps = null;
        var heldGroup = ModifierGroup.None;
        var heldSince = DateTime.MinValue;
        DateTime langNext = DateTime.MinValue, switchKeysNext = DateTime.MinValue;
        IReadOnlyList<int> switchKeys = [];
        string? defaultLanguage = null;
        bool otherLanguage = false;
        string? currentLanguage = null;
        var heartbeat = Stopwatch.StartNew();
        var colors = new Dictionary<int, Rgb>();

        while (_running)
        {
            long frameStart = clock.ElapsedMilliseconds;
            long audioMs = 0, sendMs = 0;
            Sonix.Keyboard.SonixKeyboard.StreamTiming timing = default;
            var cfg = _cfg;
            string status = "";
            try
            {
                colors.Clear();
                double t = clock.Elapsed.TotalSeconds;
                bool music = _effectOn && cfg.Effect == LiveEffect.Music;
                bool waitingForMusic = false;
                if (music)
                {
                    long a0 = clock.ElapsedMilliseconds;
                    audio ??= new LoopbackCapture();
                    var speakers = levels.Speakers();
                    double volume = speakers is var (vol, mute) ? (mute ? 0 : vol) : 1;
                    if (audio.Pull()) spectrum.Update(audio, cfg.Sensitivity, volume);
                    else spectrum.Silence();
                    audioMs = clock.ElapsedMilliseconds - a0;
                    if (spectrum.Sounding) lastSound = DateTime.Now;
                    // Only while something plays: after a short silence, stop sending so the keyboard shows its own lighting.
                    waitingForMusic = cfg.OnlyWhenPlaying && DateTime.Now - lastSound > MusicHold;
                }
                else if (audio is not null)
                {
                    audio.Dispose();
                    audio = null;
                    lastSound = DateTime.MinValue;
                }

                // While you're away the effect rests (the dimmed keyboard replaces everything).
                bool away = IsAway(cfg, _locked, _displayOff, cfg.LockedGlow ? SystemSignals.IdleSeconds() : 0, (DateTime.Now - _awaySignal).TotalSeconds);
                if (away != _wasAway)
                {
                    LiveLog.Write(away ? "away: dimming" : "back: lights up");
                    _wasAway = away;
                }
                bool effect = _effectOn && cfg.Effect != LiveEffect.Off && !waitingForMusic && !away;
                if (effect) RenderEffect(cfg, t, colors, spectrum);

                // ---- alerts on top
                bool alert = false;
                bool wow = false;
                if (cfg.WowKeybinds && !away && WowInFront() is { } binds)
                {
                    wow = true;
                    _covers = DateTime.Now;
                    // Holding Win shows the Windows shortcuts instead (the game has no Win bindings).
                    if (!SystemSignals.WinHeld())
                    {
                        // Under the keybinds: WoW's own lighting profile right away, without waiting for the switcher.
                        if (!WowProfileBase(colors)) EnsureBase(colors);
                        DrawWowKeys(cfg, colors, binds, SystemSignals.HeldWowMods());
                        alert = true;
                    }
                }
                if (cfg.DiscordVoice && VoiceHistory(DiscordPings.VoiceLevel))
                {
                    // Someone talks: the number pad becomes a scrolling level meter (alerts after this draw over it).
                    EnsureBase(colors);
                    var (bottom, top) = VoiceMeterColors(cfg);
                    DrawVoicePad(colors, bottom, top);
                    alert = true;
                }
                if (_timerEnd is { } end && DateTime.Now >= end)
                {
                    _timerEnd = null;
                    Flash(cfg.TimerFlashColor);
                }

                // ---- progress bars on F1–F12: timer and Steam download
                double? timerFill = cfg.TimerBar && _timerEnd is { } tEnd && _timerLength > TimeSpan.Zero
                    ? Math.Clamp((tEnd - DateTime.Now) / _timerLength, 0, 1) : null;
                double? steamFill = null;
                if (_steamTestStart is { } testStart)
                {
                    double p = (DateTime.Now - testStart) / SteamTestLength;
                    if (p < 1) steamFill = p;
                    else
                    {
                        _steamTestStart = null;
                        RowFlash(cfg.SteamDoneColor);
                    }
                }
                else if (cfg.SteamDownloadBar)
                {
                    if (_steam.Poll() is { } finished)
                    {
                        LiveLog.Write($"Steam download finished: {finished}");
                        RowFlash(cfg.SteamDoneColor);
                    }
                    _steamNow = _steam.Current;
                    if (_steam.Current is { } dl) steamFill = dl.Progress;
                }
                else _steamNow = null;
                if (timerFill is not null || steamFill is not null)
                {
                    EnsureBase(colors);
                    // Both: take turns.
                    bool showTimer = timerFill is not null && (steamFill is null || (int)(t / BarSwitchSeconds) % 2 == 0);
                    DrawFRowBar(colors, showTimer ? timerFill!.Value : steamFill!.Value, ColorOr(showTimer ? cfg.TimerColor : cfg.SteamColor, Amber));
                    alert = true;
                }
                if (_rowFlashUntil is { } rowUntil)
                {
                    if (DateTime.Now < rowUntil)
                    {
                        EnsureBase(colors);
                        // Three flashes of the F row over 1.8 s.
                        bool on = (rowUntil - DateTime.Now).TotalSeconds % 0.6 > 0.3;
                        foreach (var k in FRow()) colors[k.Led] = on ? _rowFlashColor : _rowFlashColor * 0.08;
                        alert = true;
                    }
                    else _rowFlashUntil = null;
                }

                if (_flashUntil is { } until)
                {
                    if (DateTime.Now < until)
                    {
                        EnsureBase(colors);
                        // Three flashes.
                        double phase = (until - DateTime.Now).TotalSeconds % 0.6;
                        var flashColor = ColorOr(_flashHex, Rgb.White);
                        if (phase > 0.3) foreach (var k in _keys) colors[k.Led] = flashColor;
                        alert = true;
                    }
                    else _flashUntil = null;
                }
                if (cfg.VolumeAlert && levels.Speakers() is var (level, muted))
                {
                    // A volume key at the end of the scale: Windows leaves the level as it is, so show it here.
                    int key = Interlocked.Exchange(ref _volumeKey, 0);
                    if (key == 1 && !muted && level >= 0.995 || key == -1 && level <= 0.005)
                    {
                        volumeShownUntil = DateTime.Now.AddSeconds(1.5);
                        if (key == 1) _volumeMaxUntil = DateTime.Now.AddSeconds(0.6);
                        else _volumeMinUntil = DateTime.Now.AddSeconds(0.6);
                    }
                    if (lastVolume is { } lv && (Math.Abs(lv - level) > 0.005 || lastSpeakerMute != muted))
                    {
                        volumeShownUntil = DateTime.Now.AddSeconds(1.5);
                        // Turned all the way up: the number row flashes white twice.
                        if (!muted && level >= 0.995) _volumeMaxUntil = DateTime.Now.AddSeconds(0.6);
                        // Turned all the way down: it flashes red twice.
                        if (!muted && level <= 0.005) _volumeMinUntil = DateTime.Now.AddSeconds(0.6);
                    }
                    lastVolume = level;
                    lastSpeakerMute = muted;
                    if (DateTime.Now < volumeShownUntil)
                    {
                        EnsureBase(colors);
                        DrawVolume(colors, level, muted);
                        if (DateTime.Now < _volumeMaxUntil && (_volumeMaxUntil - DateTime.Now).TotalSeconds % 0.3 > 0.15)
                            foreach (var k in NumberRow()) colors[k.Led] = Rgb.White;
                        if (DateTime.Now < _volumeMinUntil && (_volumeMinUntil - DateTime.Now).TotalSeconds % 0.3 > 0.15)
                            foreach (var k in NumberRow()) colors[k.Led] = new Rgb(1, 0, 0);
                        alert = true;
                    }
                }
                if (cfg.MicMuteAlert && levels.MicMuted() == true)
                {
                    EnsureBase(colors);
                    double pulse = 0.55 + 0.45 * Math.Sin(t * Math.PI * 1.2);
                    foreach (var k in _keys.Where(k => k.Code is >= 0x3A and <= 0x45)) // F1..F12
                        colors[k.Led] = new Rgb(1, 0, 0) * pulse;
                    alert = true;
                }
                if (cfg.RemapHighlight && RemappedLeds() is { Count: > 0 } remapped)
                {
                    EnsureBase(colors);
                    foreach (var led in remapped) colors[led] = Remapped;
                    alert = true;
                }
                if (cfg.NumLockAlert && !SystemSignals.NumLockOn())
                {
                    EnsureBase(colors);
                    foreach (var k in _keys.Where(k => k.Code is >= 0x53 and <= 0x63)) // Num Lock and the number pad
                        colors[k.Led] = ColorOr(cfg.NumLockColor, Amber);
                    alert = true;
                }
                if (cfg.StatsPad && SystemSignals.ScrollLockOn())
                {
                    EnsureBase(colors);
                    DrawStatsPad(cfg, colors);
                    alert = true;
                }
                if (cfg.LanguageAlert)
                {
                    if (DateTime.Now >= langNext)
                    {
                        langNext = DateTime.Now.AddMilliseconds(300);
                        if (DateTime.Now >= switchKeysNext)
                        {
                            switchKeys = SystemSignals.LanguageSwitchKeys();
                            defaultLanguage = SystemSignals.DefaultLanguage();
                            switchKeysNext = DateTime.Now.AddSeconds(30);
                        }
                        string? main = cfg.MainLanguage ?? defaultLanguage;
                        string? now = SystemSignals.CurrentLanguage();
                        // Unknown (no window in front, locked screen): keep what was shown.
                        if (now is not null && main is not null)
                        {
                            otherLanguage = !string.Equals(now, main, StringComparison.OrdinalIgnoreCase);
                            currentLanguage = now;
                        }
                    }
                    if (otherLanguage)
                    {
                        EnsureBase(colors);
                        var langColor = ColorOr(LanguageColorFor(cfg, currentLanguage), LanguagePink);
                        foreach (var k in _keys.Where(k => switchKeys.Contains(k.Code))) colors[k.Led] = langColor;
                        alert = true;
                    }
                }
                // Diagnostics for "the Caps Lock highlight sometimes doesn't show": every change the engine sees, and
                // a sign of life every 5 minutes (a gap in the log then means the thread was stuck).
                bool caps = CapsLockOn();
                if (caps != lastCaps)
                {
                    if (lastCaps is not null) LiveLog.Write($"Caps Lock {(caps ? "on" : "off")} (highlight {(cfg.CapsLockAlert ? "on" : "off")})");
                    lastCaps = caps;
                }
                if (heartbeat.Elapsed > TimeSpan.FromMinutes(5))
                {
                    LiveLog.Write($"running (state: {lastState})");
                    heartbeat.Restart();
                }
                if (cfg.CapsLockAlert && caps)
                {
                    EnsureBase(colors);
                    foreach (var k in _keys.Where(k => k.Code is >= 0x04 and <= 0x1D or 0x39)) // A..Z, Caps Lock
                        colors[k.Led] = Amber;
                    alert = true;
                }
                // In WoW, Ctrl, Shift and Alt show the game's bindings instead.
                if (cfg.ShortcutHelper && !(wow && !SystemSignals.WinHeld()))
                {
                    var group = SystemSignals.HeldModifiers();
                    // Going from one held group to another (Ctrl, then Ctrl+Shift) keeps showing: no new wait.
                    if (group != heldGroup)
                    {
                        if (heldGroup == ModifierGroup.None || group == ModifierGroup.None) heldSince = DateTime.Now;
                        heldGroup = group;
                    }
                    if (group != ModifierGroup.None && DateTime.Now - heldSince >= ShortcutHold)
                    {
                        // The shortcut keys bright on a dimmed keyboard, the held modifiers white.
                        EnsureBase(colors);
                        double dim = Math.Clamp(cfg.ShortcutDim, 0, 60) / 100.0;
                        foreach (var k in _keys) colors[k.Led] = colors[k.Led] * dim;
                        var keys = Shortcuts.Shown(group, cfg.HiddenShortcuts).Select(s => s.Code).ToHashSet();
                        Rgb keyColor = ColorOr(cfg.ShortcutColor, ShortcutGreen), heldColor = ColorOr(cfg.HeldKeyColor, Rgb.White);
                        var mods = Shortcuts.ModifierKeys(group);
                        foreach (var k in _keys)
                        {
                            if (keys.Contains(k.Code)) colors[k.Led] = keyColor;
                            else if (mods.Contains(k.Code)) colors[k.Led] = heldColor;
                        }
                        alert = true;
                    }
                }
                long copiedTicks = Interlocked.Read(ref _copiedTicks);
                if (copiedTicks != 0)
                {
                    double since = (DateTime.Now - new DateTime(copiedTicks)).TotalSeconds;
                    if (cfg.ClipboardAlert && since < CopyFlashLength)
                    {
                        // C blinks in the copy color on a dimmed keyboard, so it shows whatever color C already has
                        // (and also while the shortcut helper paints C in its own color).
                        EnsureBase(colors);
                        var (key, others) = CopyFlash(since);
                        foreach (var k in _keys) colors[k.Led] = colors[k.Led] * others;
                        var copyColor = ColorOr(cfg.ClipboardColor, ClipboardGreen);
                        foreach (var k in _keys.Where(k => k.Code == 0x06)) colors[k.Led] = Rgb.Lerp(colors[k.Led], copyColor, key); // C
                        alert = true;
                    }
                    else Interlocked.CompareExchange(ref _copiedTicks, 0, copiedTicks); // unless a new copy came in
                }
                if (cfg.CpuSensorAlert)
                {
                    HwInfoMonitor.Want();
                    if (DateTime.Now >= _sensorNext)
                    {
                        _sensorNext = DateTime.Now.AddSeconds(1);
                        var s = HwInfoMonitor.Latest;
                        bool wasOn = _tempWatch.Active || _voltWatch.Active;
                        // Off again a little under the limit: 3 °C, 0.02 V.
                        bool hot = _tempWatch.Feed(s?.Temperature?.Value, cfg.TempLimit, 3);
                        bool high = _voltWatch.Feed(s?.Voltage?.Value, cfg.VoltLimit, 0.02);
                        if (hot || high)
                            LiveLog.Write(hot ? $"warning: CPU at {s!.Value.Temperature!.Value.Value:0} °C ({s.Value.Temperature.Value.Label}), limit {cfg.TempLimit} °C"
                                              : $"warning: CPU at {s!.Value.Voltage!.Value.Value:0.000} V ({s.Value.Voltage.Value.Label}), limit {cfg.VoltLimit:0.00} V");
                        if (wasOn && !_tempWatch.Active && !_voltWatch.Active) LiveLog.Write("warning over: CPU back under the limit");
                    }
                    if (_tempWatch.Active || _voltWatch.Active || DateTime.Now < _sensorWarnUntil)
                    {
                        // Hard red on/off blinking, 2.5 times a second, for as long as it stays over: meant to be noticed.
                        bool on = DateTime.Now.TimeOfDay.TotalMilliseconds % 400 < 200;
                        foreach (var k in _keys) colors[k.Led] = on ? new Rgb(1, 0, 0) : new Rgb(0, 0, 0);
                        alert = true;
                    }
                }
                if (_attentionUntil is { } att)
                {
                    if ((cfg.AttentionAlert || cfg.DiscordSoundAlert) && DateTime.Now < att)
                    {
                        EnsureBase(colors);
                        // Two soft pulses over 1.6 s in the app's color, on top of everything.
                        string? hex = _attentionHex ?? cfg.AttentionColor;
                        var pulseColor = hex is not null && KeyboardSetup.TryParseColor(hex, out _) ? Rgb.Parse(hex) : AttentionBlue;
                        double remaining = (att - DateTime.Now).TotalSeconds;
                        double pulse = Math.Pow(Math.Sin(remaining / 1.6 * Math.PI * 2), 2);
                        foreach (var k in _keys) colors[k.Led] = Rgb.Lerp(colors[k.Led], pulseColor, pulse);
                        alert = true;
                    }
                    else _attentionUntil = null;
                }
                // An app's lighting profile, drawn live (alerts above already drew on top of it).
                bool appLit = false;
                bool preview = !AppLighting && PreviewWanted();
                if ((AppLighting || preview) && !effect && !alert && !away && _device.Settings.ActiveLighting == LightingKind.PerKey)
                {
                    EnsureBase(colors);
                    alert = appLit = true;
                }
                string? dimmed = null;
                // A CPU warning is never dimmed away: it has to be seen.
                bool alarm = cfg.CpuSensorAlert && (_tempWatch.Active || _voltWatch.Active || DateTime.Now < _sensorWarnUntil);
                if (away && !alarm)
                {
                    // Away: only the keyboard's own colors, dimmed (or all dark at 0%).
                    colors.Clear();
                    double glow = Math.Clamp(cfg.LockedLevel, 0, 60) / 100.0;
                    if (glow > 0) EnsureBase(colors);
                    foreach (var k in _keys) colors[k.Led] = glow > 0 ? colors[k.Led] * glow : new Rgb(0, 0, 0);
                    alert = true;
                    dimmed = glow > 0 ? "Dimmed while you're away" : "Lights off while you're away";
                }
                else if (cfg.NightDim && !alarm && SystemSignals.InHours(DateTime.Now, cfg.NightStart, cfg.NightEnd))
                {
                    double night = Math.Clamp(cfg.NightLevel, 5, 80) / 100.0;
                    // Without an effect or alert the keyboard's own colors are dimmed, once they're known: otherwise
                    // nothing is sent for a moment so they can be read (right after a profile switch).
                    if (!effect && !alert && BaseKnown)
                    {
                        EnsureBase(colors);
                        alert = true;
                        dimmed = "Dimmed for the night";
                    }
                    if (effect || alert)
                        foreach (var k in _keys)
                            if (colors.TryGetValue(k.Led, out var c)) colors[k.Led] = c * night;
                }

                // Just after an alert or effect: the keyboard's own colors, see Handover. Without a reading or saved
                // per-key colors there's nothing to match, so the keyboard switches back by itself.
                bool handover = !effect && !alert && DateTime.Now < handoverUntil
                                && (OwnColorsValid || _device.Settings.ActiveLighting == LightingKind.PerKey);
                if (handover) EnsureBase(colors, onKeyboard: true);

                if (!effect && !alert && !handover)
                {
                    status = waitingForMusic ? "Waiting for music. The keyboard shows its own lighting until something plays."
                        : _effectOn ? "Effect is off" : "Stopped. The keyboard shows its own lighting.";
                    Frame?.Invoke(null, status);
                    ReadOwnColorsWhenIdle(cfg);
                }
                else
                {
                    var bytes = colors.ToDictionary(kv => kv.Key, kv => kv.Value.ToBytes());
                    // The effect's brightness slider; alerts alone sit on colors read from the keyboard, which are
                    // already at its own brightness.
                    byte factor = effect ? (byte)Math.Clamp(cfg.Brightness * 255 / 100, 0, 255) : (byte)255;
                    var service = _device.Service;
                    if (!service.IsConnected) status = service.IsWireless ? "Live lighting needs the USB cable (the keyboard is in 2.4G mode)." : "Keyboard not connected by USB.";
                    else if (service.IsBusy) status = "Paused while the keyboard is busy.";
                    else
                    {
                        long s0 = clock.ElapsedMilliseconds;
                        bool sent = service.SendLiveFrame(RealtimeFrame.Encode(bytes.OrderBy(kv => kv.Key), factor), out timing, out var error);
                        sendMs = clock.ElapsedMilliseconds - s0;
                        _lastStreamed = DateTime.Now;
                        status = sent ? effect ? $"Playing: {Describe(cfg)}" : dimmed ?? (wow ? "Showing your WoW keybinds" : appLit ? (preview ? "Showing your per-key colors (not written to the keyboard yet)" : "Showing the app's lighting profile") : alert ? "Showing an alert" : "Back to your own colors")
                            : "The keyboard didn't take the last frame; retrying.";
                        if (effect || alert) handoverUntil = DateTime.Now + Handover;
                        if (error is not null) LiveLog.Write($"send failed: {error}");
                    }
                    Frame?.Invoke(bytes, status);
                }
            }
            catch (Exception ex)
            {
                // Never let a bad frame kill the thread (audio devices come and go).
                status = "Live lighting error: " + ex.Message;
                LiveLog.Write(ex.ToString());
                Frame?.Invoke(null, status);
                Thread.Sleep(500);
            }
            long frameMs = clock.ElapsedMilliseconds - frameStart;
            // A frame normally takes about 30 ms; log anything slow enough to see, and every change of state.
            if (frameMs > 150 || timing.Stalled is not null)
                LiveLog.Write($"slow frame: {frameMs} ms (audio {audioMs}, send {sendMs}: {timing})");
            string state = status.StartsWith("Playing") ? "playing" : status;
            if (state != lastState)
            {
                LiveLog.Write($"state: {status}");
                lastState = state;
            }
            long left = FrameMs - frameMs;
            if (left > 0) Thread.Sleep((int)left);
        }
        audio?.Dispose();
    }

    /// <summary>
    /// The copy flash <paramref name="since"/> seconds after a copy: how much of the copy color C gets (0..1) and the
    /// brightness of the rest of the keyboard. Two blinks (on 180 ms, off 120 ms; frames are 40 ms), then C fades back
    /// and the keyboard brightens again over 0.4 s.
    /// </summary>
    internal static (double Key, double Others) CopyFlash(double since)
    {
        const double Dim = 0.35, Blinks = 0.6, Period = 0.3, On = 0.18;
        if (since < 0 || since >= CopyFlashLength) return (0, 1);
        if (since < Blinks) return (since % Period < On ? 1 : 0, Dim);
        double f = 1 - (since - Blinks) / (CopyFlashLength - Blinks);
        return (f, Dim + (1 - Dim) * (1 - f));
    }

    public static string Describe(LiveSettings s) => s.Effect switch
    {
        LiveEffect.Music => s.Style switch
        {
            MusicStyle.Pulse => "music visualizer (pulse)",
            MusicStyle.Color => "music visualizer (color)",
            MusicStyle.BarsColor => "music visualizer (bars + color)",
            _ => "music visualizer (bars)",
        },
        LiveEffect.RainbowWave => "rainbow wave",
        LiveEffect.Breathing => "breathing",
        LiveEffect.Starlight => "starlight",
        LiveEffect.Ripples => "ripples",
        LiveEffect.CpuLoad => "CPU load",
        LiveEffect.Ambient => "screen glow",
        LiveEffect.TypingGlow => "typing glow",
        LiveEffect.TypingRipple => "typing ripples",
        LiveEffect.TypingSplash => "color splash",
        LiveEffect.TypingSpeed => "typing speed",
        LiveEffect.TypingHeat => "typing heat",
        LiveEffect.WindowsAccent => "Windows accent color",
        _ => "nothing",
    };

    /// <summary>
    /// The keyboard's own colors (read back from it, already at its brightness) and the app's lighting settings at the
    /// time, or null if not read yet. A reading is trusted only while those settings are unchanged.
    /// </summary>
    private Dictionary<int, Rgb>? _ownColors;
    private string? _ownColorsFor;
    private int _ownColorsWrites = -1;

    /// <summary>How long after a settings write before reading the colors back: until then they can still be the old ones.</summary>
    private static readonly TimeSpan AfterWrite = TimeSpan.FromSeconds(5);

    /// <summary>When the last frame was sent. The keyboard keeps showing a streamed frame for a few seconds.</summary>
    private DateTime _lastStreamed = DateTime.MinValue;

    /// <summary>After this long without frames the keyboard surely shows its own lighting again, so it can be read.</summary>
    private static readonly TimeSpan OwnLightingBack = TimeSpan.FromSeconds(8);

    private DateTime _nextOwnCheck = DateTime.MinValue;
    private string _lighting = "";
    private DateTime _lightingSince = DateTime.MinValue;

    /// <summary>The app's lighting settings as one string, refreshed at most once a second.</summary>
    private string Lighting()
    {
        if (DateTime.Now < _nextOwnCheck && _lighting.Length > 0) return _lighting;
        var s = _device.Settings;
        string now = $"{s.ActiveLighting}|{s.Light}|{s.PerKeyBrightness}|" +
                     string.Join(",", s.PerKeyColors.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}:{kv.Value}"));
        if (now != _lighting)
        {
            _lighting = now;
            _lightingSince = DateTime.Now;
        }
        _nextOwnCheck = DateTime.Now.AddSeconds(1);
        return _lighting;
    }

    /// <summary>A reading holds until the lighting settings change or anything is written to the keyboard (a profile switch).</summary>
    private bool OwnColorsValid => _ownColors is not null && _ownColorsWrites == _device.Service.Writes && _ownColorsFor == Lighting();

    /// <summary>Whether the keyboard's own colors are known (read back, or saved per-key colors), not just guessed.</summary>
    private bool BaseKnown => OwnColorsValid || _device.Settings.ActiveLighting == LightingKind.PerKey;

    /// <summary>
    /// Reads the keyboard's own colors while nothing is being shown: never right before an alert, because frames sent
    /// just after a read-back don't show. Only when an alert is on (that is what needs them), when the app's lighting
    /// settings changed since the last reading (and then held still for 3 s), and 8 s after the last frame.
    /// </summary>
    private void ReadOwnColorsWhenIdle(LiveSettings cfg)
    {
        if (!cfg.AnyAlert && _timerEnd is null) return;
        if (OwnColorsValid || DateTime.Now - _lastStreamed < OwnLightingBack || DateTime.Now - _lightingSince < TimeSpan.FromSeconds(3)) return;
        if (DateTime.Now < _nextOwnRead || !_device.Service.IsConnected || _device.Service.IsBusy) return;
        // Odd while a write is running; right after one the keyboard may still show the previous colors.
        int writes = _device.Service.Writes;
        if (writes % 2 == 1 || DateTime.Now - _device.Service.LastWriteAt < AfterWrite) return;
        string forLighting = Lighting();
        var read = _device.Service.ReadLiveColors(out var error);
        if (read is null)
        {
            _nextOwnRead = DateTime.Now.AddSeconds(30);
            LiveLog.Write($"reading the keyboard's own colors failed{(error is null ? "" : ": " + error)}; trying again in 30 s");
            return;
        }
        _ownColors = read.ToDictionary(kv => kv.Key, kv => new Rgb(kv.Value.R / 255.0, kv.Value.G / 255.0, kv.Value.B / 255.0));
        _ownColorsFor = forLighting;
        _ownColorsWrites = writes;
        LiveLog.Write("read the keyboard's own colors");
    }

    private DateTime _nextOwnRead = DateTime.MinValue;

    private static Rgb ColorOr(string? hex, Rgb fallback) =>
        hex is not null && KeyboardSetup.TryParseColor(hex, out _) ? Rgb.Parse(hex) : fallback;

    /// <summary>The language-switch keys' color while typing in <paramref name="culture"/>.</summary>
    internal static string? LanguageColorFor(LiveSettings s, string? culture) =>
        (culture is null ? null : s.LanguageColors?.FirstOrDefault(kv => string.Equals(kv.Key, culture, StringComparison.OrdinalIgnoreCase)).Value) ?? s.LanguageColor;

    /// <summary>
    /// Alerts drawn without an effect start from what the keyboard shows on its own: the colors read from it, or the
    /// saved per-key colors, or a dim base for effects the app can't draw.
    /// </summary>
    /// <param name="onKeyboard">For handing back to the keyboard: its colors as read, as long as nothing was written since,
    /// even if the app's lighting changed meanwhile (an app profile whose colors were held back, see AutoSwitcher).</param>
    /// <summary>
    /// The per-key colors of the lighting profile that has WoW as its app, if automatic switching would turn it on and it
    /// isn't active yet: so the keybinds come in on WoW's colors at once, not on yours until the switcher catches up.
    /// </summary>
    private bool WowProfileBase(Dictionary<int, Rgb> colors)
    {
        var s = _device.Settings;
        if (colors.Count > 0 || !s.AutoSwitchProfiles) return false;
        try
        {
            var p = s.ProfilesOf(ProfileKind.Lighting).FirstOrDefault(p => p.Apps.Any(a => a.StartsWith("wow", StringComparison.OrdinalIgnoreCase)));
            if (p is null || s.IsActive(p)) return false; // active: the settings hold its colors already
            var l = Profile.Part(s.SetupOf(p), ProfileKind.Lighting);
            if (l.Lighting != LightingKind.PerKey || l.PerKeyColors is not { } perKey) return false;
            double level = Math.Clamp(l.PerKeyBrightness ?? LightSettings.MaxLevel, 0, LightSettings.MaxLevel) / (double)LightSettings.MaxLevel;
            foreach (var k in _keys)
                colors[k.Led] = perKey.TryGetValue(k.Led, out var hex) && KeyboardSetup.TryParseColor(hex, out var c)
                    ? new Rgb(c.R / 255.0, c.G / 255.0, c.B / 255.0) * level
                    : new Rgb(0.08, 0.08, 0.1);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false; // the profile list changed under us (UI thread); the next frame tries again
        }
    }

    private DateTime _previewChecked = DateTime.MinValue;
    private bool _preview;

    /// <summary>
    /// Per-key colors in the app that differ from what was written (being painted, a layout loaded, not saved yet):
    /// drawn live so the keyboard shows them right away; Save writes them. Checked a few times a second.
    /// </summary>
    private bool PreviewWanted()
    {
        if (DateTime.Now - _previewChecked < TimeSpan.FromMilliseconds(250)) return _preview;
        _previewChecked = DateTime.Now;
        try
        {
            var s = _device.Settings;
            _preview = s.ActiveLighting == LightingKind.PerKey && s.StateOf(SetupSection.Lighting) == SectionState.NotSent;
        }
        catch (InvalidOperationException)
        {
            // The colors were being replaced on the UI thread; the next check sees them.
        }
        return _preview;
    }

    private void EnsureBase(Dictionary<int, Rgb> colors, bool onKeyboard = false)
    {
        if (colors.Count > 0) return;
        if (OwnColorsValid || onKeyboard && _ownColors is not null && _ownColorsWrites == _device.Service.Writes)
        {
            foreach (var k in _keys) colors[k.Led] = _ownColors!.GetValueOrDefault(k.Led);
            return;
        }
        var s = _device.Settings;
        var perKey = s.ActiveLighting == LightingKind.PerKey ? s.PerKeyColors : null;
        // At the profile's per-key brightness, as the keyboard would show them.
        double level = Math.Clamp(s.PerKeyBrightness, 0, LightSettings.MaxLevel) / (double)LightSettings.MaxLevel;
        foreach (var k in _keys)
            colors[k.Led] = perKey is not null && perKey.TryGetValue(k.Led, out var hex) && KeyboardSetup.TryParseColor(hex, out var c)
                ? new Rgb(c.R / 255.0, c.G / 255.0, c.B / 255.0) * level
                : new Rgb(0.08, 0.08, 0.1);
    }

    private SystemMeters? _meters;
    private readonly LimitWatch _tempWatch = new(), _voltWatch = new();
    private DateTime _sensorNext = DateTime.MinValue, _sensorWarnUntil = DateTime.MinValue;

    /// <summary>Number-pad columns, bottom to top: CPU (1 4 7 Num), GPU (2 5 8 /), RAM (3 6 9 *).</summary>
    internal static readonly byte[][] PadColumns = [[0x59, 0x5C, 0x5F, 0x53], [0x5A, 0x5D, 0x60, 0x54], [0x5B, 0x5E, 0x61, 0x55]];

    /// <summary>
    /// One key of a number-pad meter: key <paramref name="index"/> (0 at the bottom) of 4 lights as the load passes
    /// its quarter, the top lit key partly, in a color from <paramref name="low"/> to <paramref name="high"/> with the load.
    /// </summary>
    internal static Rgb PadMeterKey(Rgb low, Rgb high, double load, int index, int count = 4)
    {
        double level = Math.Clamp(load, 0, 1);
        double fill = Math.Clamp(level * count - index, 0, 1);
        return Rgb.Lerp(low * 0.06, Rgb.Lerp(low, high, level), fill);
    }

    /// <summary>The number pad as CPU, GPU and RAM meters; its other keys go dark and Scroll Lock shows it's on.</summary>
    private void DrawStatsPad(LiveSettings cfg, Dictionary<int, Rgb> colors)
    {
        _meters ??= new SystemMeters();
        _meters.Update();
        var low = ColorOr(cfg.StatsLowColor, new Rgb(0.2, 1, 0.3));
        var high = ColorOr(cfg.StatsHighColor, new Rgb(1, 0.23, 0.19));
        var byCode = _keys.GroupBy(k => k.Code).ToDictionary(g => g.Key, g => g.First());
        foreach (var k in _keys.Where(k => k.Code is >= 0x53 and <= 0x63)) colors[k.Led] = new Rgb(0, 0, 0);
        double[] loads = [_meters.Cpu, _meters.Gpu, _meters.Ram];
        for (int c = 0; c < PadColumns.Length; c++)
            for (int i = 0; i < 4; i++)
                if (byCode.TryGetValue(PadColumns[c][i], out var key)) colors[key.Led] = PadMeterKey(low, high, loads[c], i);
        if (byCode.TryGetValue(0x47, out var scrollLock)) colors[scrollLock.Led] = low;
        // With HWiNFO sharing: CPU temperature on the last column (Enter, +, -), 30 °C empty to the warning limit full.
        HwInfoMonitor.Want();
        if (HwInfoMonitor.Latest?.Temperature is { } temp)
        {
            double level = (temp.Value - 30) / Math.Max(1, cfg.TempLimit - 30);
            byte[] column = [0x58, 0x57, 0x56];
            for (int i = 0; i < column.Length; i++)
                if (byCode.TryGetValue(column[i], out var key)) colors[key.Led] = PadMeterKey(low, high, level, i, column.Length);
        }    }

    /// <summary>F1..F12, left to right.</summary>
    private List<LayoutKey> FRow() => _fRow ??= _keys.Where(k => k.Code is >= 0x3A and <= 0x45).OrderBy(k => k.X).ToList();

    /// <summary>1..0, left to right.</summary>
    private List<LayoutKey> NumberRow() => _numberRow ??= _keys.Where(k => k.Code is >= 0x1E and <= 0x27).OrderBy(k => k.X).ToList();

    private List<LayoutKey>? _fRow, _numberRow;

    /// <summary>Three flashes of F1–F12 in <paramref name="hex"/> (a Steam download finished).</summary>
    private void RowFlash(string hex)
    {
        _rowFlashColor = ColorOr(hex, new Rgb(0.2, 1, 0.3));
        _rowFlashUntil = DateTime.Now.AddSeconds(1.8);
    }

    /// <summary>A progress bar on F1–F12: <paramref name="fill"/> 0..1 lights keys from the left, the last one partly.</summary>
    private void DrawFRowBar(Dictionary<int, Rgb> colors, double fill, Rgb color)
    {
        var row = FRow();
        for (int i = 0; i < row.Count; i++) colors[row[i].Led] = BarKey(color, fill, i, row.Count);
    }

    /// <summary>Key <paramref name="i"/> of <paramref name="count"/> in a bar filled to <paramref name="fill"/>: lit, partly lit, or a dim trace of the color.</summary>
    internal static Rgb BarKey(Rgb color, double fill, int i, int count) =>
        Rgb.Lerp(color * 0.08, color, Math.Clamp(Math.Clamp(fill, 0, 1) * count - i, 0, 1));

    /// <summary>Volume as a bar on the number row 1..0; red when muted.</summary>
    private void DrawVolume(Dictionary<int, Rgb> colors, float level, bool muted)
    {
        var row = NumberRow();
        for (int i = 0; i < row.Count; i++)
        {
            double fill = Math.Clamp(level * row.Count - i, 0, 1);
            colors[row[i].Led] = muted ? new Rgb(0.6, 0, 0) : Rgb.Lerp(new Rgb(0.05, 0.05, 0.05), new Rgb(0.2, 1, 0.4), fill);
        }
    }

    // ------------------------------------------------------------------ effects

    private readonly Random _rng = new();
    private readonly Dictionary<int, double> _stars = new();
    private double _lastStarT;

    private readonly CpuMeter _cpu = new();

    /// <summary>
    /// CPU load as a meter across the keyboard: keys fill from the left, shading from the idle color to the busy
    /// color, the rest stays dim. The width follows the square root of the load, so the usual light load (a few to
    /// twenty percent) is visible and moves: 4% fills a fifth, 25% half, 100% all of it.
    /// </summary>
    internal static Rgb CpuMeterKey(Rgb idle, Rgb busy, double load, double x)
    {
        double level = Math.Sqrt(Math.Clamp(load, 0, 1));
        // A soft edge about a key wide, placed so that idle lights nothing and full load lights the last key fully.
        double edge = Math.Clamp((level * (1 + 1 / 12.0) - x) * 12, 0, 1);
        var lit = Rgb.Lerp(idle, busy, x);
        return Rgb.Lerp(idle * 0.08, lit, edge);
    }

    private void RenderEffect(LiveSettings cfg, double t, Dictionary<int, Rgb> colors, Spectrum? spectrum)
    {
        if (cfg.Effect == LiveEffect.CpuLoad && spectrum is not null) _cpu.Update(); // not for snapshots
        if (RenderInteractive(cfg, colors)) return;
        var c1 = Rgb.Parse(cfg.Color1);
        var c2 = Rgb.Parse(cfg.Color2);
        double speed = Math.Clamp(cfg.Speed, 1, 10) / 5.0;
        foreach (var k in _keys)
        {
            double x = (k.X + k.W / 2.0 - _minX) / Math.Max(1, _maxX - _minX); // 0 left .. 1 right
            double y = (k.Y + k.H / 2.0 - _minY) / Math.Max(1, _maxY - _minY); // 0 top .. 1 bottom
            colors[k.Led] = cfg.Effect switch
            {
                LiveEffect.RainbowWave => Rgb.FromHue((x * 360 - t * 90 * speed) % 360),
                LiveEffect.Breathing => c1 * (0.5 - 0.5 * Math.Cos(t * Math.PI * 0.5 * speed)),
                LiveEffect.Ripples => Ripple(c1, c2, x, y, t, speed),
                LiveEffect.CpuLoad => CpuMeterKey(c1, c2, _cpu.Load, x),
                LiveEffect.WindowsAccent => Accent(),
                LiveEffect.Music when spectrum is not null => cfg.Style switch
                {
                    MusicStyle.Pulse => Pulse(c1, c2, spectrum, x),
                    MusicStyle.Color => Rgb.Lerp(c1, c2, spectrum.Level),
                    MusicStyle.BarsColor => VolumeBar(c1, c2, spectrum, x, y),
                    _ => Bar(c1, c2, spectrum, x, y),
                },
                _ => c2 * 0.15,
            };
        }
        if (cfg.Effect == LiveEffect.Starlight) Starlight(c1, c2, t, speed, colors);
    }

    private static Rgb Ripple(Rgb c1, Rgb c2, double x, double y, double t, double speed)
    {
        // Rings spreading from the middle of the keyboard (the layout is about 3.5 times wider than tall).
        double d = Math.Sqrt(Math.Pow((x - 0.5) * 3.5, 2) + Math.Pow(y - 0.5, 2));
        double wave = 0.5 + 0.5 * Math.Cos((d * 3.2 - t * speed * 1.6) * Math.PI * 2);
        return Rgb.Lerp(c2 * 0.25, c1, Math.Pow(wave, 3));
    }

    private void Starlight(Rgb c1, Rgb c2, double t, double speed, Dictionary<int, Rgb> colors)
    {
        double dt = Math.Clamp(t - _lastStarT, 0, 0.2);
        _lastStarT = t;
        // New stars: about 6 per second at speed 5.
        double expected = dt * 6 * speed;
        while (_rng.NextDouble() < expected)
        {
            _stars[_keys[_rng.Next(_keys.Count)].Led] = 1;
            expected -= 1;
        }
        foreach (var led in _stars.Keys.ToList())
        {
            _stars[led] -= dt * 0.9 * speed;
            if (_stars[led] <= 0) _stars.Remove(led);
        }
        foreach (var k in _keys)
            colors[k.Led] = Rgb.Lerp(c2 * 0.12, c1, _stars.TryGetValue(k.Led, out var v) ? v * v : 0);
    }

    private static Rgb Bar(Rgb c1, Rgb c2, Spectrum s, double x, double y)
    {
        double level = s.Band(x);
        double height = 1 - y; // bottom row is 0
        if (height > level + 0.04) return c2 * 0.05;
        return Rgb.Lerp(c1, c2, height);
    }

    /// <summary>Bars in one color for the whole keyboard, from the quiet color to the loud color with the volume.</summary>
    private static Rgb VolumeBar(Rgb quiet, Rgb loud, Spectrum s, double x, double y)
    {
        var color = Rgb.Lerp(quiet, loud, s.Level);
        double height = 1 - y;
        return height > s.Band(x) + 0.04 ? color * 0.05 : color;
    }

    private static Rgb Pulse(Rgb c1, Rgb c2, Spectrum s, double x)
    {
        double bass = s.Bass, treble = s.Treble;
        return Rgb.Lerp(c2 * 0.08, Rgb.Lerp(c1, c2, Math.Clamp(treble * 1.2, 0, 1)), Math.Clamp(bass, 0, 1)) * (0.85 + 0.15 * Math.Sin(x * Math.PI));
    }

    public void Dispose()
    {
        _running = false;
        _thread.Join(1000);
    }
}

/// <summary>Turns the newest audio samples into 24 log-spaced band levels 0..1 with automatic gain and smooth falloff.</summary>
internal sealed class Spectrum
{
    private const int N = 1024;
    private const int Bands = 24;
    private readonly float[] _samples = new float[N];
    private readonly double[] _re = new double[N], _im = new double[N];
    private readonly double[] _levels = new double[Bands];
    private double _peak = 1e-3;

    public double Bass => (_levels[0] + _levels[1] + _levels[2] + _levels[3]) / 4;
    public double Treble => _levels.Skip(14).Average();

    /// <summary>Level of the band under horizontal position <paramref name="x"/> (0 left .. 1 right).</summary>
    public double Band(double x) => _levels[Math.Clamp((int)(x * Bands), 0, Bands - 1)];

    /// <summary>Below this RMS (about −54 dBFS, after the Windows volume) the sound counts as silence: no bars, and it doesn't count as music playing.</summary>
    public const double SilenceRms = 0.002;

    /// <summary>
    /// The automatic gain never boosts beyond what a tone at about −16 dBFS would need (a Hann-windowed sine of
    /// amplitude A peaks at about 256 × A in its band), shifted by the sensitivity. So only loud music fills the bars,
    /// turning the Windows volume down shrinks them, and near-silence
    /// and background hiss stay dark.
    /// </summary>
    private static double PeakFloor(int sensitivity) => 256 * 0.15 * Math.Pow(2, (5 - Math.Clamp(sensitivity, 1, 10)) / 2.0);

    /// <summary>RMS of the newest samples after the Windows volume (0 when muted).</summary>
    public double Loudness { get; private set; }

    /// <summary>True when the newest samples are louder than <see cref="SilenceRms"/>.</summary>
    public bool Sounding => Loudness >= SilenceRms;

    /// <summary>
    /// How loud it is right now, 0 (quiet) .. 1 (as loud as this song gets), smoothed so colors don't flicker.
    /// On a decibel scale over the top 18 dB, against the loudest recent moment but never against less than
    /// <see cref="LoudFloor"/>, so quiet music stays near 0 and the Windows volume counts.
    /// </summary>
    public double Level { get; private set; }

    private double _loudPeak;

    /// <summary>The loudness that counts as "loud" at the very least: the RMS of a −16 dBFS tone, shifted by the sensitivity like <see cref="PeakFloor"/>.</summary>
    private static double LoudFloor(int sensitivity) => 0.15 / Math.Sqrt(2) * Math.Pow(2, (5 - Math.Clamp(sensitivity, 1, 10)) / 2.0);

    private void UpdateLevel(int sensitivity)
    {
        _loudPeak = Math.Max(Loudness, _loudPeak * 0.998); // forgets a loud moment over about 20 s
        double reference = Math.Max(_loudPeak, LoudFloor(sensitivity));
        double target = Loudness < SilenceRms ? 0 : Math.Clamp(1 + 20 * Math.Log10(Loudness / reference) / 18, 0, 1);
        Level += (target - Level) * (target > Level ? 0.35 : 0.08); // quick to rise, gentle to fall
    }

    public void Silence()
    {
        Loudness = 0;
        UpdateLevel(5);
        for (int b = 0; b < Bands; b++) _levels[b] *= 0.85;
    }

    /// <param name="volume">
    /// The Windows output volume 0..1 (0 when muted). Loopback capture hears the mix before the volume is applied,
    /// so the samples are scaled by it to match what's actually heard.
    /// </param>
    public void Update(LoopbackCapture audio, int sensitivity, double volume)
    {
        audio.Latest(_samples);
        double sumSq = 0;
        for (int i = 0; i < N; i++)
        {
            double s = _samples[i] * volume;
            sumSq += s * s;
            double hann = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (N - 1));
            _re[i] = s * hann;
            _im[i] = 0;
        }
        Loudness = Math.Sqrt(sumSq / N);
        UpdateLevel(sensitivity);
        if (!Sounding)
        {
            for (int b = 0; b < Bands; b++) _levels[b] *= 0.85; // fade out, don't amplify noise
            return;
        }
        Fft(_re, _im);

        double rate = audio.SampleRate, lo = 40, hi = Math.Min(16000, rate / 2);
        var raw = new double[Bands];
        for (int b = 0; b < Bands; b++)
        {
            double f0 = lo * Math.Pow(hi / lo, (double)b / Bands), f1 = lo * Math.Pow(hi / lo, (double)(b + 1) / Bands);
            int i0 = Math.Max(1, (int)(f0 * N / rate)), i1 = Math.Max(i0 + 1, (int)(f1 * N / rate));
            double sum = 0;
            for (int i = i0; i < i1 && i < N / 2; i++) sum += Math.Sqrt(_re[i] * _re[i] + _im[i] * _im[i]);
            // Higher bands get a boost: music has far less energy up there.
            raw[b] = sum / (i1 - i0) * (1 + b * 0.12);
        }

        // Automatic gain: follow the loudest band, decaying slowly so quiet songs still move the bars,
        // but never below the floor, so quiet sounds give small bars instead of full ones.
        double max = raw.Max();
        _peak = Math.Max(max, Math.Max(_peak * 0.995, PeakFloor(sensitivity)));
        double gain = (0.6 + sensitivity * 0.14) / _peak;
        for (int b = 0; b < Bands; b++)
        {
            double v = Math.Clamp(raw[b] * gain, 0, 1);
            _levels[b] = v > _levels[b] ? v : _levels[b] * 0.82 + v * 0.18; // instant rise, smooth fall
        }
    }

    /// <summary>In-place radix-2 FFT.</summary>
    private static void Fft(double[] re, double[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = -2 * Math.PI / len;
            double wr = Math.Cos(ang), wi = Math.Sin(ang);
            for (int i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (int k = 0; k < len / 2; k++)
                {
                    int a = i + k, b = a + len / 2;
                    double xr = re[b] * cr - im[b] * ci, xi = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - xr;
                    im[b] = im[a] - xi;
                    re[a] += xr;
                    im[a] += xi;
                    (cr, ci) = (cr * wr - ci * wi, cr * wi + ci * wr);
                }
            }
        }
    }
}

/// <summary>A color with 0..1 channels.</summary>
internal readonly record struct Rgb(double R, double G, double B)
{
    public static readonly Rgb White = new(1, 1, 1);

    public static Rgb operator *(Rgb c, double k) => new(c.R * k, c.G * k, c.B * k);

    public static Rgb Lerp(Rgb a, Rgb b, double t) => new(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);

    public static Rgb Parse(string hex) =>
        KeyboardSetup.TryParseColor(hex, out var c) ? new Rgb(c.R / 255.0, c.G / 255.0, c.B / 255.0) : White;

    public static Rgb FromHue(double hue)
    {
        hue = (hue % 360 + 360) % 360 / 60;
        double x = 1 - Math.Abs(hue % 2 - 1);
        return (int)hue switch
        {
            0 => new(1, x, 0),
            1 => new(x, 1, 0),
            2 => new(0, 1, x),
            3 => new(0, x, 1),
            4 => new(x, 0, 1),
            _ => new(1, 0, x),
        };
    }

    public (byte R, byte G, byte B) ToBytes() =>
        ((byte)Math.Round(Math.Clamp(R, 0, 1) * 255), (byte)Math.Round(Math.Clamp(G, 0, 1) * 255), (byte)Math.Round(Math.Clamp(B, 0, 1) * 255));
}
