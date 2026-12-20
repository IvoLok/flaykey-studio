using KeyboardStudio.Services;
using Sonix.Keyboard;

namespace KeyboardStudio.Tests;

/// <summary>General, lighting and keys profiles: what each holds and which can be active together (no files, no keyboard).</summary>
internal static class ProfileTests
{
    public static IEnumerable<(string, Action)> All() =>
    [
        ("Profiles: a lighting profile holds only lighting, a keys profile only keys, macros and options", Parts),
        ("Profiles: a general profile ends lighting/keys ones and the other way round", Activation),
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
        s.Profiles.Add(new Profile { Name = "All", Kind = ProfileKind.General });
        s.Profiles.Add(new Profile { Name = "WoW", Kind = ProfileKind.Lighting });
        s.Profiles.Add(new Profile { Name = "Mine", Kind = ProfileKind.Keys });
        s.Activate(ProfileKind.General, "All");
        s.Activate(ProfileKind.Lighting, "WoW");
        Check.Eq(null, s.ActiveProfile, "lighting profile ends the general one");
        s.Activate(ProfileKind.Keys, "Mine");
        Check.Eq("WoW", s.ActiveLightingProfile, "lighting and keys together");
        Check.Eq("Mine", s.ActiveKeyProfile, "keys active");
        s.Activate(ProfileKind.General, "All");
        Check.Eq(null, s.ActiveLightingProfile, "general ends lighting");
        Check.Eq(null, s.ActiveKeyProfile, "general ends keys");
        Check.True(s.IsActive(s.Profiles[0]), "general active");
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
