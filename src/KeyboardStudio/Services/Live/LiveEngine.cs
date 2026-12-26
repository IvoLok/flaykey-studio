using System.Diagnostics;
using Sonix.Keyboard;
using Sonix.Keyboard.Layout;

namespace KeyboardStudio.Services.Live;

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
        _effectOn = device.Settings.LivePlaysOnStart();
        device.Settings.LivePlaying = _effectOn;
        // A lighting profile with its own live effect was loaded: play it (or stop) as that profile keeps it.
        DeviceSettings.LiveLookLoaded += s =>
        {
            if (s != _device.Settings) return;
            _cfg = s.Live;
            _effectOn = s.LivePlaying;
        };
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
        set
        {
            bool changed = _effectOn != value;
            _effectOn = value;
            _device.Settings.LivePlaying = value;
            if (changed) _device.Settings.Save(); // the next start goes on from here, also after a crash or a shutdown
        }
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
    /// An app's volume was changed by a key or the knob: the number row shows it for a moment. <paramref name="turn"/>:
    /// +1 louder, -1 quieter, 0 muted or unmuted; reaching (or pushing past) the end of the scale flashes.
    /// </summary>
    public void ShowAppVolume(string app, float level, bool muted, int turn)
    {
        int end = muted ? 0 : turn > 0 && level >= 0.995 ? 1 : turn < 0 && level <= 0.005 ? -1 : 0;
        _appVolume = new AppVolumeShown(app, level, muted, end, DateTime.Now);
    }

    private sealed record AppVolumeShown(string App, float Level, bool Muted, int End, DateTime At);
    private volatile AppVolumeShown? _appVolume;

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

    /// <summary>Adds minutes to the running timer or takes some off, down to one minute left. Returns the time left.</summary>
    public TimeSpan? ChangeTimer(TimeSpan by)
    {
        if (_timerEnd is not { } end) return null;
        var left = end - DateTime.Now;
        var shortest = TimeSpan.FromMinutes(1);
        if (left + by < shortest) by = left > shortest ? shortest - left : TimeSpan.Zero;
        _timerLength += by; // the time already gone stays the same on F1–F12
        _timerEnd = end + by;
        return left + by;
    }

    /// <summary>Whether the F1–F12 timer is running.</summary>
    public bool TimerRunning => _timerEnd is not null;

    /// <summary>Brightness set by a key, 0 (lights off) .. 1 (as normal): everything the app shows is dimmed by it.</summary>
    public double KeyBrightness
    {
        get => _keyBrightness;
        set => _keyBrightness = (float)Math.Clamp(value, 0, 1);
    }

    private volatile float _keyBrightness = 1;

    /// <summary>Lights off until Windows is unlocked again (the "lock the PC" key).</summary>
    public bool DarkUntilUnlock { get; set; }
    private bool _sawLock;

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
    private static readonly Rgb LayerPurple = new(0.6, 0.2, 1);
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
            return RemappedOn(_device.Settings);
        }
        catch (InvalidOperationException)
        {
            return [];
        }
    }

    /// <summary>The keys remapped on the keyboard, not changes that weren't sent yet (the app's own remaps if it isn't known what the keyboard holds).</summary>
    internal static int[] RemappedOn(DeviceSettings s) =>
        (s.OnKeyboard.KeyMapTop ?? s.KeyMapTop).Where(kv => !kv.Value.IsDefault).Select(kv => kv.Key).ToArray();

    /// <summary>
    /// The software layer that is on now and the keys with a job on it, or null on the normal layer. The UI thread may be
    /// editing the layer: after a failed copy the keys of the last frame are used once more.
    /// </summary>
    private (int Layer, int[] Keys)? LayerNow()
    {
        int layer = Layers.SoftLayers.Running ? Layers.SoftLayers.ActiveLayer : 0;
        try
        {
            return _layerNow = KeysOnLayer(Layers.SoftLayers.Settings, layer) is { } keys ? (layer, keys) : null;
        }
        catch (InvalidOperationException)
        {
            return _layerNow is { } last && last.Layer == layer ? last : (layer, []);
        }
    }

    private (int Layer, int[] Keys)? _layerNow;

    /// <summary>What a key shows while <paramref name="layer"/> is on: its layer's color, dimmed for keys without a job.</summary>
    internal static Rgb LayerKeyColor(LiveSettings cfg, int layer, bool hasJob)
    {
        var (keys, others) = cfg.LayerColorsFor(layer);
        return hasJob ? ColorOr(keys, LayerPurple) : ColorOr(others, LayerPurple) * (Math.Clamp(cfg.LayerDim, 0, 100) / 100.0);
    }

    /// <summary>Key codes with a job on <paramref name="layer"/>; null for the normal layer.</summary>
    internal static int[]? KeysOnLayer(Layers.LayerSettings s, int layer) =>
        layer <= 0 || layer >= s.Layers.Count ? null : s.Layers[layer].Keys.Where(kv => !kv.Value.HasNoJob).Select(kv => kv.Key).ToArray();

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
            MusicStyle.Wave => "music visualizer (wave)",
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


    public void Dispose()
    {
        _running = false;
        _thread.Join(1000);
    }
}
