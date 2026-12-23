using Sonix.Keyboard;

namespace KeyboardStudio.Services.Layers;

/// <summary>How the software layers are switched.</summary>
public enum LayerSwitch
{
    /// <summary>Older settings: a stay-on key. <see cref="LayerSettings.Normalize"/> turns it into a hold key.</summary>
    LayerKey,
    /// <summary>Fn + 1…5: the keyboard's Fn layer sends F13…F17, which the app turns into layers.</summary>
    FnNumbers,
    /// <summary>Older settings: both of these.</summary>
    Both,
    /// <summary>Only keys set to switch layers (held or tapped) do.</summary>
    None,
}

/// <summary>
/// What one key does on one layer. <see cref="Tap"/> is what a press does (null: the key itself);
/// <see cref="TapLayer"/> instead switches to that layer (0 = normal). With <see cref="Hold"/> or <see cref="HoldLayer"/>
/// the key becomes a tap/hold key: a short press does the tap part, holding it does the hold part.
/// </summary>
public sealed record SoftKey
{
    public KeyAction? Tap { get; init; }
    public int? TapLayer { get; init; }
    /// <summary>
    /// Turns flares on or off instead of typing: ids from <see cref="Live.FlareToggles"/>, comma-separated when one key
    /// toggles several (older settings hold a single id, which reads the same).
    /// </summary>
    public string? TapFlare { get; init; }

    /// <summary>The flare ids in <see cref="TapFlare"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<string> FlareIds => TapFlare?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];

    /// <summary>This key with <paramref name="id"/> added to or removed from its flares (no flares left: no flare job).</summary>
    public SoftKey WithFlare(string id, bool on)
    {
        var ids = FlareIds.Where(f => f != id).ToList();
        if (on) ids.Add(id);
        return this with { TapFlare = ids.Count == 0 ? null : string.Join(",", ids) };
    }
    /// <summary>
    /// Does something in Windows or the app instead of typing: an id from <see cref="AppActions"/>, with its setting
    /// after a colon ("volup:discord", "open:C:\Games\wow.exe"). Push-to-talk acts on press and on release.
    /// </summary>
    public string? TapAction { get; init; }
    public KeyAction? Hold { get; init; }
    public int? HoldLayer { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsTapHold => Hold is not null || HoldLayer is not null;

    /// <summary>No job at all: the key types as usual (such keys are not stored).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasNoJob => !IsTapHold && Tap is null && TapLayer is null && TapFlare is null && TapAction is null;
}

public sealed class SoftLayer
{
    public string Name { get; set; } = "";
    /// <summary>Bindings by HID usage of the physical key (see <see cref="KeyTester.CodeFromHook"/>).</summary>
    public Dictionary<int, SoftKey> Keys { get; set; } = new();
    /// <summary>What the volume knob does while this layer is on (see <see cref="Layers.Knob"/>); null: the volume, as usual.</summary>
    public string? Knob { get; set; }
}

/// <summary>Software layers: app-wide, stored in settings.json. Layer 0 is the normal layer, 1…<see cref="Count"/> the extra ones.</summary>
public sealed class LayerSettings
{
    public const int Count = 5;

    public bool Enabled { get; set; }
    public LayerSwitch Switch { get; set; } = LayerSwitch.None;
    /// <summary>Older settings: HID usage of the stay-on key.</summary>
    public int LayerKey { get; set; } = 0x65;
    /// <summary>Older settings: the layer that was on while the stay-on key was held.</summary>
    public int HoldLayer { get; set; } = 1;
    /// <summary>How long a tap/hold key must be held before it counts as held.</summary>
    public int HoldMs { get; set; } = 200;
    /// <summary>Turn layers off while an anti-cheat runs (they send key presses, which some anti-cheats dislike).</summary>
    public bool PauseForAntiCheat { get; set; } = true;
    /// <summary>A small popup near the bottom of the screen when the layer changes.</summary>
    public bool ShowPopup { get; set; } = true;
    /// <summary>The tutorial at the top of the Layers page is folded away.</summary>
    public bool TutorialHidden { get; set; }
    public List<SoftLayer> Layers { get; set; } = Defaults();

    public static readonly (string Name, int Code)[] LayerKeys =
    [
        ("Caps Lock", 0x39), ("Right Alt", 0xE6), ("Menu (APP)", 0x65), ("Right Ctrl", 0xE4),
    ];

    /// <summary>Keys hit all the time while typing: not offered for holding a layer (letters, 1–0, Enter, Backspace, Space, comma, period).</summary>
    public static bool IsTypingKey(int code) => code is >= 0x04 and <= 0x28 or 0x2A or 0x2C or 0x36 or 0x37;

    /// <summary>Keys that type something (also ~, Tab, other signs and the number pad), so fast typing can overlap with them.</summary>
    public static bool IsTyped(int code) => code is >= 0x04 and <= 0x38 and not 0x29 or >= 0x54 and <= 0x64;

    public static List<SoftLayer> Defaults() =>
        Enumerable.Range(0, Count + 1).Select(i => new SoftLayer { Name = i == 0 ? "Normal" : $"Layer {i}" }).ToList();

    /// <summary>Always <see cref="Count"/> + 1 layers, whatever the file held.</summary>
    public void Normalize()
    {
        Layers ??= Defaults();
        while (Layers.Count < Count + 1) Layers.Add(new SoftLayer { Name = $"Layer {Layers.Count}" });
        if (Layers.Count > Count + 1) Layers.RemoveRange(Count + 1, Layers.Count - Count - 1);
        foreach (var l in Layers) l.Keys ??= new();
        if (Layers[0].Name.Length == 0) Layers[0].Name = "Normal";
        HoldLayer = Math.Clamp(HoldLayer, 1, Count);
        HoldMs = Math.Clamp(HoldMs, 100, 1000);
        if (Switch is LayerSwitch.LayerKey or LayerSwitch.Both)
        {
            // The stay-on key is gone: it becomes a plain hold key for the layer it gave while held (if layers were in use).
            if (LayerKey is >= 0x04 and <= 0xE7 && (Enabled || Layers.Any(l => l.Keys.Count > 0)))
                Layers[0].Keys[LayerKey] = new SoftKey { HoldLayer = HoldLayer };
            Switch = Switch == LayerSwitch.Both ? LayerSwitch.FnNumbers : LayerSwitch.None;
        }
    }

    public string LayerName(int layer) =>
        layer <= 0 ? "Normal" : layer < Layers.Count && Layers[layer].Name.Trim().Length > 0 ? Layers[layer].Name.Trim() : $"Layer {layer}";

    public bool UsesFn => Switch is LayerSwitch.FnNumbers or LayerSwitch.Both;

    public static string KeyName(int code) => LayerKeys.FirstOrDefault(k => k.Code == code).Name ?? HidKeys.NameOf((byte)code);

    public LayerSettings Clone() =>
        System.Text.Json.JsonSerializer.Deserialize<LayerSettings>(System.Text.Json.JsonSerializer.Serialize(this))!;
}
