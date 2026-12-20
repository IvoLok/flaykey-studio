using KeyboardStudio.Services;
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
        ("Profiles: loading a lighting profile leaves the keys alone", LoadLeavesKeys),
        ("Profiles: older profiles (no kind) are general ones", OldFiles),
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

    private static void LightingSave()
    {
        var s = Device();
        s.Profiles.Add(new Profile { Name = "Mine", Kind = ProfileKind.Lighting, Setup = Profile.Part(s.CurrentSetup(), ProfileKind.Lighting) });
        s.Activate(ProfileKind.Lighting, "Mine");
        Check.True(!s.Unsaved(SetupSection.Lighting), "saved at first");
        s.PerKeyColors = new() { [1] = "#00FF00" };
        s.Save();
        Check.True(s.Unsaved(SetupSection.Lighting), "painting is not saved into the profile by itself");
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
}
