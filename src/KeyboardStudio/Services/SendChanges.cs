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
        if (MessageBox.Show(owner!, msg, "Keyboard Studio", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return null;
        return await keyboard.SendSetupAsync(target, "Send changes") ? "Done. The keyboard is up to date." : keyboard.Status;
    }
}
