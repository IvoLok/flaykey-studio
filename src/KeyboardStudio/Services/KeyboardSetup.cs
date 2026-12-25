using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sonix.Keyboard;
using Sonix.Keyboard.Layout;

namespace KeyboardStudio.Services;

/// <summary>The parts of a keyboard's stored configuration the app writes. Each is sent with its own command.</summary>
public enum SetupSection
{
    /// <summary>Backlight effect or per-key colors (whichever was sent last is what the keyboard shows).</summary>
    Lighting,
    /// <summary>Both key layers (normal and Fn).</summary>
    Keys,
    Macros,
    /// <summary>Firmware options: Win/Alt+Tab/Alt+F4 locks, Fn swap, sleep, debounce.</summary>
    Options,
}

/// <summary>Effects and per-key colors share the backlight: whichever was written last wins.</summary>
public enum LightingKind
{
    Effect,
    PerKey,
}

public enum SectionState
{
    /// <summary>What the app shows is what it last wrote to the keyboard.</summary>
    Sent,
    /// <summary>Changed in the app but not written yet.</summary>
    NotSent,
    /// <summary>Macros only: the ones that differ aren't on a key, so there is nothing to send.</summary>
    NotOnAKey,
    /// <summary>Not written by this version yet, so the app can't tell what the keyboard holds.</summary>
    Unknown,
}

/// <summary>
/// A copy of everything the app writes to one keyboard. Used for "what is on the keyboard", backups, profiles and
/// exported files. A null section means "not included / not known".
/// </summary>
public sealed class KeyboardSetup
{
    public static readonly IReadOnlyList<SetupSection> AllSections = Enum.GetValues<SetupSection>();

    /// <summary>
    /// Order sections are written in. Lighting first: it's what you see, and a profile switch shouldn't wait for the
    /// slow key and macro writes to show it. Macros before keys, so a key never points at a macro that isn't there yet.
    /// </summary>
    public static readonly IReadOnlyList<SetupSection> SendOrder = [SetupSection.Lighting, SetupSection.Options, SetupSection.Macros, SetupSection.Keys];

    public LightingKind? Lighting { get; set; }
    public LightSettings? Light { get; set; }
    /// <summary>LED index -> "#RRGGBB".</summary>
    public Dictionary<int, string>? PerKeyColors { get; set; }
    public int? PerKeyBrightness { get; set; }
    public KeyboardOptions? Options { get; set; }
    public Dictionary<int, KeyAction>? KeyMapTop { get; set; }
    public Dictionary<int, KeyAction>? KeyMapFn { get; set; }
    public List<Macro>? Macros { get; set; }
    /// <summary>The live effect, kept with the lighting in a lighting profile (null: not kept; switching leaves the running effect as it is). Never sent to the keyboard.</summary>
    public KeyboardStudio.Services.Live.LiveLook? Live { get; set; }

    public static string Name(SetupSection s) => s switch
    {
        SetupSection.Lighting => "Lighting",
        SetupSection.Keys => "Key remaps",
        SetupSection.Macros => "Macros",
        _ => "Keyboard options",
    };

    public bool Has(SetupSection s) => s switch
    {
        SetupSection.Lighting => Lighting == LightingKind.Effect ? Light is not null : Lighting == LightingKind.PerKey && PerKeyColors is not null,
        SetupSection.Keys => KeyMapTop is not null && KeyMapFn is not null,
        SetupSection.Macros => Macros is not null,
        _ => Options is not null,
    };

    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<SetupSection> Sections => AllSections.Where(Has);

