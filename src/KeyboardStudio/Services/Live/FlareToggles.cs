namespace KeyboardStudio.Services.Live;

/// <summary>
/// Flares (Live lighting page) that a software-layer key can turn on and off. Each has a stable id (kept in the layer
/// settings), a name for the popup and the Layers page, and how to read and flip it in <see cref="LiveSettings"/>.
/// </summary>
public static class FlareToggles
{
    /// <param name="Steady">Draws for as long as its condition holds (not a short flash), so it covers a built-in effect meanwhile.</param>
    public sealed record Flare(string Id, string Name, Func<LiveSettings, bool> Get, Func<LiveSettings, bool, LiveSettings> Set, bool Steady = false);

    public static readonly IReadOnlyList<Flare> All =
    [
        new("cpu", "CPU alert", s => s.CpuSensorAlert, (s, on) => s with { CpuSensorAlert = on }),
        new("night", "Night dimming", s => s.NightDim, (s, on) => s with { NightDim = on }, Steady: true),
        new("away", "Away dimming", s => s.LockedGlow, (s, on) => s with { LockedGlow = on }),
        new("pulse", "Notification pulse", s => s.AttentionAlert, (s, on) => s with { AttentionAlert = on }),
        new("discordvoice", "Discord voice meter", s => s.DiscordVoice, (s, on) => s with { DiscordVoice = on }),
        new("discordsound", "Discord sound alert", s => s.DiscordSoundAlert, (s, on) => s with { DiscordSoundAlert = on }),
        new("wow", "WoW keybinds", s => s.WowKeybinds, (s, on) => s with { WowKeybinds = on }, Steady: true),
        new("shortcuts", "Shortcut helper", s => s.ShortcutHelper, (s, on) => s with { ShortcutHelper = on }),
        new("mic", "Mic mute alert", s => s.MicMuteAlert, (s, on) => s with { MicMuteAlert = on }),
        new("volume", "Volume flash", s => s.VolumeAlert, (s, on) => s with { VolumeAlert = on }),
        new("caps", "Caps Lock alert", s => s.CapsLockAlert, (s, on) => s with { CapsLockAlert = on }, Steady: true),
        new("steam", "Steam download bar", s => s.SteamDownloadBar, (s, on) => s with { SteamDownloadBar = on }, Steady: true),
        new("numlock", "Num Lock off", s => s.NumLockAlert, (s, on) => s with { NumLockAlert = on }, Steady: true),
        new("language", "Other language", s => s.LanguageAlert, (s, on) => s with { LanguageAlert = on }, Steady: true),
        new("remap", "Remapped keys", s => s.RemapHighlight, (s, on) => s with { RemapHighlight = on }, Steady: true),
        new("layer", "Layer keys", s => s.LayerHighlight, (s, on) => s with { LayerHighlight = on }, Steady: true),
        new("copy", "Copy flash", s => s.ClipboardAlert, (s, on) => s with { ClipboardAlert = on }),
        new("statspad", "PC stats on the number pad", s => s.StatsPad, (s, on) => s with { StatsPad = on }, Steady: true),
        new("effecthotkeys", "Effect cycling hotkeys", s => s.EffectHotkeys, (s, on) => s with { EffectHotkeys = on }),
    ];

    public static Flare? Find(string? id) => All.FirstOrDefault(f => f.Id == id);

    /// <summary>Raised (on the UI thread) after a key turned a flare on or off, so an open Live page can show it.</summary>
    public static event Action? Changed;

    /// <summary>Tells the pages a live setting changed outside them (a key action), so they show it.</summary>
    public static void NotifyChanged() => Changed?.Invoke();

    /// <summary>Flips a flare for the active keyboard, saves it and tells the live engine. Returns the popup text.</summary>
    public static string? Toggle(string ids)
    {
        // One key may toggle several flares (comma-separated ids): one save, one popup.
        var flares = ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Find).OfType<Flare>().ToList();
        if (flares.Count == 0) return null;
        var now = App.ActiveDevice.Settings.Live;
        foreach (var f in flares) now = f.Set(now, !f.Get(now));
        Apply(now);
        return string.Join(" · ", flares.Select(f => $"{f.Name}: {(f.Get(now) ? "on" : "off")}"));
    }

    /// <summary>"Caps Lock alert + Num Lock off": the flares in a key's comma-separated ids.</summary>
    public static string Names(string? ids) =>
        string.Join(" + ", (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Find).OfType<Flare>().Select(f => f.Name));

    /// <summary>The steady flares that are on: while the app draws them, they cover a built-in effect.</summary>
    public static List<Flare> SteadyOn(LiveSettings s) => All.Where(f => f.Steady && f.Get(s)).ToList();

    /// <summary>Turns flares off for the active keyboard.</summary>
    public static void TurnOff(IEnumerable<Flare> flares)
    {
        var now = App.ActiveDevice.Settings.Live;
        foreach (var f in flares) now = f.Set(now, false);
        Apply(now);
    }

    private static void Apply(LiveSettings now)
    {
        var device = App.ActiveDevice;
        device.Settings.Live = now;
        device.Settings.Save();
        if (device.Live is { } live) live.Settings = now;
        EffectHotkeys.Update();
        Changed?.Invoke();
    }
}
