using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sonix.Keyboard;
using Sonix.Keyboard.Lcd;

namespace KeyboardStudio.Services;

public sealed record LightPreset(string Name, LightSettings Light);

/// <summary>A saved set of per-key colors (LED index -> "#RRGGBB") with its brightness, for one-click switching.</summary>
public sealed record PerKeyPreset(string Name, Dictionary<int, string> Colors, int Brightness);

/// <summary>
/// Everything stored for one keyboard, persisted to %LOCALAPPDATA%\KeyboardStudio\devices\&lt;model id&gt;.json.
/// Property names match the old AK980 Studio / F108 Studio settings.json, so those files load as-is.
/// </summary>
public sealed class DeviceSettings
{
    [JsonIgnore]
    public KeyboardModel Model { get; private set; } = KeyboardModel.Ak980;

    // Sent on connect only when the user turned it on
    public bool RestoreLightingOnConnect { get; set; }
    /// <summary>The stock app always did this on launch, which is what reset the screen. Off by default.</summary>
    public bool SyncClockOnConnect { get; set; }
    public bool SyncClockHourly { get; set; }

    /// <summary>LCD page the keyboard should show. Uploads and clock syncs both use it, so they never disagree.</summary>
    public byte LcdSlot { get; set; } = 1;

    // LCD editor defaults
    public LcdFitMode LcdFit { get; set; } = LcdFitMode.Fit;
    public string LcdBackground { get; set; } = "#000000";
    public bool LcdDither { get; set; } = true;
    public double LcdSpeed { get; set; } = 1.0;
    public string? LastUploadedId { get; set; }

    // Lighting
    public LightSettings Light { get; set; } = new();
    public bool LiveApply { get; set; } = true;
    public List<LightPreset> LightPresets { get; set; } = new();

    // Per-key custom colors: LED index -> "#RRGGBB"
    public Dictionary<int, string> PerKeyColors { get; set; } = new();
    public int PerKeyBrightness { get; set; } = LightSettings.MaxLevel;
    public List<PerKeyPreset> PerKeyPresets { get; set; } = new();

    // Firmware options (Keyboard page)
    public KeyboardOptions KeyboardOptions { get; set; } = new();

    // Key remaps (key index -> action; missing keys are default) and macros (list position = slot on the keyboard)
    public Dictionary<int, KeyAction> KeyMapTop { get; set; } = new();
    public Dictionary<int, KeyAction> KeyMapFn { get; set; } = new();
    public List<Macro> Macros { get; set; } = new();
    /// <summary>Remaps and macros were taken over from the stock app's database (done once, also for older settings files).</summary>
    public bool StockKeysImported { get; set; }
    /// <summary>What the last successful Apply sent, so the pages can show unsent changes.</summary>
    public string? KeysAppliedHash { get; set; }
    public string? MacrosAppliedHash { get; set; }

    // Last battery reading through the dongle
    public int? LastBatteryPercent { get; set; }
    public DateTime? LastBatteryTime { get; set; }

    /// <summary>Whether the backlight should show the effect (Lighting page) or the per-key colors.</summary>
    public LightingKind ActiveLighting { get; set; } = LightingKind.Effect;

    /// <summary>What the app last wrote successfully, per section (null sections: not known). Kept up to date by <see cref="KeyboardService"/>.</summary>
    public KeyboardSetup OnKeyboard { get; set; } = new();

    // Profiles: the active ones always mirror the current setup (see Save). A general profile is active on its own;
    // otherwise a lighting profile and a keys profile can be active together.
    public List<Profile> Profiles { get; set; } = new();
    /// <summary>The active general profile.</summary>
    public string? ActiveProfile { get; set; }
    public string? ActiveLightingProfile { get; set; }
    public string? ActiveKeyProfile { get; set; }
    public bool AutoSwitchProfiles { get; set; }

    /// <summary>Live lighting choices (not part of profiles: nothing of it is stored on the keyboard).</summary>
    public KeyboardStudio.Services.Live.LiveSettings Live { get; set; } = new();

    /// <summary>The active general profile.</summary>
    [JsonIgnore]
    public Profile? Active => ActiveOf(ProfileKind.General);

