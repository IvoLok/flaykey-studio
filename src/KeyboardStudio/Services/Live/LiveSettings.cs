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

/// <summary>Whose voice the Discord meter shows.</summary>
public enum VoiceSource
{
    /// <summary>The others in the call (what Discord plays).</summary>
    Others,
    /// <summary>Your own: the microphone's level only, never the sound.</summary>
    Mine,
    Both,
}

/// <summary>How the Discord voice meter moves.</summary>
public enum VoiceStyle
{
    /// <summary>Loudness scrolling right to left across the columns.</summary>
    Scroll,
    /// <summary>Equalizer bars: low voices on the left column, high on the right.</summary>
    Pitch,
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
    /// <summary>Loudness scrolling across the keyboard: the right column is now, each column to its left a moment older.</summary>
    Wave,
}

/// <summary>
/// One app's volume colors; a flash color it doesn't set (null) is the one for every volume. <paramref name="Name"/> is
/// what the row shows when it isn't the program's name (an installed game).
/// </summary>
public sealed record AppVolumeColors(string Level, string? Max = null, string? Min = null, string? Name = null);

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
    /// <summary>Start the effect when FlayKey Studio starts (it then runs from the tray).</summary>
    public bool StartWithApp { get; init; }
    public bool MicMuteAlert { get; init; }
    public bool VolumeAlert { get; init; }
    /// <summary>The number row's color for the Windows volume, and for an app's volume.</summary>
    public string VolumeColor { get; init; } = "#33FF66";
    public string VolumeAppColor { get; init; } = "#2659FF";
    /// <summary>The flashes when it is turned all the way up or down.</summary>
    public string VolumeMaxColor { get; init; } = "#FFFFFF";
    public string VolumeMinColor { get; init; } = "#FF0000";
    /// <summary>
    /// App (program name, as <see cref="AutoSwitcher.NormalizeApp"/> gives it) → its own volume colors. A game that comes
    /// with several programs has them all in one key, separated by "|" (no file name can hold that).
    /// </summary>
    public Dictionary<string, AppVolumeColors> VolumeApps { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The programs in a <see cref="VolumeApps"/> key.</summary>
    public static string[] ProgramsOf(string key) => key.Split('|', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The volume colors for <paramref name="app"/>, or for the Windows volume (null).</summary>
    public (string Level, string Max, string Min) VolumeColorsFor(string? app)
    {
        if (app is null) return (VolumeColor, VolumeMaxColor, VolumeMinColor);
        // An app's own row wins over a game that lists the same program.
        var own = VolumeApps?.Where(kv => ProgramsOf(kv.Key).Contains(app, StringComparer.OrdinalIgnoreCase)).OrderBy(kv => kv.Key.Contains('|')).FirstOrDefault().Value;
        return (own?.Level ?? VolumeAppColor, own?.Max ?? VolumeMaxColor, own?.Min ?? VolumeMinColor);
    }
    /// <summary>While Caps Lock is on, the letter keys and Caps Lock light up amber.</summary>
    public bool CapsLockAlert { get; init; }
    public string CapsLockColor { get; init; } = "#FF9E00";
    /// <summary>Keys with a remap on the normal layer glow in <see cref="RemapColor"/>.</summary>
    public bool RemapHighlight { get; init; }
    public string RemapColor { get; init; } = "#00D9FF";
    /// <summary>While a software layer is on, the whole keyboard shows its colors: the keys with a job on it bright, the others dimmer.</summary>
    public bool LayerHighlight { get; init; }
    /// <summary>For layers without colors of their own in <see cref="LayerLooks"/>.</summary>
    public string LayerColor { get; init; } = "#9933FF";
    /// <summary>Layer 1, 2, … in order.</summary>
    public List<LayerLook> LayerLooks { get; init; } = [];
    /// <summary>How bright the keys without a job are on a layer, 0–100%.</summary>
    public int LayerDim { get; init; } = 20;

    /// <summary>The colors of a layer: its keys with a job, and all the others (the same color until another is picked).</summary>
    public (string Keys, string Others) LayerColorsFor(int layer)
    {
        var look = LayerLooks is { } l && layer >= 1 && layer <= l.Count ? l[layer - 1] : null;
        string keys = look?.Keys ?? LayerColor;
        return (keys, look?.Others ?? keys);
    }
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
    public VoiceStyle DiscordVoiceStyle { get; init; } = VoiceStyle.Scroll;
    public VoiceSource DiscordVoiceSource { get; init; } = VoiceSource.Others;
    public VoiceColors DiscordVoiceColors { get; init; } = VoiceColors.App;
    /// <summary>The color with <see cref="VoiceColors.One"/>, the bottom color with <see cref="VoiceColors.Two"/>.</summary>
    public string DiscordVoiceColor { get; init; } = "#5865F2";
    /// <summary>The top color with <see cref="VoiceColors.Two"/>.</summary>
    public string DiscordVoiceColor2 { get; init; } = "#FF33B3";
    /// <summary>Your own voice's color (Me and Both), Discord's talking green unless changed.</summary>
    public string DiscordVoiceMyColor { get; init; } = "#23A55A";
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
    public bool AnyAlert => MicMuteAlert || VolumeAlert || CapsLockAlert || RemapHighlight || LayerHighlight || AttentionAlert || ShortcutHelper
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
/// The live effect a lighting profile keeps: which effect, whether it plays, and how it looks. Flares are not part of it
/// (they stay the same in every profile). Drawn by the app only, so switching to another look never writes the keyboard.
/// </summary>
public sealed record LiveLook
{
    public bool On { get; init; }
    public LiveEffect Effect { get; init; } = LiveEffect.Music;
    public MusicStyle Style { get; init; } = MusicStyle.Bars;
    public int Speed { get; init; } = 5;
    public int Brightness { get; init; } = 100;
    public int Sensitivity { get; init; } = 5;
    public bool OnlyWhenPlaying { get; init; } = true;
    public string Color1 { get; init; } = "#00E5FF";
    public string Color2 { get; init; } = "#B48CFF";

    public static LiveLook From(LiveSettings s, bool on) => new()
    {
        On = on, Effect = s.Effect, Style = s.Style, Speed = s.Speed, Brightness = s.Brightness, Sensitivity = s.Sensitivity,
        OnlyWhenPlaying = s.OnlyWhenPlaying, Color1 = s.Color1, Color2 = s.Color2,
    };

    /// <summary>The settings with this look's effect (everything else, flares included, as it was).</summary>
    public LiveSettings ApplyTo(LiveSettings s) => s with
    {
        Effect = Effect, Style = Style, Speed = Speed, Brightness = Brightness, Sensitivity = Sensitivity,
        OnlyWhenPlaying = OnlyWhenPlaying, Color1 = Color1, Color2 = Color2,
    };

    /// <summary>Only values the app itself can produce (for setup files).</summary>
    public bool Valid =>
        Enum.IsDefined(Effect) && Enum.IsDefined(Style) && Speed is >= 1 and <= 10 && Brightness is >= 10 and <= 100
        && Sensitivity is >= 1 and <= 10 && KeyboardSetup.TryParseColor(Color1, out _) && KeyboardSetup.TryParseColor(Color2, out _);
}

/// <summary>A layer's colors on the keyboard: its keys with a job, and all the others (null: the same color).</summary>
public sealed record LayerLook(string Keys, string? Others = null);
