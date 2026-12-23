using System.Windows.Threading;

namespace KeyboardStudio.Services.Live;

/// <summary>
/// Feeds key presses to the typing effects and the typing stats, and the volume keys to the volume alert. The keyboard
/// hook is installed only while a typing effect plays, key counting is on or the volume alert is on, and removed right after;
/// it passes every key on to Windows untouched and reports only which key went down (never text). Lives on the UI thread, which the hook needs.
/// </summary>
public static class TypingWatcher
{
    private static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private static readonly HashSet<int> Held = new();
    private static KeyboardHook? _hook;
    private static int _ticks;

    public static void Start()
    {
        Timer.Tick += (_, _) =>
        {
            Check();
            if (++_ticks % 60 == 0) KeyStats.Save();
        };
        Timer.Start();
    }

    /// <summary>Installs or removes the hook to match what needs it; also called when settings change.</summary>
    public static void Check()
    {
        bool wanted = App.Settings.CountKeys || App.Devices.Any(d => d.Live is { } l && (l.WantsTyping || l.WantsVolumeKeys));
        if (wanted && _hook is null)
        {
            try
            {
                _hook = new KeyboardHook();
                _hook.Key += OnKey;
                _hook.VolumeKey += OnVolumeKey;
            }
            catch (InvalidOperationException ex)
            {
                LiveLog.Write("typing effects: " + ex.Message);
            }
        }
        else if (!wanted && _hook is not null)
        {
            _hook.Dispose();
            _hook = null;
            Held.Clear();
        }
    }

    /// <summary>The PC locked, was unlocked or woke up: Windows didn't report the releases of keys held then.</summary>
    public static void LetGo() => Held.Clear();

    private static void OnVolumeKey(bool up)
    {
        if (Layers.SoftLayers.KnobTaken) return; // the knob scrolls, zooms…: the volume isn't being changed
        foreach (var d in App.Devices)
            if (d.Live is { WantsVolumeKeys: true } l) l.VolumeKey(up);
    }

    private static void OnKey(int vk, int scan, bool extended, bool down, uint time)
    {
        if (!down)
        {
            Held.Remove(vk);
            return;
        }
        if (!Held.Add(vk)) return; // Windows repeats key-down while a key is held
        int code = KeyTester.CodeFromHook(vk, scan, extended);
        if (code == 0) return;
        if (App.Settings.CountKeys) KeyStats.Add(code, DateTime.Now);
        foreach (var d in App.Devices)
            if (d.Live is { WantsTyping: true } live) live.KeyPressed(code);
    }
}
