using System.Windows;

namespace KeyboardStudio.Services;

/// <summary>
/// Sends the parts of the setup that were changed in the app but not written to the keyboard yet ("not sent"), after
/// asking. Used by the Apply bar at the bottom of the window and by Profiles &amp; backup.
/// </summary>
public static class SendChanges
{
    /// <summary>Only the sections marked "not sent": sections the app never wrote are left alone (each page's Apply sends those).</summary>
    public static KeyboardSetup UnsentPart(DeviceSettings settings)
    {
        var current = settings.CurrentSetup();
        var part = new KeyboardSetup();
        foreach (var s in settings.NotSent()) part.CopySection(current, s);
        return part;
    }

    /// <summary>The sections among <paramref name="sections"/> that differ from their active profile (lighting, macros).</summary>
    public static List<SetupSection> UnsavedOf(DeviceSettings settings, IEnumerable<SetupSection> sections) =>
        sections.Where(s => DeviceSettings.SavedByHand.Contains(s) && settings.Unsaved(s)).ToList();

    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>"key remaps and lighting".</summary>
    public static string List(IEnumerable<SetupSection> sections)
    {
        var names = sections.Select(s => KeyboardSetup.Name(s).ToLowerInvariant()).ToList();
        if (names.Count == 0) return "nothing";
        return names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];
    }

    /// <summary>Asks, then sends. Returns a line for the user, or null if they cancelled.</summary>
    public static async Task<string?> RunAsync(Window? owner, DeviceContext device)
    {
        var target = UnsentPart(device.Settings);
        var keyboard = device.Service;
        var sections = keyboard.SectionsToSend(target);
        if (sections.Count == 0) return "Nothing to send: the keyboard has everything marked as changed.";
        if (!keyboard.IsConnected) return keyboard.Status;
        var unknown = sections.Where(s => !device.Settings.OnKeyboard.Has(s)).ToList();
        string msg = $"Write {List(sections)} to the {device.Model.Name}?\n\nWhat's on the keyboard now is backed up first.";
        if (unknown.Count > 0)
            msg += $"\n\nThe app doesn't know what the keyboard holds for {List(unknown)} (it was last set by the stock app or an older version), so that part can't be backed up.";
        // Lighting and macros are saved in their profiles by hand: sending them saves them too, so the profile, the app
        // and the keyboard agree (one button instead of Save here and Send there).
        var unsaved = UnsavedOf(device.Settings, sections);
        if (unsaved.Count > 0)
            msg += $"\n\n{Cap(List(unsaved))} also get saved in {string.Join(" and ", unsaved.Select(s => $"“{device.Settings.ActiveOf(DeviceSettings.KindOf(s))!.Name}”").Distinct())}.";
        // Keys and macros can only be stored a few seconds after the last live frame: the time spent on this question
        // already counts. The save sets its own pause when it's done.
        if (sections.Contains(SetupSection.Keys) || sections.Contains(SetupSection.Macros)) keyboard.PauseLive(60_000);
        if (MessageBox.Show(owner!, msg, "FlayKey Studio", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
        {
            keyboard.PauseLive(0);
            return null;
        }
        foreach (var s in unsaved) device.Settings.SaveSection(s);
        if (await keyboard.SendSetupAsync(target, "Send changes")) return "Done. The keyboard is up to date.";
        keyboard.PauseLive(0);
        return keyboard.Status;
    }
}
