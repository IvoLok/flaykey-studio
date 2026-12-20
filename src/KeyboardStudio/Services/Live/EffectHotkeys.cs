using System.Runtime.InteropServices;

namespace KeyboardStudio.Services.Live;

/// <summary>
/// Ctrl+Alt+→ and Ctrl+Alt+← switch the live effect without opening the app: through the chosen effects, then off.
/// (Fn combinations can't be used: the keyboard handles Fn itself and never tells Windows.) The keys are registered
/// with Windows only while a keyboard has this turned on.
/// </summary>
public static class EffectHotkeys
{
    private const int NextId = 0x4B47, PreviousId = 0x4B48;
    private const int MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_NOREPEAT = 0x4000, VK_LEFT = 0x25, VK_RIGHT = 0x27;
    private static bool _registered;

    /// <summary>Whether Windows gave us the keys (false when another app has them).</summary>
    public static bool Working { get; private set; }

    /// <summary>Registers or releases the keys to match the settings; call after they change.</summary>
    public static void Update()
    {
        bool wanted = App.Devices.Any(d => d.Live is not null && d.Settings.Live.EffectHotkeys);
        var window = AttentionWatcher.Handle;
        if (wanted && !_registered && window != IntPtr.Zero)
        {
            bool next = RegisterHotKey(window, NextId, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_RIGHT);
            bool previous = RegisterHotKey(window, PreviousId, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_LEFT);
            _registered = true;
            Working = next && previous;
            if (!Working) LiveLog.Write("effect hotkeys: Ctrl+Alt+arrow is taken by another app");
        }
        else if (!wanted && _registered) Unregister();
    }

    public static void Unregister()
    {
        if (!_registered) return;
        var window = AttentionWatcher.Handle;
        UnregisterHotKey(window, NextId);
        UnregisterHotKey(window, PreviousId);
        _registered = false;
        Working = false;
    }

    /// <summary>A hotkey came in (UI thread).</summary>
    internal static void Pressed(int id)
    {
        if (id is not (NextId or PreviousId)) return;
        foreach (var d in App.Devices)
        {
            if (d.Live is not { } live || !d.Settings.Live.EffectHotkeys) continue;
            var s = d.Settings.Live;
            var (effect, on) = Step(s.HotkeyEffects, s.Effect, live.EffectOn, id == NextId ? 1 : -1);
            if (on && effect != s.Effect)
            {
                s = s with { Effect = effect };
                d.Settings.Live = s;
                d.Settings.Save();
                live.Settings = s;
            }
            live.EffectOn = on;
            LiveLog.Write($"hotkey: {(on ? LiveEngine.Describe(s) : "effect off")}");
        }
        TypingWatcher.Check();
    }

    /// <summary>Every effect in the order the page lists them (used when none are picked).</summary>
    public static readonly LiveEffect[] All =
    [
        LiveEffect.RainbowWave, LiveEffect.Breathing, LiveEffect.Starlight, LiveEffect.Ripples,
        LiveEffect.Music, LiveEffect.Ambient, LiveEffect.CpuLoad, LiveEffect.WindowsAccent,
        LiveEffect.TypingGlow, LiveEffect.TypingRipple, LiveEffect.TypingSplash, LiveEffect.TypingSpeed, LiveEffect.TypingHeat,
    ];

    /// <summary>
    /// The next (<paramref name="direction"/> 1) or previous (-1) stop after the current one, going round the chosen
    /// effects (in their order) and "off": returns the effect and whether it plays. Pure, for the tests.
    /// </summary>
    internal static (LiveEffect Effect, bool On) Step(IReadOnlyList<LiveEffect>? chosen, LiveEffect current, bool on, int direction)
    {
        // The chosen effects in the order picked (all of them, in page order, when none are).
        var list = chosen is { Count: > 0 } ? chosen.Distinct().Where(All.Contains).ToList() : [.. All];
        if (list.Count == 0) list = [.. All];
        // Stops: the effects, then off (index list.Count).
        int at = on && list.IndexOf(current) is var i and >= 0 ? i : on ? -1 : list.Count;
        int stops = list.Count + 1;
        int next = at < 0 ? (direction > 0 ? 0 : list.Count - 1) : ((at + direction) % stops + stops) % stops;
        return next == list.Count ? (current, false) : (list[next], true);
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hwnd, int id, int modifiers, int vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}
