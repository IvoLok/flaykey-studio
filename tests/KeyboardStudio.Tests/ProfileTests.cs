using KeyboardStudio.Services;
using Sonix.Keyboard.Layout;
using Sonix.Keyboard;

namespace KeyboardStudio.Tests;

/// <summary>General, lighting and keys profiles: what each holds and which can be active together (no files, no keyboard).</summary>
internal static class ProfileTests
{
    public static IEnumerable<(string, Action)> All() =>
    [
        ("Profiles: a lighting profile holds only lighting, a keys profile only keys, macros and options", Parts),
        ("Profiles: a general profile turns on its lighting and keys; those switch on their own too", Activation),
        ("Profiles: old general profiles split into lighting + shared keys, apps go to the lighting", Split),
        ("Profiles: macros go into their keys profile only on Save; Undo brings the saved ones back", MacroSave),
        ("Profiles: lighting goes into its profile only on Save; Undo brings it back", LightingSave),
        ("Palettes: gradients blend all colors, WASD gets the accent, zones and scatter use the palette", PalettePatterns),
        ("Profiles: loading a lighting profile leaves the keys alone", LoadLeavesKeys),
        ("Profiles: older profiles (no kind) are general ones", OldFiles),
        ("Profiles: a lighting profile keeps its live effect; switching plays it (or stops it if it keeps none), never writes it", LiveLooks),
    ];

    private static DeviceSettings Device()
    {
        var s = new DeviceSettings();
        s.ActiveLighting = LightingKind.PerKey;
        s.PerKeyColors = new() { [1] = "#FF0000" };
        s.KeyMapFn = new() { [47] = new KeyAction { Kind = KeyActionKind.Key, Code = 0x04 } };
        return s;
    }

    private static void Parts()
    {
        var full = Device().CurrentSetup();
        var light = Profile.Part(full, ProfileKind.Lighting);
        Check.True(light.Has(SetupSection.Lighting), "lighting part has lighting");
        Check.True(!light.Has(SetupSection.Keys) && !light.Has(SetupSection.Macros) && !light.Has(SetupSection.Options), "lighting part has nothing else");
        var keys = Profile.Part(full, ProfileKind.Keys);
        Check.True(keys.Has(SetupSection.Keys) && keys.Has(SetupSection.Macros) && keys.Has(SetupSection.Options), "keys part has keys, macros, options");
        Check.True(!keys.Has(SetupSection.Lighting), "keys part has no lighting");
        Check.Eq(KeyboardSetup.AllSections.Count, Profile.Part(full, ProfileKind.General).Sections.Count(), "general part has everything");
    }

    private static void Activation()
    {
        var s = Device();
        s.Profiles.Add(new Profile { Name = "WoW", Kind = ProfileKind.Lighting });
        s.Profiles.Add(new Profile { Name = "Purple", Kind = ProfileKind.Lighting });
        s.Profiles.Add(new Profile { Name = "Mine", Kind = ProfileKind.Keys });
        s.Profiles.Add(new Profile { Name = "All", Kind = ProfileKind.General, LightingProfile = "Purple", KeyProfile = "Mine" });
        s.Activate(ProfileKind.General, "All");
        Check.Eq("Purple", s.ActiveLightingProfile, "general turns on its lighting");
        Check.Eq("Mine", s.ActiveKeyProfile, "general turns on its keys");
        s.Activate(ProfileKind.Lighting, "WoW");
        Check.Eq("All", s.ActiveProfile, "a lighting switch keeps the general profile");
        Check.Eq("WoW", s.ActiveLightingProfile, "lighting switched");
        Check.Eq("Mine", s.ActiveKeyProfile, "keys untouched");
    }

