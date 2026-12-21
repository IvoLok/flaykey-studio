namespace KeyboardStudio.Services.Live;

/// <summary>
/// Flares (Live lighting page) that a software-layer key can turn on and off. Each has a stable id (kept in the layer
/// settings), a name for the popup and the Layers page, and how to read and flip it in <see cref="LiveSettings"/>.
/// </summary>
public static class FlareToggles
{
    public sealed record Flare(string Id, string Name, Func<LiveSettings, bool> Get, Func<LiveSettings, bool, LiveSettings> Set);

    public static readonly IReadOnlyList<Flare> All =
    [
        new("cpu", "CPU alert", s => s.CpuSensorAlert, (s, on) => s with { CpuSensorAlert = on }),
        new("night", "Night dimming", s => s.NightDim, (s, on) => s with { NightDim = on }),
        new("away", "Away dimming", s => s.LockedGlow, (s, on) => s with { LockedGlow = on }),
        new("pulse", "Notification pulse", s => s.AttentionAlert, (s, on) => s with { AttentionAlert = on }),
        new("discordvoice", "Discord voice meter", s => s.DiscordVoice, (s, on) => s with { DiscordVoice = on }),
        new("discordsound", "Discord sound alert", s => s.DiscordSoundAlert, (s, on) => s with { DiscordSoundAlert = on }),
        new("wow", "WoW keybinds", s => s.WowKeybinds, (s, on) => s with { WowKeybinds = on }),
        new("shortcuts", "Shortcut helper", s => s.ShortcutHelper, (s, on) => s with { ShortcutHelper = on }),
        new("mic", "Mic mute alert", s => s.MicMuteAlert, (s, on) => s with { MicMuteAlert = on }),
        new("volume", "Volume flash", s => s.VolumeAlert, (s, on) => s with { VolumeAlert = on }),
        new("caps", "Caps Lock alert", s => s.CapsLockAlert, (s, on) => s with { CapsLockAlert = on }),
        new("steam", "Steam download bar", s => s.SteamDownloadBar, (s, on) => s with { SteamDownloadBar = on }),
        new("effecthotkeys", "Effect cycling hotkeys", s => s.EffectHotkeys, (s, on) => s with { EffectHotkeys = on }),
    ];

    public static Flare? Find(string? id) => All.FirstOrDefault(f => f.Id == id);

    /// <summary>Raised (on the UI thread) after a key turned a flare on or off, so an open Live page can show it.</summary>
    public static event Action? Changed;

    /// <summary>Flips a flare for the active keyboard, saves it and tells the live engine. Returns the popup text.</summary>
    public static string? Toggle(string id)
    {
        if (Find(id) is not { } flare) return null;
        var device = App.ActiveDevice;
        var now = flare.Set(device.Settings.Live, !flare.Get(device.Settings.Live));
        device.Settings.Live = now;
        device.Settings.Save();
        if (device.Live is { } live) live.Settings = now;
        EffectHotkeys.Update();
        Changed?.Invoke();
        return $"{flare.Name}: {(flare.Get(now) ? "on" : "off")}";
    }
}
