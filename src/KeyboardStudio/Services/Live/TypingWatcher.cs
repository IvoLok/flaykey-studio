using System.Windows.Threading;

namespace KeyboardStudio.Services.Live;

/// <summary>
/// Feeds key presses to the typing effects. The keyboard hook is installed only while one of them plays and removed
/// right after; it passes every key on to Windows untouched and reports only which key went down (never text, never
/// stored). Lives on the UI thread, which the hook needs.
/// </summary>
public static class TypingWatcher
{
    private static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private static readonly HashSet<int> Held = new();
    private static KeyboardHook? _hook;

    public static void Start()
    {
        Timer.Tick += (_, _) => Check();
        Timer.Start();
    }

    /// <summary>Installs or removes the hook to match whether a typing effect plays; also called when settings change.</summary>
    public static void Check()
    {
        bool wanted = App.Devices.Any(d => d.Live?.WantsTyping == true);
        if (wanted && _hook is null)
        {
            try
            {
                _hook = new KeyboardHook();
                _hook.Key += OnKey;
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
        foreach (var d in App.Devices)
            if (d.Live is { WantsTyping: true } live) live.KeyPressed(code);
    }
}