    private static void PalettePatterns()
    {
        Check.Eq("#FF0000", Palettes.Blend(["#FF0000", "#0000FF"], 0), "gradient start");
        Check.Eq("#800080", Palettes.Blend(["#FF0000", "#0000FF"], 0.5), "gradient middle");
        Check.Eq("#00FF00", Palettes.Blend(["#FF0000", "#00FF00", "#0000FF"], 0.5), "three colors: the middle one");
        LayoutKey[] keys = [new("W", 1, 0x1A, 100, 100, 40, 40), new("Q", 2, 0x14, 50, 100, 40, 40), new("1", 3, 0x1E, 50, 50, 40, 40), new("F1", 4, 0x3A, 50, 0, 40, 40)];
        string[] pal = ["#111111", "#222222", "#333333"];
        var hi = Palettes.Paint(keys, pal, Palettes.Pattern.Highlight);
        Check.Eq("#222222", hi[1], "W gets the accent");
        Check.Eq("#111111", hi[2], "Q gets the base");
        var zones = Palettes.Paint(keys, pal, Palettes.Pattern.Zones);
        Check.Eq("#111111", zones[4], "F-row: zone 0");
        Check.Eq("#222222", zones[2], "letters: zone 1");
        Check.Eq("#333333", zones[3], "number row: zone 2");
        Check.True(Palettes.Paint(keys, pal, Palettes.Pattern.Scatter, 5).Values.All(pal.Contains), "scatter only uses the palette");
        Check.Eq(Palettes.BuiltIn.Count, Palettes.BuiltIn.Select(p => p.Name).Distinct().Count(), "built-in names are unique");
        Check.True(Palettes.BuiltIn.All(p => p.Colors.Count >= 5 && p.Colors.All(c => KeyboardSetup.TryParseColor(c, out _))), "built-in colors are valid");
        // From the keyboard: one color per zone in zone order (F1 is F-row, W and Q letters, 1 numbers), so Zones puts them back.
        var fromKeys = Palettes.FromKeys(keys, new Dictionary<int, string> { [1] = "#00ff00", [2] = "#00FF00", [3] = "#0000FF", [4] = "#FF0000" });
        Check.Eq("#FF0000,#00FF00,#0000FF", string.Join(",", fromKeys), "zone order, black left out");
        var back = Palettes.Paint(keys, fromKeys, Palettes.Pattern.Zones);
        Check.True(back[4] == "#FF0000" && back[1] == "#00FF00" && back[3] == "#0000FF", "Zones paints a keyboard palette back where it was");
        var gaming = Palettes.Paint(keys, pal, Palettes.Pattern.Zones, 0, Palettes.ZoneStyle.Gaming);
        Check.True(gaming[1] == "#111111" && gaming[2] == "#222222" && gaming[3] == "#333333", "gaming zones: WASD, around it (Q), 1–5");
        Check.Eq("#111111", Palettes.Paint(keys, pal, Palettes.Pattern.Zones, 0, Palettes.ZoneStyle.HomeRow)[2] == "#222222" ? "#111111" : "x", "home row: Q is another letter");
        // A layout as a zone shape: painting it with its own palette gives the layout back, even where it differs from Classic.
        var layout = new Dictionary<int, string> { [1] = "#FF0000", [2] = "#00FF00", [3] = "#00FF00", [4] = "#000000" };
        var (zoneOf, names) = Palettes.ZonesFromLayout(keys, layout);
        var again = Palettes.Paint(keys, Palettes.FromKeys(keys, layout), Palettes.Pattern.Zones, 0, Palettes.ZoneStyle.Classic, zoneOf);
        Check.True(again[1] == "#FF0000" && again[2] == "#00FF00" && again[3] == "#00FF00", "layout zones: its own palette paints it back");
        Check.True(zoneOf[2] == zoneOf[3] && zoneOf[1] != zoneOf[2], "same color, same zone");
        Check.Eq("unlit keys", names[zoneOf[4]], "black keys are their own zone");
    }

