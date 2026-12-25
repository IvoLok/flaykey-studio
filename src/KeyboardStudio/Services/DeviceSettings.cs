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
    /// <summary>Your own color palettes for the per-key patterns (the built-in ones are in <see cref="Palettes"/>).</summary>
    public List<ColorPalette> CustomPalettes { get; set; } = new();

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
    /// <summary>
    /// For sections the app has never written (so it doesn't know what the keyboard holds): what they looked like when the
    /// app first saw them. Changed since then counts as not sent, so the bar at the bottom offers to send it.
    /// </summary>
    public Dictionary<SetupSection, string?> UnknownBaseline { get; set; } = new();

    // Profiles: lighting profiles and keys & macros profiles hold the setup; a general profile is a pair of them. The
    // active lighting and keys profiles always mirror the current setup (see Save).
    public List<Profile> Profiles { get; set; } = new();
    /// <summary>The active general profile (optional): the pair the lighting and keys came from.</summary>
    public string? ActiveProfile { get; set; }
    public string? ActiveLightingProfile { get; set; }
    public string? ActiveKeyProfile { get; set; }
    public bool AutoSwitchProfiles { get; set; }
    /// <summary>
    /// Per-key colors are drawn by the app while it runs and never written: switching or saving lighting profiles writes
    /// nothing ("Put on the keyboard" does, once). Closed, the keyboard shows the lighting stored on it.
    /// </summary>
    public bool LiveOnlyLighting { get; set; } = true;
    /// <summary>Live-only lighting was switched on once for settings from before it became the default.</summary>
    public bool LiveOnlyDefaulted { get; set; }

    /// <summary>Live lighting choices (not part of profiles: nothing of it is stored on the keyboard).</summary>
    public KeyboardStudio.Services.Live.LiveSettings Live { get; set; } = new();

    /// <summary>Whether the live effect is playing now (kept by the engine).</summary>
    [JsonIgnore]
    public bool LivePlaying
    {
        get => _livePlaying;
        set
        {
            _livePlaying = value;
            LiveWasPlaying = value;
        }
    }
    private bool _livePlaying;

    /// <summary>What <see cref="LivePlaying"/> was when the settings were last saved, for the next start (null: from before this was kept).</summary>
    public bool? LiveWasPlaying { get; set; }

    /// <summary>The lighting profile in use keeps a live effect: Start with app has no say then.</summary>
    [JsonIgnore]
    public bool ProfileKeepsLive => ActiveOf(ProfileKind.Lighting)?.Setup.Live is not null;

    /// <summary>
    /// Whether the live effect plays when the app starts: if it did when the app closed. Otherwise the profile's effect
    /// stays off, and without one in the profile Start with app decides.
    /// </summary>
    public bool LivePlaysOnStart() =>
        Live.Effect != KeyboardStudio.Services.Live.LiveEffect.Off
        && (ActiveOf(ProfileKind.Lighting)?.Setup.Live is { } look ? LiveWasPlaying ?? look.On : LiveWasPlaying == true || Live.StartWithApp);

    /// <summary>A profile's live effect was loaded (switch, undo): the engine and the Live tab pick it up.</summary>
    public static event Action<DeviceSettings>? LiveLookLoaded;

    /// <summary>The active general profile.</summary>
    [JsonIgnore]
    public Profile? Active => ActiveOf(ProfileKind.General);

    public IEnumerable<Profile> ProfilesOf(ProfileKind kind) => Profiles.Where(p => p.Kind == kind);

    public Profile? Find(ProfileKind kind, string? name) => name is null ? null : ProfilesOf(kind).FirstOrDefault(p => p.Name == name);

    public string? ActiveName(ProfileKind kind) => kind switch
    {
        ProfileKind.Lighting => ActiveLightingProfile,
        ProfileKind.Keys => ActiveKeyProfile,
        _ => ActiveProfile,
    };

    public Profile? ActiveOf(ProfileKind kind) => Find(kind, ActiveName(kind));

    public bool IsActive(Profile p) => ActiveOf(p.Kind) == p;

    /// <summary>The profiles a general profile pairs (or the profile itself for the other kinds).</summary>
    public (Profile? Lighting, Profile? Keys) PartsOf(Profile p) => p.Kind switch
    {
        ProfileKind.Lighting => (p, null),
        ProfileKind.Keys => (null, p),
        _ => (Find(ProfileKind.Lighting, p.LightingProfile), Find(ProfileKind.Keys, p.KeyProfile)),
    };

    /// <summary>The whole setup a profile stands for (a general profile: its lighting and its keys together).</summary>
    public KeyboardSetup SetupOf(Profile p)
    {
        var (lighting, keys) = PartsOf(p);
        var setup = new KeyboardSetup();
        if (lighting is not null) foreach (var s in lighting.Setup.Sections) setup.CopySection(lighting.Setup, s);
        if (keys is not null) foreach (var s in keys.Setup.Sections) setup.CopySection(keys.Setup, s);
        return setup;
    }

    /// <summary>
    /// Makes the profile <paramref name="name"/> of <paramref name="kind"/> the active one (null: none). A general
    /// profile also makes its lighting and keys profiles active; a lighting or keys profile leaves the general one as it is.
    /// </summary>
    public void Activate(ProfileKind kind, string? name)
    {
        switch (kind)
        {
            case ProfileKind.Lighting:
                ActiveLightingProfile = name;
                break;
            case ProfileKind.Keys:
                ActiveKeyProfile = name;
                break;
            default:
                ActiveProfile = name;
                if (Find(ProfileKind.General, name) is { } g)
                {
                    if (Find(ProfileKind.Lighting, g.LightingProfile) is not null) ActiveLightingProfile = g.LightingProfile;
                    if (Find(ProfileKind.Keys, g.KeyProfile) is not null) ActiveKeyProfile = g.KeyProfile;
                }
                break;
        }
    }

    /// <summary>
    /// Settings from before general profiles were pairs: each general profile is split into a lighting profile (its
    /// name) and a keys profile, identical ones shared ("My keys" for the first). Apps move to the lighting profile,
    /// since only lighting switches by itself. Returns whether anything changed. Nothing is sent.
    /// </summary>
    public bool SplitOldProfiles()
    {
        bool changed = false;
        // Lighting profiles first (keys profiles never have apps: keys and macros are only switched by hand).
        foreach (var k in ProfilesOf(ProfileKind.Keys).Where(k => k.Apps.Count > 0))
        {
            k.Apps.Clear();
            changed = true;
        }
        foreach (var g in ProfilesOf(ProfileKind.General).ToList())
        {
            if (g.LightingProfile is not null || g.KeyProfile is not null) continue;
            changed = true;
            bool wasActive = ActiveProfile == g.Name;
            var full = g.Name == ActiveProfile ? CurrentSetup() : g.Setup;

            var lightPart = Profile.Part(full, ProfileKind.Lighting);
            var light = ProfilesOf(ProfileKind.Lighting).FirstOrDefault(l => Same(l.Setup, lightPart, ProfileKind.Lighting));
            if (light is null && lightPart.Sections.Any())
            {
                light = new Profile { Name = ProfileManager.UniqueName(this, g.Name, ProfileKind.Lighting), Kind = ProfileKind.Lighting, Setup = lightPart };
                Profiles.Add(light);
            }
            if (light is not null)
            {
                foreach (var app in g.Apps.Where(a => !Profiles.Any(p => p.Kind == ProfileKind.Lighting && p.Apps.Contains(a))).ToList()) light.Apps.Add(app);
            }
            g.Apps.Clear();

            var keyPart = Profile.Part(full, ProfileKind.Keys);
            var keys = ProfilesOf(ProfileKind.Keys).FirstOrDefault(k => Same(k.Setup, keyPart, ProfileKind.Keys));
            if (keys is null && keyPart.Sections.Any())
            {
                string name = ProfilesOf(ProfileKind.Keys).Any() ? $"{g.Name} keys" : "My keys";
                keys = new Profile { Name = ProfileManager.UniqueName(this, name, ProfileKind.Keys), Kind = ProfileKind.Keys, Setup = keyPart };
                Profiles.Add(keys);
            }

            g.LightingProfile = light?.Name;
            g.KeyProfile = keys?.Name;
            g.Setup = new();
            if (wasActive)
            {
                ActiveLightingProfile = g.LightingProfile;
                ActiveKeyProfile = g.KeyProfile;
            }
        }
        return changed;
    }

    private static bool Same(KeyboardSetup a, KeyboardSetup b, ProfileKind kind) =>
        Profile.SectionsOf(kind).All(s => a.Has(s) == b.Has(s) && (!a.Has(s) || a.Fingerprint(s) == b.Fingerprint(s)));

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
        // Live-only lighting became the default (fewest writes): on once for older settings too; the user can turn it off.
        // Sections never written by the app: remember how they look now, so later edits count as not sent.
        var now = s.CurrentSetup();
        foreach (var section in KeyboardSetup.AllSections.Where(x => !s.OnKeyboard.Has(x) && !s.UnknownBaseline.ContainsKey(x)))
        {
            s.UnknownBaseline[section] = now.Fingerprint(section);
            save = true;
        }
        if (!s.LiveOnlyDefaulted)
        {
            s.LiveOnlyDefaulted = true;
            s.LiveOnlyLighting = true;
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
        if (s.SplitOldProfiles()) save = true;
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
        Live = KeyboardStudio.Services.Live.LiveLook.From(Live, LivePlaying),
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
        if (c.Live is { } look)
        {
            Live = look.ApplyTo(Live);
            LivePlaying = look.On;
            LiveLookLoaded?.Invoke(this);
        }
    }

    /// <summary>
    /// Shows a lighting profile's live effect: its own (see <see cref="LoadSetup"/>), or none: a profile that keeps no live
    /// effect stops the one playing. Call after loading the profile's setup.
    /// </summary>
    public void ShowProfileLook(KeyboardSetup profileSetup)
    {
        if (profileSetup.Live is not null || !LivePlaying) return;
        LivePlaying = false;
        LiveLookLoaded?.Invoke(this);
    }

    /// <summary>Whether a section in the app matches what was last written to the keyboard.</summary>
    public SectionState StateOf(SetupSection s, KeyboardSetup? current = null)
    {
        current ??= CurrentSetup();
        var state = WholeStateOf(s, current);
        return s == SetupSection.Macros && state == SectionState.NotSent && current.PlayedMacrosOn(OnKeyboard) ? SectionState.NotOnAKey : state;
    }

    private SectionState WholeStateOf(SetupSection s, KeyboardSetup current)
    {
        if (OnKeyboard.Has(s)) return OnKeyboard.Fingerprint(s) == current.Fingerprint(s) ? SectionState.Sent : SectionState.NotSent;
        // Older settings files only have hashes for keys and macros.
        return s switch
        {
            SetupSection.Keys when KeysAppliedHash is not null => KeysAppliedHash == KeysHash() ? SectionState.Sent : SectionState.NotSent,
            SetupSection.Macros when MacrosAppliedHash is not null => MacrosAppliedHash == MacrosHash() ? SectionState.Sent : SectionState.NotSent,
            _ when UnknownBaseline.TryGetValue(s, out var seen) && seen != current.Fingerprint(s) => SectionState.NotSent,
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

    /// <summary>The macros differ from those saved in the active keys & macros profile.</summary>
    public bool MacrosUnsaved => Unsaved(SetupSection.Macros);
    public void SaveMacros() => SaveSection(SetupSection.Macros);
    public void UndoMacros() => UndoSection(SetupSection.Macros);

    /// <summary>Sections that go into their profile only when saved by hand (the rest follow every edit).</summary>
    public static readonly SetupSection[] SavedByHand = [SetupSection.Lighting, SetupSection.Macros];

    /// <summary>The profile kind a section is kept in.</summary>
    public static ProfileKind KindOf(SetupSection s) => s == SetupSection.Lighting ? ProfileKind.Lighting : ProfileKind.Keys;

    /// <summary>The section differs from what is saved in its active profile.</summary>
    public bool Unsaved(SetupSection s) =>
        ActiveOf(KindOf(s)) is { } p && p.Setup.Has(s)
        && (p.Setup.Fingerprint(s) != CurrentSetup().Fingerprint(s)
            // The live effect is part of the lighting: another one (or playing one in a profile that keeps none) is unsaved too.
            || s == SetupSection.Lighting && (p.Setup.Live is { } look ? look != CurrentSetup().Live : LivePlaying));

    /// <summary>Keeps the section in its active profile.</summary>
    public void SaveSection(SetupSection s)
    {
        if (ActiveOf(KindOf(s)) is { } p) p.Setup.CopySection(CurrentSetup(), s);
        Save();
    }

    /// <summary>Back to the section as saved in its active profile.</summary>
    public void UndoSection(SetupSection s)
    {
        if (ActiveOf(KindOf(s)) is not { } p || !p.Setup.Has(s)) return;
        var only = new KeyboardSetup();
        only.CopySection(p.Setup, s);
        LoadSetup(only);
        if (s == SetupSection.Lighting) ShowProfileLook(p.Setup);
        Save();
    }

    public void Save()
    {
        // A general profile holds no setup of its own: its lighting and keys profiles do.
        foreach (var kind in new[] { ProfileKind.Lighting, ProfileKind.Keys })
            if (ActiveOf(kind) is { } profile)
            {
                var part = Profile.Part(CurrentSetup(), kind);
                // Lighting and macros go into their profile only on Save (their pages), so it's clear when they are kept.
                foreach (var own in SavedByHand)
                    if (part.Has(own) && profile.Setup.Has(own))
                    {
                        part.CopySection(profile.Setup, own);
                        if (own == SetupSection.Lighting) part.Live = profile.Setup.Live; // the live effect too, also when it keeps none
                    }
                profile.Setup = part;
            }
        Directory.CreateDirectory(Folder);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, AppSettings.Json));
        Saved?.Invoke(this);
    }
}
