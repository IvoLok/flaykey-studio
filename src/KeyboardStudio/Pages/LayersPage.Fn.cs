using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using KeyboardStudio.Controls;
using KeyboardStudio.Services.Layers;
using Sonix.Keyboard;
using Sonix.Keyboard.Layout;

namespace KeyboardStudio.Pages;

public partial class LayersPage
{
    // ------------------------------------------------------------ Fn + 1–5 on the keyboard

    /// <summary>Layout key index → F13…F17 for the keys 1…5 of the shown keyboard.</summary>
    private Dictionary<int, KeyAction> FnEntries()
    {
        var d = new Dictionary<int, KeyAction>();
        for (int i = 0; i < LayerSettings.Count; i++)
            if (Board.Layout.Keys.FirstOrDefault(k => k.Code == 0x1E + i) is { } key)
                d[key.Index] = new KeyAction { Kind = KeyActionKind.Key, Code = (byte)(0x68 + i) };
        return d;
    }

    private bool FnReady()
    {
        var fn = App.Device.KeyMapFn;
        return FnEntries().All(kv => fn.TryGetValue(kv.Key, out var a) && a == kv.Value) && App.Device.KeysHash() == App.Device.KeysAppliedHash;
    }

    private void UpdateFn()
    {
        var want = FnEntries();
        var fn = App.Device.KeyMapFn;
        bool saved = want.All(kv => fn.TryGetValue(kv.Key, out var a) && a == kv.Value);
        bool any = want.Any(kv => fn.TryGetValue(kv.Key, out var a) && a == kv.Value);
        bool sent = App.Device.KeysHash() == App.Device.KeysAppliedHash;
        FnStatus.Text = saved && sent ? $"Set up on the {App.Model.ShortName}: Fn + 1–5 send F13–F17."
            : saved ? "Saved here but not on the keyboard yet: press 'Set up Fn + 1–5' again (or Apply on Remap keys)."
            : $"Not set up on the {App.Model.ShortName} yet. One-time step, writes the keyboard's Fn layer (a backup is kept).";
        FnSetupButton.Content = saved && sent ? "Set up again" : "Set up Fn + 1–5";
        FnRemoveButton.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void FnSetup_Click(object sender, RoutedEventArgs e)
    {
        if (!App.Keyboard.IsConnected)
        {
            FnStatus.Text = $"Connect the {App.Model.ShortName} first.";
            return;
        }
        var want = FnEntries();
        var fn = App.Device.KeyMapFn;
        var replaced = want.Where(kv => fn.TryGetValue(kv.Key, out var old) && !old.IsDefault && old != kv.Value)
            .Select(kv => $"Fn + {Board.Layout.ByIndex(kv.Key)?.Name}: {fn[kv.Key].Describe()}").ToList();
        string msg = $"This writes the {App.Model.ShortName}'s key layers so that Fn + 1…5 send F13…F17 (keys no app normally uses). " +
                     "KeyGlow turns those into layers 1–5. Your other remaps are written again as they are.\n\n" +
                     (replaced.Count > 0 ? "It replaces:\n  " + string.Join("\n  ", replaced) + "\n\n" : "") +
                     "The keyboard's settings before the change are kept as a backup (Profiles & backup), and 'Remove' undoes it.\n\nWrite it to the keyboard now?";
        if (MessageBox.Show(Window.GetWindow(this), msg, "Set up Fn + 1–5", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        foreach (var (index, action) in want) fn[index] = action;
        App.Device.Save();
        FnStatus.Text = "Writing…";
        FnSetupButton.IsEnabled = false;
        bool ok = await App.Keyboard.SetKeyMapsAsync(App.Device.KeyMapTop, App.Device.KeyMapFn);
        FnSetupButton.IsEnabled = true;
        UpdateFn();
        BuildReach();
        if (!ok) FnStatus.Text = "Not written: " + App.Keyboard.Status;
    }

    private async void FnRemove_Click(object sender, RoutedEventArgs e)
    {
        var want = FnEntries();
        var fn = App.Device.KeyMapFn;
        foreach (var (index, action) in want)
            if (fn.TryGetValue(index, out var a) && a == action) fn.Remove(index);
        App.Device.Save();
        if (!App.Keyboard.IsConnected)
        {
            UpdateFn();
            FnStatus.Text = "Removed here; it's written to the keyboard when you press Apply on Remap keys with the keyboard connected.";
            return;
        }
        if (MessageBox.Show(Window.GetWindow(this), "Write the key layers without Fn + 1–5 to the keyboard now? (Fn + 1–5 go back to their normal job.)",
                "Remove Fn + 1–5", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
        {
            UpdateFn();
            return;
        }
        FnStatus.Text = "Writing…";
        bool ok = await App.Keyboard.SetKeyMapsAsync(App.Device.KeyMapTop, App.Device.KeyMapFn);
        UpdateFn();
        BuildReach();
        if (!ok) FnStatus.Text = "Not written: " + App.Keyboard.Status;
    }

}