    private static void LightingSave()
    {
        var s = Device();
        s.Profiles.Add(new Profile { Name = "Mine", Kind = ProfileKind.Lighting, Setup = Profile.Part(s.CurrentSetup(), ProfileKind.Lighting) });
        s.Activate(ProfileKind.Lighting, "Mine");
        Check.True(!s.Unsaved(SetupSection.Lighting), "saved at first");
        s.PerKeyColors = new() { [1] = "#00FF00" };
        s.Save();
        Check.True(s.Unsaved(SetupSection.Lighting), "painting is not saved into the profile by itself");
        Check.Eq("Lighting", string.Join(",", KeyboardStudio.Services.SendChanges.UnsavedOf(s, [SetupSection.Lighting, SetupSection.Keys])), "Save & send also saves the lighting");
        Check.Eq("#FF0000", s.Find(ProfileKind.Lighting, "Mine")!.Setup.PerKeyColors![1], "profile keeps the saved color");
        s.UndoSection(SetupSection.Lighting);
        Check.Eq("#FF0000", s.PerKeyColors[1], "undo");
        s.PerKeyColors = new() { [1] = "#0000FF" };
        s.SaveSection(SetupSection.Lighting);
        Check.True(!s.Unsaved(SetupSection.Lighting), "saved");
        Check.Eq("#0000FF", s.Find(ProfileKind.Lighting, "Mine")!.Setup.PerKeyColors![1], "profile has the new color");
    }

    private static void MacroSave()
    {
        var s = Device();
        s.Macros = [new Macro { Name = "a", Steps = Macro.TextSteps("a") }];
        s.Profiles.Add(new Profile { Name = "Mine", Kind = ProfileKind.Keys, Setup = Profile.Part(s.CurrentSetup(), ProfileKind.Keys) });
        s.Activate(ProfileKind.Keys, "Mine");
        Check.True(!s.MacrosUnsaved, "saved at first");
        s.Macros.Add(new Macro { Name = "b", Steps = Macro.TextSteps("b") });
        s.Save();
        Check.True(s.MacrosUnsaved, "an edit is not saved into the profile by itself");
        Check.Eq(1, s.Find(ProfileKind.Keys, "Mine")!.Setup.Macros!.Count, "profile still has the saved macros");
        s.UndoMacros();
        Check.Eq(1, s.Macros.Count, "undo");
        s.Macros.Add(new Macro { Name = "c", Steps = Macro.TextSteps("c") });
        s.SaveMacros();
        Check.True(!s.MacrosUnsaved, "saved");
        Check.Eq(2, s.Find(ProfileKind.Keys, "Mine")!.Setup.Macros!.Count, "profile has the saved macros");
    }

    private static void Split()
    {
        var s = Device();
        var full = s.CurrentSetup();
        var other = full.Clone();
        other.PerKeyColors = new() { [1] = "#00FF00" };
        s.Profiles.Add(new Profile { Name = "First", Setup = full });
        s.Profiles.Add(new Profile { Name = "Second", Setup = other, Apps = ["wow"] });
        s.ActiveProfile = "First";
        Check.True(s.SplitOldProfiles(), "something split");
        Check.Eq(2, s.ProfilesOf(ProfileKind.Lighting).Count(), "two lighting profiles");
        Check.Eq(1, s.ProfilesOf(ProfileKind.Keys).Count(), "identical keys shared");
        Check.Eq("My keys", s.ProfilesOf(ProfileKind.Keys).Single().Name, "first keys profile name");
        var second = s.Find(ProfileKind.General, "Second")!;
        Check.Eq("My keys", second.KeyProfile, "second uses the shared keys");
        Check.Eq(0, second.Apps.Count, "general has no apps");
        Check.Eq("wow", s.Find(ProfileKind.Lighting, second.LightingProfile)!.Apps.Single(), "app moved to its lighting");
        Check.Eq("First", s.ActiveLightingProfile, "active pair turned on");
        Check.True(!s.SplitOldProfiles(), "only once");
    }

    private static void LoadLeavesKeys()
    {
        var s = Device();
        var other = Device();
        other.PerKeyColors = new() { [1] = "#00FF00" };
        other.KeyMapFn = new();
        s.LoadSetup(Profile.Part(other.CurrentSetup(), ProfileKind.Lighting));
        Check.Eq("#00FF00", s.PerKeyColors[1], "colors replaced");
        Check.Eq(1, s.KeyMapFn.Count, "Fn layer kept");
    }

    private static void OldFiles()
    {
        var p = System.Text.Json.JsonSerializer.Deserialize<Profile>("""{"Name":"Old","Setup":{},"Apps":["wow"]}""")!;
        Check.Eq(ProfileKind.General, p.Kind, "kind");
    }