    /// <summary>
    /// A value that is equal exactly when the keyboard would end up the same, or null if the section isn't included.
    /// Keys and macros compare the bytes that are sent, so map order or names don't matter.
    /// </summary>
    public string? Fingerprint(SetupSection s)
    {
        if (!Has(s)) return null;
        return s switch
        {
            SetupSection.Lighting => Lighting == LightingKind.Effect
                ? "effect:" + Hex(Light!.ToPacket())
                : $"perkey:{PerKeyBrightness ?? LightSettings.MaxLevel}:" + string.Join(",", PerKeyColors!.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={kv.Value.ToUpperInvariant()}")),
            SetupSection.Keys => KeysFingerprint(KeyMapTop!, KeyMapFn!),
            SetupSection.Macros => MacrosFingerprint(Macros!),
            _ => Hex(Options!.ToPacket()),
        };
    }

    public static string KeysFingerprint(IReadOnlyDictionary<int, KeyAction> top, IReadOnlyDictionary<int, KeyAction> fn) =>
        Hex(System.Security.Cryptography.SHA1.HashData(KeyMap.EncodeLayer(top).Concat(KeyMap.EncodeLayer(fn)).ToArray()));

    public static string MacrosFingerprint(IReadOnlyList<Macro> macros)
    {
        try
        {
            return Hex(System.Security.Cryptography.SHA1.HashData(MacroCodec.Encode(macros, out _)));
        }
        catch (InvalidOperationException)
        {
            return "too-big";
        }
    }

    private static string Hex(byte[] b) => Convert.ToHexString(b);

    /// <summary>Copies one section from <paramref name="from"/> (deep copy). Lighting brings both the effect and the per-key table along.</summary>
    public void CopySection(KeyboardSetup from, SetupSection s)
    {
        var c = from.Clone();
        switch (s)
        {
            case SetupSection.Lighting:
                Lighting = c.Lighting;
                if (c.Light is not null) Light = c.Light;
                if (c.PerKeyColors is not null) PerKeyColors = c.PerKeyColors;
                if (c.PerKeyBrightness is not null) PerKeyBrightness = c.PerKeyBrightness;
                if (c.Live is not null) Live = c.Live;
                break;
            case SetupSection.Keys:
                KeyMapTop = c.KeyMapTop;
                KeyMapFn = c.KeyMapFn;
                break;
            case SetupSection.Macros:
                Macros = c.Macros;
                break;
            default:
                Options = c.Options;
                break;
        }
    }

    /// <summary>
    /// The sections to write, with the macros added when the keys being written play macros. Senders often pass only what
    /// changed, so macros this setup doesn't have are taken from <paramref name="onKeyboard"/>.
    /// </summary>
    public List<SetupSection> WithMacrosForKeys(List<SetupSection> sections, KeyboardSetup onKeyboard)
    {
        if (!sections.Contains(SetupSection.Keys) || sections.Contains(SetupSection.Macros)) return sections;
        if (!KeyMapTop!.Values.Concat(KeyMapFn!.Values).Any(a => a.Kind == KeyActionKind.Macro)) return sections;
        if (!Has(SetupSection.Macros)) CopySection(onKeyboard, SetupSection.Macros);
        if (!Has(SetupSection.Macros)) return sections; // nothing known to send
        return SendOrder.Where(s => s == SetupSection.Macros || sections.Contains(s)).ToList();
    }

    /// <summary>
    /// Every macro this setup's keys play is on the keyboard already. A macro no key plays does nothing there, so it is no
    /// reason to write. Without keys in this setup the keyboard's own count; if those aren't known either: false.
    /// </summary>
    public bool PlayedMacrosOn(KeyboardSetup onKeyboard)
    {
        var keys = Has(SetupSection.Keys) ? this : onKeyboard;
        if (Macros is null || !keys.Has(SetupSection.Keys)) return false;
        return keys.KeyMapTop!.Values.Concat(keys.KeyMapFn!.Values)
            .Where(a => a.Kind == KeyActionKind.Macro).Select(a => a.MacroIndex).Distinct()
            .All(slot => onKeyboard.Macros is { } there && slot >= 0 && slot < Macros.Count && slot < there.Count
                         && MacrosFingerprint([Macros[slot]]) == MacrosFingerprint([there[slot]]));
    }

    /// <summary>
    /// Why the keys and macros the keyboard would hold after writing <paramref name="sections"/> aren't safe, or null.
    /// A key must never play a macro that is empty or missing: the F108 Pro dropped off USB again and again with one
    /// (2026-12-25).
    /// </summary>
    public string? MacroKeyProblem(IReadOnlyCollection<SetupSection> sections, KeyboardSetup onKeyboard, KeyboardLayout layout)
    {
        if (!sections.Contains(SetupSection.Keys) && !sections.Contains(SetupSection.Macros)) return null;
        var keys = sections.Contains(SetupSection.Keys) ? this : onKeyboard;
        var macros = (sections.Contains(SetupSection.Macros) ? this : onKeyboard).Macros;
        if (!keys.Has(SetupSection.Keys) || macros is null) return null; // unknown: nothing to check against
        foreach (var (map, prefix) in new[] { (keys.KeyMapTop!, ""), (keys.KeyMapFn!, "Fn + ") })
            foreach (var (index, a) in map)
            {
                if (a.Kind != KeyActionKind.Macro) continue;
                string key = prefix + (layout.ByIndex(index)?.Name ?? $"key {index}");
                if (a.MacroIndex < 0 || a.MacroIndex >= macros.Count) return $"{key} plays a macro that doesn't exist. Pick another one for it.";
                if (macros[a.MacroIndex].Steps.Count == 0) return $"“{macros[a.MacroIndex].Name}” is empty and {key} plays it. Add steps to it or take it off the key.";
            }
        return null;
    }

    public KeyboardSetup Clone() => JsonSerializer.Deserialize<KeyboardSetup>(JsonSerializer.Serialize(this, Json), Json)!;

    internal static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>
    /// Checks that everything in this setup is something the app itself can produce for <paramref name="model"/>,
    /// so a hand-edited or foreign file can never put unknown values into a command. Returns the problems found.
    /// </summary>
    public List<string> Validate(KeyboardModel model, bool strict = false)
    {
        var errors = new List<string>();
        var layout = KeyboardLayout.Load(model);
        var keyIndexes = layout.Keys.Select(k => k.Index).ToHashSet();

        if (Lighting is not null && !Enum.IsDefined(Lighting.Value)) errors.Add("unknown lighting kind");
        if (Light is { } l)
        {
            if (!LightMode.All.Any(m => m.Id == l.Mode)) errors.Add($"unknown lighting effect {l.Mode}");
            if (l.Brightness is < 0 or > LightSettings.MaxLevel || l.Speed is < 0 or > LightSettings.MaxLevel) errors.Add("lighting brightness/speed out of range");
            if (l.Direction is < 0 or > 3) errors.Add("lighting direction out of range");
        }
        if (PerKeyColors is { } colors)
        {
            if (strict && colors.Keys.Any(k => !keyIndexes.Contains(k))) errors.Add("per-key colors for keys this keyboard doesn't have");
            if (colors.Values.Any(v => !TryParseColor(v, out _))) errors.Add("per-key colors that aren't #RRGGBB");
        }
        if (PerKeyBrightness is < 0 or > LightSettings.MaxLevel) errors.Add("per-key brightness out of range");
        if (Live is { Valid: false }) errors.Add("live effect settings the app can't produce");
        if (Options is { } o)
        {
            if (o.SleepTime is < 0 or > 3) errors.Add("sleep timer out of range");
            if (o.KeyResponse is < 1 or > 5) errors.Add("key response level out of range");
        }
        foreach (var (name, map) in new[] { ("normal", KeyMapTop), ("Fn", KeyMapFn) })
        {
            if (map is null) continue;
            foreach (var (index, a) in map)
            {
                if (strict && (index is < 1 or > KeyMap.MaxIndex || !keyIndexes.Contains(index))) { errors.Add($"{name} layer: key {index} doesn't exist on the {model.ShortName}"); continue; }
                if (a is null) { errors.Add($"{name} layer: empty entry for key {index}"); continue; }
                if (!Enum.IsDefined(a.Kind) || !Enum.IsDefined(a.Mouse) || !Enum.IsDefined(a.MacroMode))
                    errors.Add($"{name} layer: unknown action for key {index}");
                if (a.Kind == KeyActionKind.Macro && (a.MacroIndex is < 0 or >= MacroCodec.MaxMacros))
                    errors.Add($"{name} layer: macro settings out of range for key {index}");
                if (a.Kind == KeyActionKind.MultiKey && (a.Keys is null || a.Keys.Length > 3))
                    errors.Add($"{name} layer: more than three keys for key {index}");
            }
        }
        if (Macros is { } macros)
        {
            if (macros.Count > MacroCodec.MaxMacros) errors.Add($"more than {MacroCodec.MaxMacros} macros");
            if (macros.Any(m => m is null || m.Steps is null || m.Steps.Any(st => st is null || !Enum.IsDefined(st.Action))))
                errors.Add("macro steps the app can't produce");
            else if (MacrosFingerprint(macros) == "too-big")
                errors.Add("macros don't fit in the keyboard's macro memory");
        }
        return errors;
    }

    public static bool TryParseColor(string? hex, out (byte R, byte G, byte B) rgb)
    {
        rgb = default;
        if (hex is not { Length: 7 } || hex[0] != '#') return false;
        if (!int.TryParse(hex.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out int v)) return false;
        rgb = ((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }
}

/// <summary>A lighting profile, a keys profile (remaps, macros and keyboard options), or a general one: a pair of those.</summary>
public enum ProfileKind
{
    /// <summary>A pair: one lighting profile and one keys profile (before the split, it held everything itself).</summary>
    General,
    Lighting,
    Keys,
}

/// <summary>
/// A named setup the user can switch to, optionally picked automatically when one of <see cref="Apps"/> is in front.
/// Switching a lighting profile never touches the keys, and a keys profile never touches the lighting.
/// </summary>
public sealed class Profile
{
    public string Name { get; set; } = "Profile";
    /// <summary>Missing in older settings: those profiles are general ones.</summary>
    public ProfileKind Kind { get; set; }
    /// <summary>For a general profile: the lighting profile it uses.</summary>
    public string? LightingProfile { get; set; }
    /// <summary>For a general profile: the keys & macros profile it uses.</summary>
    public string? KeyProfile { get; set; }

    public static IReadOnlyList<SetupSection> SectionsOf(ProfileKind kind) =>
        kind switch
        {
            ProfileKind.Lighting => [SetupSection.Lighting],
            ProfileKind.Keys => [SetupSection.Keys, SetupSection.Macros, SetupSection.Options],
            _ => KeyboardSetup.AllSections,
        };

    /// <summary>Only the sections of <paramref name="full"/> that a profile of <paramref name="kind"/> holds.</summary>
    public static KeyboardSetup Part(KeyboardSetup full, ProfileKind kind)
    {
        var part = new KeyboardSetup();
        foreach (var s in SectionsOf(kind))
            if (full.Has(s)) part.CopySection(full, s);
        return part;
    }

    public static string KindName(ProfileKind kind) => kind switch { ProfileKind.Lighting => "lighting", ProfileKind.Keys => "keys & macros", _ => "general" };
    public KeyboardSetup Setup { get; set; } = new();
    /// <summary>Process names (without .exe, any case) that switch to this lighting profile when auto-switching is on.</summary>
    public List<string> Apps { get; set; } = new();
}

/// <summary>The exported-file format: one setup for one keyboard model.</summary>
public sealed class SetupFile
{
    public const string FormatName = "keyboard-studio-setup";
    public const string Extension = ".kbsetup";

    public string Format { get; set; } = FormatName;
    public int Version { get; set; } = 1;
    public string Model { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTime Exported { get; set; } = DateTime.Now;
    public List<string> Apps { get; set; } = new();
    public KeyboardSetup Setup { get; set; } = new();

    [JsonIgnore]
    public static string Filter => $"FlayKey Studio setup (*{Extension})|*{Extension}|All files (*.*)|*.*";

    public void Write(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, KeyboardSetup.Json));

    /// <summary>Reads and checks a file for <paramref name="model"/>. Throws <see cref="InvalidDataException"/> with a readable reason.</summary>
    public static SetupFile Read(string path, KeyboardModel model)
    {
        SetupFile? f;
        try
        {
            if (new FileInfo(path).Length > 4 * 1024 * 1024) throw new InvalidDataException("The file is too big to be a FlayKey Studio setup.");
            f = JsonSerializer.Deserialize<SetupFile>(File.ReadAllText(path), KeyboardSetup.Json);
        }
        catch (JsonException)
        {
            throw new InvalidDataException("This isn't a FlayKey Studio setup file.");
        }
        if (f is null || f.Format != FormatName) throw new InvalidDataException("This isn't a FlayKey Studio setup file.");
        if (f.Version > 1) throw new InvalidDataException("This file was made by a newer version of FlayKey Studio.");
        if (f.Model != model.Id)
        {
            var other = KeyboardModel.ById(f.Model);
            throw new InvalidDataException($"This setup is for the {other?.Name ?? f.Model}, not the {model.Name}. Key positions differ between keyboards, so it can't be used here.");
        }
        f.Setup ??= new();
        f.Apps ??= new();
        var errors = f.Setup.Validate(model, strict: true);
        if (errors.Count > 0) throw new InvalidDataException("The file has values FlayKey Studio wouldn't send: " + string.Join("; ", errors.Distinct().Take(5)) + ".");
        return f;
    }
}