    public IEnumerable<Profile> ProfilesOf(ProfileKind kind) => Profiles.Where(p => p.Kind == kind);

    public string? ActiveName(ProfileKind kind) => kind switch
    {
        ProfileKind.Lighting => ActiveLightingProfile,
        ProfileKind.Keys => ActiveKeyProfile,
        _ => ActiveProfile,
    };

    public Profile? ActiveOf(ProfileKind kind) => ActiveName(kind) is { } name ? ProfilesOf(kind).FirstOrDefault(p => p.Name == name) : null;

    public bool IsActive(Profile p) => ActiveOf(p.Kind) == p;

    /// <summary>
    /// Makes <paramref name="p"/> (or no profile of that kind, if null) the active one. A general profile holds
    /// everything, so it replaces the lighting and keys profiles; either of those ends the general one.
    /// </summary>
    public void Activate(ProfileKind kind, string? name)
    {
        switch (kind)
        {
            case ProfileKind.Lighting:
                ActiveLightingProfile = name;
                if (name is not null) ActiveProfile = null;
                break;
            case ProfileKind.Keys:
                ActiveKeyProfile = name;
                if (name is not null) ActiveProfile = null;
                break;
            default:
                ActiveProfile = name;
                if (name is not null) ActiveLightingProfile = ActiveKeyProfile = null;
                break;
        }
    }

    /// <summary>Raised after any device's settings were saved, so the sidebar can update its "not sent" marker.</summary>
    public static event Action<DeviceSettings>? Saved;

    public static string Folder { get; } = Path.Combine(AppSettings.Folder, "devices");

    private string FilePath => Path.Combine(Folder, $"{Model.Id}.json");

    public static DeviceSettings Load(KeyboardModel model)
    {
        DeviceSettings? loaded = null;
        bool save = false;
        foreach (var file in new[] { Path.Combine(Folder, $"{model.Id}.json"), AppSettings.LegacyFile(model) })
        {
            try
            {
                if (!File.Exists(file)) continue;
                loaded = JsonSerializer.Deserialize<DeviceSettings>(File.ReadAllText(file), AppSettings.Json);
                save = file != Path.Combine(Folder, $"{model.Id}.json");
                if (loaded is not null) break;
            }
            catch (Exception)
            {
                // A corrupt settings file should never stop the app from opening.
            }
        }

        var s = loaded ?? new DeviceSettings();
        s.Model = model;
        // First run for this keyboard: start from whatever the stock app last put on it.
        if (loaded is null && StockImporter.ReadActiveLighting(model) is { } light)
        {
            s.Light = light;
            save = true;
        }
        if (!s.StockKeysImported)
        {
            s.StockKeysImported = true;
            s.ImportStockKeys(alreadyOnKeyboard: true);
            save = true;
        }
        // Nothing configured and nothing ever sent: the keyboard is at its defaults, so there is nothing to apply.
        if (s.KeysAppliedHash is null && s.KeyMapTop.Count == 0 && s.KeyMapFn.Count == 0) s.KeysAppliedHash = s.KeysHash();
        if (s.MacrosAppliedHash is null && s.Macros.Count == 0) s.MacrosAppliedHash = s.MacrosHash();

        // Settings from before backups existed: what the keyboard holds is known for keys and macros (via the hashes).
        s.OnKeyboard ??= new();
        s.Profiles ??= new();
        s.PerKeyPresets ??= new();
        if (!s.OnKeyboard.Has(SetupSection.Keys) && s.KeysAppliedHash is not null && s.KeysAppliedHash == s.KeysHash())
        {
            s.OnKeyboard.CopySection(s.CurrentSetup(), SetupSection.Keys);
            save = true;
        }
        if (!s.OnKeyboard.Has(SetupSection.Macros) && s.MacrosAppliedHash is not null && s.MacrosAppliedHash == s.MacrosHash())
        {
            s.OnKeyboard.CopySection(s.CurrentSetup(), SetupSection.Macros);
            save = true;
        }
        foreach (var kind in Enum.GetValues<ProfileKind>())
            if (s.ActiveName(kind) is not null && s.ActiveOf(kind) is null) s.Activate(kind, null);

        if (save) s.Save();
        return s;
    }

