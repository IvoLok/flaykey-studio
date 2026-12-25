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
        ("Sending: keys that play macros take the macros along, also when only the keys changed", MacrosWithKeys),
        ("Sending: a key never goes out playing an empty or missing macro", EmptyMacroKeys),
        ("Sending: macros no key plays are not left to send", UnassignedMacros),
        ("Live effect: starts with the app if it was playing when the app closed", LiveOnStart),
        ("Remap keys: the last live frame is what the keyboard holds, not what the app shows", LastFrame),
        ("Remapped keys flare: lights what is on the keyboard, not unsent changes", RemappedFlare),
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

    private static void MacrosWithKeys()
    {
        var macro = new Macro { Name = "abc", Steps = [new(MacroAction.KeyDown, 0x04), new(MacroAction.KeyUp, 0x04)] };
        var onKeyboard = new KeyboardSetup { Macros = [macro], KeyMapTop = new(), KeyMapFn = new() };
        KeyboardSetup Keys(KeyAction a) => new() { KeyMapTop = new(), KeyMapFn = new() { [47] = a } };

        // What the bottom bar passes: only the changed section, without the macros.
        var target = Keys(new KeyAction { Kind = KeyActionKind.Macro });
        var sections = target.WithMacrosForKeys([SetupSection.Keys], onKeyboard);
        Check.Eq("Macros,Keys", string.Join(",", sections), "macros first, then the keys");
        Check.Eq(1, target.Macros!.Count, "the macros come from what the keyboard holds");

        var plain = Keys(new KeyAction { Kind = KeyActionKind.Key, Code = 0x04 });
        Check.Eq("Keys", string.Join(",", plain.WithMacrosForKeys([SetupSection.Keys], onKeyboard)), "no macro keys: only the keys");
        var light = Keys(new KeyAction { Kind = KeyActionKind.Macro });
        Check.Eq("Lighting", string.Join(",", light.WithMacrosForKeys([SetupSection.Lighting], onKeyboard)), "keys not written: no macros");
    }

    private static void EmptyMacroKeys()
    {
        var layout = Sonix.Keyboard.Layout.KeyboardLayout.Load(KeyboardModel.F108Pro);
        Macro Full(string n) => new() { Name = n, Steps = [new(MacroAction.KeyDown, 0x04), new(MacroAction.KeyUp, 0x04)] };
        KeyboardSetup Setup(int slot, params Macro[] macros) => new()
        {
            Macros = [.. macros], KeyMapTop = new(), KeyMapFn = new() { [46] = new KeyAction { Kind = KeyActionKind.Macro, MacroIndex = slot } },
        };
        SetupSection[] both = [SetupSection.Macros, SetupSection.Keys];
        var none = new KeyboardSetup();

        Check.Eq<string?>(null, Setup(1, Full("A"), Full("B")).MacroKeyProblem(both, none, layout), "macros with steps are fine");
        var empty = Setup(1, Full("A"), new Macro { Name = "B" }).MacroKeyProblem(both, none, layout);
        Check.True(empty is not null && empty.Contains("“B”") && empty.Contains("Fn + O"), "an empty macro is refused and named with its key");
        Check.True(Setup(2, Full("A")).MacroKeyProblem(both, none, layout) is not null, "a missing macro is refused");
        Check.Eq<string?>(null, Setup(0, Full("A"), new Macro { Name = "B" }).MacroKeyProblem(both, none, layout), "an empty macro no key plays is fine");

        // The message goes away once the key plays a macro with steps, and not before.
        var bad = Setup(1, Full("A"), new Macro { Name = "B" });
        string refused = "Not sent. " + empty;
        Check.True(KeyboardService.StillRefused(refused, bad, none, KeyboardModel.F108Pro), "still empty: the message stays");
        bad.KeyMapFn![46] = new KeyAction { Kind = KeyActionKind.Macro, MacroIndex = 0 };
        Check.True(!KeyboardService.StillRefused(refused, bad, none, KeyboardModel.F108Pro), "another macro picked: the message goes");

        // Only the macros are sent, but a key on the keyboard plays the one that was emptied.
        var onlyMacros = new KeyboardSetup { Macros = [new Macro { Name = "A" }] };
        Check.True(onlyMacros.MacroKeyProblem([SetupSection.Macros], Setup(0, Full("A")), layout) is not null, "emptying a macro in use is refused");
        Check.Eq<string?>(null, onlyMacros.MacroKeyProblem([SetupSection.Lighting], Setup(0, Full("A")), layout), "lighting isn't held up by it");
    }

    private static void UnassignedMacros()
    {
        Macro Typing(string n, byte code) => new() { Name = n, Steps = [new(MacroAction.KeyDown, code), new(MacroAction.KeyUp, code)] };
        KeyAction Plays(int slot) => new() { Kind = KeyActionKind.Macro, MacroIndex = slot };
        var s = new DeviceSettings { Macros = [Typing("A", 0x04)], KeyMapFn = new() { [47] = Plays(0) } };
        s.OnKeyboard = s.CurrentSetup();
        string Left() => string.Join(",", s.NotSent().Where(x => x is SetupSection.Keys or SetupSection.Macros));

        s.Macros.Add(Typing("B", 0x05));
        Check.Eq("", Left(), "a new macro on no key isn't offered");
        Check.Eq(SectionState.NotOnAKey, s.StateOf(SetupSection.Macros), "and isn't shown as on the keyboard");
        s.Macros[1].Steps.Add(new(MacroAction.KeyDown, 0x06));
        Check.Eq("", Left(), "nor is an edit to it");

        s.KeyMapFn[46] = Plays(1);
        Check.Eq("Keys,Macros", Left(), "put on a key, both are offered");
        s.KeyMapFn.Remove(46);
        Check.Eq("", Left(), "taken off again, nothing is");

        s.Macros[0].Steps.Add(new(MacroAction.KeyDown, 0x07));
        Check.Eq("Macros", Left(), "an edit to a macro on a key is offered");

        // Deleting an earlier macro moves the others: the slot the key plays then holds something else on the keyboard.
        s.Macros = [Typing("A", 0x04), Typing("B", 0x05)];
        s.KeyMapFn = new() { [47] = Plays(1) };
        s.OnKeyboard = s.CurrentSetup();
        s.Macros.RemoveAt(0);
        s.KeyMapFn[47] = Plays(0);
        Check.Eq("Keys,Macros", Left(), "moved slots are offered");

        s.OnKeyboard.KeyMapTop = s.OnKeyboard.KeyMapFn = null;
        Check.True(!new KeyboardSetup { Macros = s.Macros }.PlayedMacrosOn(s.OnKeyboard), "keys not known: the macros are sent to be safe");
    }

    private static void LiveOnStart()
    {
        // As the app does: settings written on closing, read on the next start.
        static DeviceSettings Reopen(DeviceSettings s) =>
            System.Text.Json.JsonSerializer.Deserialize<DeviceSettings>(System.Text.Json.JsonSerializer.Serialize(s, AppSettings.Json), AppSettings.Json)!;
        static DeviceSettings Settings(bool playing, bool? profileOn, bool startWithApp = false)
        {
            var s = Device();
            s.Live = s.Live with { Effect = KeyboardStudio.Services.Live.LiveEffect.Ripples, StartWithApp = startWithApp };
            s.LivePlaying = profileOn ?? playing;
            var setup = Profile.Part(s.CurrentSetup(), ProfileKind.Lighting);
            if (profileOn is null) setup.Live = null;
            s.Profiles.Add(new Profile { Name = "P", Kind = ProfileKind.Lighting, Setup = setup });
            s.Activate(ProfileKind.Lighting, "P");
            s.LivePlaying = playing;
            return s;
        }

        var on = Reopen(Settings(playing: true, profileOn: true));
        Check.True(on.LivePlaysOnStart(), "was playing: starts");
        on.LivePlaying = on.LivePlaysOnStart();
        Check.True(!on.Unsaved(SetupSection.Lighting), "and nothing shows as unsaved");
        Check.True(!Reopen(Settings(playing: false, profileOn: true)).LivePlaysOnStart(), "stopped by hand: stays off");
        Check.True(Reopen(Settings(playing: true, profileOn: false)).LivePlaysOnStart(), "started by hand: starts");
        Check.True(!Reopen(Settings(playing: false, profileOn: false, startWithApp: true)).LivePlaysOnStart(), "the profile's stopped effect wins over Start with app");

        var older = Settings(playing: false, profileOn: true);
        older.LiveWasPlaying = null;
        Check.True(Reopen(older).LivePlaysOnStart(), "settings from before this: as the profile was saved");

        Check.True(Reopen(Settings(playing: false, profileOn: null, startWithApp: true)).LivePlaysOnStart(), "no effect in the profile: Start with app");
        Check.True(!Reopen(Settings(playing: false, profileOn: null)).LivePlaysOnStart(), "no effect in the profile, not playing: off");
    }

    private static void LastFrame()
    {
        var held = new KeyboardSetup { Lighting = LightingKind.PerKey, PerKeyColors = new() { [1] = "#FF0000" }, PerKeyBrightness = Sonix.Keyboard.LightSettings.MaxLevel };
        var colors = KeyboardStudio.Services.Live.LiveEngine.StoredColors(held, [1, 2, 2])!;
        Check.Eq(((byte)255, (byte)0, (byte)0), colors[1], "the stored color");
        Check.Eq(((byte)0, (byte)0, (byte)0), colors[2], "a key without one is dark");
        held.PerKeyBrightness = 0;
        Check.Eq(((byte)0, (byte)0, (byte)0), KeyboardStudio.Services.Live.LiveEngine.StoredColors(held, [1])![1], "at the stored brightness");
        held.Lighting = LightingKind.Effect;
        Check.True(KeyboardStudio.Services.Live.LiveEngine.StoredColors(held, [1]) is null, "an effect stored on it: nothing to show");
    }

    private static void RemappedFlare()
    {
        static string Lit(DeviceSettings s) => string.Join(",", KeyboardStudio.Services.Live.LiveEngine.RemappedOn(s).Order());
        var s = new DeviceSettings { KeyMapTop = new() { [10] = new KeyAction { Kind = KeyActionKind.Key, Code = 0x04 } } };
        s.OnKeyboard = new KeyboardSetup { KeyMapTop = new(), KeyMapFn = new() };
        Check.Eq("", Lit(s), "changed but not sent: dark");
        s.OnKeyboard.CopySection(s.CurrentSetup(), SetupSection.Keys);
        Check.Eq("10", Lit(s), "sent: lit");
        s.KeyMapTop.Clear();
        Check.Eq("10", Lit(s), "removed but not sent: still lit");
        s.KeyMapTop[11] = new KeyAction { Kind = KeyActionKind.Key, Code = 0x05 };
        s.OnKeyboard = new KeyboardSetup();
        Check.Eq("11", Lit(s), "not known what the keyboard holds: the app's remaps");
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
