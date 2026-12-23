using Sonix.Keyboard;

namespace KeyboardStudio.Services.Layers;

/// <summary>
/// What the volume knob does on a layer instead of the volume. Each job uses all three moves: turn left, turn right and
/// press. The knob sends the standard volume down / up / mute keys, which the layer hook catches while a layer with a
/// knob job is on (layers without one leave the volume alone).
/// </summary>
public sealed record KnobJob(string Id, string Name, string Moves, bool NeedsApp = false);

public static class Knob
{
    /// <summary>Virtual keys the knob sends: turn left, turn right, press.</summary>
    public const int VolumeDown = 0xAE, VolumeUp = 0xAF, VolumeMute = 0xAD;

    public static readonly IReadOnlyList<KnobJob> Jobs =
    [
        new("app", "An app's volume", "Turn: quieter / louder. Press: mute it on/off.", NeedsApp: true),
        new("front", "Volume of the app in front", "Turn: quieter / louder. Press: mute it on/off. If that app has no sound, it's the Windows volume."),
        new("brightness", "Key brightness", "Turn: dimmer / brighter. Press: lights off/on. (What the app draws, USB cable.)"),
        new("effects", "Live effects", "Turn: previous / next effect. Press: start/stop."),
        new("profiles", "Lighting profiles", "Turn: previous / next profile."),
        new("media", "Previous / next track", "Turn: previous / next track. Press: play/pause."),
        new("seek", "Rewind / fast-forward", "Turn: 5 seconds back / forward. Press: play/pause. Works in players that let Windows do this."),
        new("timer", "Timer", "Turn: minutes down / up (turn fast for steps of 5), also while it runs. Press: start/stop. F1–F12 count down."),
        new("scroll", "Scroll", "Turn: scroll up / down. Press: middle click."),
        new("zoom", "Zoom", "Turn: zoom out / in (Ctrl − / Ctrl +). Press: back to 100% (Ctrl 0)."),
        new("undo", "Undo / redo", "Turn: undo / redo (Ctrl Z / Ctrl Y)."),
    ];

    public static KnobJob? Find(string? spec) => spec is null ? null : Jobs.FirstOrDefault(j => j.Id == AppActions.Parse(spec).Id);

    /// <summary>
    /// What one move of the knob does for <paramref name="spec"/> ("app:discord", "zoom"…): -1 turn left, +1 turn right,
    /// 0 press. Empty when the job has nothing for that move (the move is still kept from Windows).
    /// </summary>
    public static IReadOnlyList<LayerOutput> Move(string spec, int move)
    {
        var (id, setting) = AppActions.Parse(spec);
        string? action = id switch
        {
            "app" when setting is { Length: > 0 } => move < 0 ? $"knobdown:{setting}" : move > 0 ? $"knobup:{setting}" : $"muteapp:{setting}",
            "front" => move < 0 ? $"knobdown:{AppActions.Front}" : move > 0 ? $"knobup:{AppActions.Front}" : "knobmute",
            "seek" when move != 0 => move < 0 ? "rewind" : "forward",
            "timer" => move < 0 ? "timeless" : move > 0 ? "timemore" : "knobtimer",
            "brightness" => move < 0 ? "dimmer" : move > 0 ? "brighter" : "lights",
            "effects" => move < 0 ? "preveffect" : move > 0 ? "nexteffect" : "effect",
            "profiles" => move < 0 ? "prevprofile" : move > 0 ? "nextprofile" : null,
            _ => null,
        };
        if (action is not null) return [new AppActionKey(action, true), new AppActionKey(action, false)];
        KeyAction? key = id switch
        {
            "seek" => Media(0xCD),
            "media" => Media(move < 0 ? (ushort)0xB6 : move > 0 ? (ushort)0xB5 : (ushort)0xCD),
            "scroll" => new KeyAction { Kind = KeyActionKind.Mouse, Mouse = move < 0 ? MouseFunction.WheelUp : move > 0 ? MouseFunction.WheelDown : MouseFunction.MiddleClick },
            "zoom" => CtrlKey(move < 0 ? (byte)0x2D : move > 0 ? (byte)0x2E : (byte)0x27), // - = 0
            "undo" when move != 0 => CtrlKey(move < 0 ? (byte)0x1D : (byte)0x1C),             // Z Y
            _ => null,
        };
        return key is null ? [] : [new ActionKey(key, true), new ActionKey(key, false)];
    }

    private static KeyAction Media(ushort usage) => new() { Kind = KeyActionKind.Media, Usage = usage };
    private static KeyAction CtrlKey(byte code) => new() { Kind = KeyActionKind.Key, Modifiers = KeyModifiers.Ctrl, Code = code };

    /// <summary>-1, +1 or 0 for the knob's keys; null for any other key.</summary>
    public static int? MoveOf(int vk) => vk switch { VolumeDown => -1, VolumeUp => 1, VolumeMute => 0, _ => null };
}