    /// <summary>A copy of everything the pages currently show for this keyboard.</summary>
    public KeyboardSetup CurrentSetup() => new KeyboardSetup
    {
        Lighting = ActiveLighting,
        Light = Light,
        PerKeyColors = PerKeyColors,
        PerKeyBrightness = PerKeyBrightness,
        Options = KeyboardOptions,
        KeyMapTop = KeyMapTop,
        KeyMapFn = KeyMapFn,
        Macros = Macros,
    }.Clone();

    /// <summary>Shows <paramref name="setup"/> in the pages: every section it includes replaces the current one (nothing is sent).</summary>
    public void LoadSetup(KeyboardSetup setup)
    {
        var c = setup.Clone();
        if (c.Light is not null) Light = c.Light;
        if (c.PerKeyColors is not null) PerKeyColors = c.PerKeyColors;
        if (c.PerKeyBrightness is not null) PerKeyBrightness = c.PerKeyBrightness.Value;
        if (c.Has(SetupSection.Lighting)) ActiveLighting = c.Lighting!.Value;
        if (c.Options is not null) KeyboardOptions = c.Options;
        if (c.Has(SetupSection.Keys))
        {
            KeyMapTop = c.KeyMapTop!;
            KeyMapFn = c.KeyMapFn!;
        }
        if (c.Macros is not null) Macros = c.Macros;
    }

    /// <summary>Whether a section in the app matches what was last written to the keyboard.</summary>
    public SectionState StateOf(SetupSection s, KeyboardSetup? current = null)
    {
        current ??= CurrentSetup();
        if (OnKeyboard.Has(s)) return OnKeyboard.Fingerprint(s) == current.Fingerprint(s) ? SectionState.Sent : SectionState.NotSent;
        // Older settings files only have hashes for keys and macros.
        return s switch
        {
            SetupSection.Keys when KeysAppliedHash is not null => KeysAppliedHash == KeysHash() ? SectionState.Sent : SectionState.NotSent,
            SetupSection.Macros when MacrosAppliedHash is not null => MacrosAppliedHash == MacrosHash() ? SectionState.Sent : SectionState.NotSent,
            _ => SectionState.Unknown,
        };
    }

    public List<SetupSection> NotSent()
    {
        var current = CurrentSetup();
        return KeyboardSetup.AllSections.Where(s => StateOf(s, current) == SectionState.NotSent).ToList();
    }

    /// <summary>Replaces remaps and macros with the stock app's active profile. Returns a summary, or null if there is no stock data.</summary>
    public string? ImportStockKeys(bool alreadyOnKeyboard = false)
    {
        if (StockImporter.ReadKeys(Model) is not { } stock) return null;
        KeyMapTop = stock.Top;
        KeyMapFn = stock.Fn;
        Macros = stock.Macros;
        // On first run the keyboard already holds exactly this (the stock app sends it on every change).
        if (alreadyOnKeyboard)
        {
            KeysAppliedHash = KeysHash();
            MacrosAppliedHash = MacrosHash();
            var current = CurrentSetup();
            OnKeyboard.CopySection(current, SetupSection.Keys);
            OnKeyboard.CopySection(current, SetupSection.Macros);
        }
        string summary = $"{stock.Top.Count} remap(s), {stock.Fn.Count} Fn-layer remap(s), {stock.Macros.Count} macro(s)";
        return stock.Skipped.Count == 0 ? summary : $"{summary}; skipped (needs the stock app running): {string.Join(", ", stock.Skipped)}";
    }

    public string KeysHash() => KeyboardSetup.KeysFingerprint(KeyMapTop, KeyMapFn);

    public string MacrosHash() => KeyboardSetup.MacrosFingerprint(Macros);

    public void Save()
    {
        foreach (var kind in Enum.GetValues<ProfileKind>())
            if (ActiveOf(kind) is { } profile) profile.Setup = Profile.Part(CurrentSetup(), kind);
        Directory.CreateDirectory(Folder);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, AppSettings.Json));
        Saved?.Invoke(this);
    }
}