    private static void LiveLooks()
    {
        var s = Device();
        s.Live = s.Live with { Effect = KeyboardStudio.Services.Live.LiveEffect.Music, Style = KeyboardStudio.Services.Live.MusicStyle.Wave, Color1 = "#112233", NightDim = true };
        s.LivePlaying = true;
        s.Profiles.Add(new Profile { Name = "Music", Kind = ProfileKind.Lighting, Setup = Profile.Part(s.CurrentSetup(), ProfileKind.Lighting) });
        s.Profiles.Add(new Profile { Name = "Old", Kind = ProfileKind.Lighting, Setup = Profile.Part(s.CurrentSetup(), ProfileKind.Lighting) });
        s.Find(ProfileKind.Lighting, "Old")!.Setup.Live = null; // saved before profiles kept live effects
        s.Activate(ProfileKind.Lighting, "Music");
        Check.True(s.Find(ProfileKind.Lighting, "Music")!.Setup.Live is { On: true, Style: KeyboardStudio.Services.Live.MusicStyle.Wave }, "the profile keeps the effect and that it plays");
        Check.True(!s.Unsaved(SetupSection.Lighting), "saved at first");

        // Another effect: unsaved, like any lighting change, but nothing to send to the keyboard.
        var before = s.CurrentSetup().Fingerprint(SetupSection.Lighting);
        s.Live = s.Live with { Effect = KeyboardStudio.Services.Live.LiveEffect.RainbowWave };
        s.Save();
        Check.True(s.Unsaved(SetupSection.Lighting), "a new live effect is an unsaved change");
        Check.Eq(before, s.CurrentSetup().Fingerprint(SetupSection.Lighting), "the keyboard's lighting is unchanged (the bar offers nothing)");
        Check.Eq(KeyboardStudio.Services.Live.LiveEffect.Music, s.Find(ProfileKind.Lighting, "Music")!.Setup.Live!.Effect, "not saved by itself");
        s.LivePlaying = false;
        s.SaveSection(SetupSection.Lighting);
        Check.True(s.Find(ProfileKind.Lighting, "Music")!.Setup.Live is { On: false, Effect: KeyboardStudio.Services.Live.LiveEffect.RainbowWave }, "Save keeps the new effect, stopped");

        // Loading a profile's look: effect and playing come back, flares stay.
        bool raised = false;
        void Seen(DeviceSettings d) { if (d == s) raised = true; }
        DeviceSettings.LiveLookLoaded += Seen;
        try
        {
            s.Live = s.Live with { Effect = KeyboardStudio.Services.Live.LiveEffect.Starlight };
            s.LoadSetup(new KeyboardSetup { Live = new KeyboardStudio.Services.Live.LiveLook { On = true, Effect = KeyboardStudio.Services.Live.LiveEffect.Ripples } });
            Check.True(raised && s.Live.Effect == KeyboardStudio.Services.Live.LiveEffect.Ripples && s.LivePlaying, "a profile's effect plays");
            Check.True(s.Live.NightDim, "flares are not part of it");

            // A profile that keeps no live effect (older ones too): switching to it stops the one playing.
            raised = false;
            var old = s.Find(ProfileKind.Lighting, "Old")!.Setup;
            s.LoadSetup(old);
            s.ShowProfileLook(old);
            Check.True(raised && !s.LivePlaying, "a profile without a live effect stops it");
            s.Activate(ProfileKind.Lighting, "Old");
            s.Save();
            Check.True(s.Find(ProfileKind.Lighting, "Old")!.Setup.Live is null && !s.Unsaved(SetupSection.Lighting), "stopped is what it keeps: nothing unsaved");
            s.LivePlaying = true;
            Check.True(s.Unsaved(SetupSection.Lighting), "starting an effect there is an unsaved change");
            s.UndoSection(SetupSection.Lighting);
            Check.True(!s.LivePlaying, "Undo stops it again");
        }
        finally
        {
            DeviceSettings.LiveLookLoaded -= Seen;
        }

        // Setup files: only effects the app can make.
        var file = new KeyboardSetup { Live = new KeyboardStudio.Services.Live.LiveLook { Speed = 99 } };
        Check.True(file.Validate(KeyboardModel.F108Pro).Count == 1, "an impossible live effect is refused");
    }
}
