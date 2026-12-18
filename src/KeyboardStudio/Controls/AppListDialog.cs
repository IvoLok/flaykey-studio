using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using KeyboardStudio.Services;
using Microsoft.Win32;

namespace KeyboardStudio.Controls;

/// <summary>Edits the list of apps (process names) that switch to a profile: pick installed games or open apps, browse, or type.</summary>
public static class AppListDialog
{
    public static List<string>? Ask(Window? owner, string profileName, IEnumerable<string> current)
    {
        var box = new TextBox
        {
            Text = string.Join(Environment.NewLine, current), AcceptsReturn = true, Width = 460, Height = 110,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        void AddNames(IEnumerable<string> names)
        {
            var lines = Parse(box.Text);
            foreach (var n in names.Select(AutoSwitcher.NormalizeApp))
                if (n.Length > 0 && !lines.Contains(n)) lines.Add(n);
            box.Text = string.Join(Environment.NewLine, lines);
        }

        var search = new TextBox { Width = 460, Margin = new Thickness(0, 0, 0, 6) };
        var list = new ListBox { Width = 460, Height = 240, SelectionMode = SelectionMode.Extended };
        list.SetResourceReference(Control.BackgroundProperty, "Bg2");
        var status = DialogWindow.Hint("Looking for installed games…", new Thickness(12, 0, 0, 0), 240);
        status.VerticalAlignment = VerticalAlignment.Center;

        var choices = new List<AppChoice>(GameFinder.OpenApps());
        void Refresh()
        {
            var q = search.Text.Trim();
            list.Items.Clear();
            foreach (var c in choices)
            {
                if (q.Length > 0 && !c.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                                 && !c.Processes.Any(p => p.Contains(q, StringComparison.OrdinalIgnoreCase))) continue;
                list.Items.Add(Item(c));
            }
        }
        search.TextChanged += (_, _) => Refresh();
        Refresh();

        void AddSelected()
        {
            var picked = list.SelectedItems.Cast<ListBoxItem>().Select(i => (AppChoice)i.Tag).ToList();
            AddNames(picked.SelectMany(c => c.Processes));
        }
        list.MouseDoubleClick += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(list, d) is ListBoxItem) AddSelected();
        };
        list.KeyDown += (_, e) => { if (e.Key == Key.Enter) { AddSelected(); e.Handled = true; } };

        var add = new Button { Content = "Add selected", MinWidth = 110 };
        add.Click += (_, _) => AddSelected();
        var browse = new Button { Content = "Choose a game's .exe…", Margin = new Thickness(8, 0, 0, 0) };
        var addFolder = new Button { Content = "Add a games folder…", Margin = new Thickness(8, 0, 0, 0),
            ToolTip = "A folder with your games in it (each subfolder is a game), or one game's folder. It's remembered for next time." };
        var pickRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 4) };
        pickRow.Children.Add(add);
        pickRow.Children.Add(browse);
        pickRow.Children.Add(addFolder);
        status.Margin = new Thickness(0, 0, 0, 14);
        status.MaxWidth = 460;

        var ok = new Button { Content = "OK", IsDefault = true, Style = (Style)Application.Current.FindResource("Primary"), Margin = new Thickness(8, 0, 0, 0), MinWidth = 80 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);

        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = $"Games and apps that switch to \"{profileName}\"", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        panel.Children.Add(DialogWindow.Hint("Pick installed games or apps that are open now (double-click or select and add). Search:", new Thickness(0, 0, 0, 6), 460));
        panel.Children.Add(search);
        panel.Children.Add(list);
        panel.Children.Add(pickRow);
        panel.Children.Add(status);
        panel.Children.Add(DialogWindow.Hint("Program names that switch to this profile, one per line (\"cs2\" or \"cs2.exe\"). A game can run as more than one program; extra names do no harm.", new Thickness(0, 0, 0, 6), 460));
        panel.Children.Add(box);
        panel.Children.Add(buttons);

        var w = DialogWindow.Create(owner, panel);
        browse.Click += (_, _) =>
        {
            var dlg = new OpenFileDialog { Filter = "Programs (*.exe)|*.exe", Title = "Pick the game's program", Multiselect = true };
            if (dlg.ShowDialog(w) == true) AddNames(dlg.FileNames);
        };
        ok.Click += (_, _) => w.DialogResult = true;

        var open = choices.ToList();
        async Task LoadGames(bool rescan)
        {
            status.Text = "Looking for installed games…";
            List<AppChoice> games;
            try { games = await GameFinder.InstalledAsync(rescan); }
            catch (Exception) { games = []; }
            if (!w.IsVisible) return;
            choices = [.. games, .. open.Where(o => !games.Any(g => g.Processes.Intersect(o.Processes).Any()))];
            var folders = App.Settings.GameFolders;
            status.Text = (games.Count == 0 ? "No installed games found." : $"Found {games.Count} installed games.")
                          + (folders.Count > 0 ? $" Your folders: {string.Join(", ", folders)}" : " Missing one? Choose its .exe or add its folder.");
            Refresh();
        }
        addFolder.Click += async (_, _) =>
        {
            var dlg = new OpenFolderDialog { Title = "Pick a folder with games in it, or one game's folder", Multiselect = true };
            if (dlg.ShowDialog(w) != true) return;
            foreach (var f in dlg.FolderNames)
                if (!App.Settings.GameFolders.Contains(f, StringComparer.OrdinalIgnoreCase)) App.Settings.GameFolders.Add(f);
            App.Settings.Save();
            await LoadGames(rescan: true);
        };
        w.Loaded += async (_, _) =>
        {
            search.Focus();
            await LoadGames(rescan: false);
        };
        return w.ShowDialog() == true ? Parse(box.Text) : null;
    }

    private static ListBoxItem Item(AppChoice c)
    {
        var name = new TextBlock { Text = c.Name, TextTrimming = TextTrimming.CharacterEllipsis };
        var detail = new TextBlock { Text = $"{c.Source} · {string.Join(", ", c.Processes)}", FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
        detail.SetResourceReference(TextBlock.ForegroundProperty, "Fg2");
        var stack = new StackPanel { Margin = new Thickness(2, 1, 2, 1) };
        stack.Children.Add(name);
        stack.Children.Add(detail);
        return new ListBoxItem { Content = stack, Tag = c, ToolTip = string.Join(", ", c.Processes) };
    }

    private static List<string> Parse(string text) =>
        text.Split(['\r', '\n', ','], StringSplitOptions.RemoveEmptyEntries)
            .Select(AutoSwitcher.NormalizeApp).Where(a => a.Length > 0).Distinct().ToList();
}
