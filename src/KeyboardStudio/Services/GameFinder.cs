using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace KeyboardStudio.Services;

/// <summary>Something the profile app picker offers: a game or app and the program names it runs as.</summary>
public sealed record AppChoice(string Name, string Source, IReadOnlyList<string> Processes);

/// <summary>
/// Finds installed games (Steam, Epic, GOG, Xbox, and games in Windows' installed-programs list) and the apps open now,
/// so a profile can be tied to a game that isn't running. Only folder listings, launcher manifests and the registry are read.
/// </summary>
public static partial class GameFinder
{
    private static Task<List<AppChoice>>? _installed;

    /// <summary>Installed games, found once per app session on a background thread (<paramref name="rescan"/> looks again).</summary>
    public static Task<List<AppChoice>> InstalledAsync(bool rescan = false)
    {
        if (rescan || _installed is null)
        {
            var extra = App.Settings.GameFolders.ToList();
            _installed = Task.Run(() => FindInstalled(extra));
        }
        return _installed;
    }

    public static List<AppChoice> FindInstalled(IEnumerable<string>? gameFolders = null)
    {
        var found = new List<AppChoice>();
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string? name, string source, string? folder, params string?[] extraExes)
        {
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(folder)) return;
            try
            {
                folder = Path.GetFullPath(folder).TrimEnd('\\');
                if (!Directory.Exists(folder) || !folders.Add(folder)) return;
                var processes = ScanExes(folder);
                foreach (var exe in extraExes)
                    if (!string.IsNullOrWhiteSpace(exe) && exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) processes.Add(AutoSwitcher.NormalizeApp(exe));
                processes = processes.Where(p => p.Length > 0 && !JunkExe.IsMatch(p)).Distinct().ToList();
                if (processes.Count > 0) found.Add(new(CleanName(name), source, processes));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                // A folder we can't read: skip that game.
            }
        }

        Try(() => { foreach (var (name, dir) in SteamGames()) Add(name, "Steam", dir); });
        Try(() => { foreach (var (name, dir, exe) in EpicGames()) Add(name, "Epic Games", dir, exe); });
        Try(() => { foreach (var (name, dir, exe) in GogGames()) Add(name, "GOG", dir, exe); });
        Try(() => { foreach (var (name, dir) in XboxGames()) Add(name, "Xbox", dir); });
        Try(() => { foreach (var (name, dir, exe) in InstalledProgramGames()) Add(name, "Installed", dir, exe); });

        // Games copied or installed without a launcher: <drive>:\Games\* on every drive, and the folders the user added.
        var known = folders.ToList();
        bool Overlaps(string dir) => known.Any(k => k.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase)
                                                    || dir.StartsWith(k + "\\", StringComparison.OrdinalIgnoreCase)
                                                    || string.Equals(k, dir, StringComparison.OrdinalIgnoreCase));
        Try(() =>
        {
            var roots = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed).Select(d => Path.Combine(d.Name, "Games"))
                .Select(r => (Root: r, User: false))
                .Concat((gameFolders ?? []).Select(r => (Root: r, User: true)));
            foreach (var (root, user) in roots)
            {
                if (!Directory.Exists(root)) continue;
                var dir = Path.GetFullPath(root).TrimEnd('\\');
                // A folder the user picked that holds a game's programs directly is that one game.
                if (user && !Overlaps(dir) && ScanExes(dir, maxDepth: 0).Count > 0)
                {
                    Add(Path.GetFileName(dir), "Your folder", dir);
                    continue;
                }
                foreach (var game in Directory.EnumerateDirectories(dir))
                {
                    var full = Path.GetFullPath(game).TrimEnd('\\');
                    if (Overlaps(full) || Directory.Exists(Path.Combine(full, "steamapps"))) continue; // found already, or a Steam library
                    Add(FolderName(full), user ? "Your folder" : "Games folder", full);
                }
            }
        });

        return found.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static void Try(Action a)
    {
        try { a(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or JsonException or ArgumentException) { }
    }

    /// <summary>"The.Sims.2.Legacy.Collection.v2025.04.03" -> "The Sims 2 Legacy Collection".</summary>
    internal static string FolderName(string folder)
    {
        var name = Path.GetFileName(folder);
        if (name.Contains(' ')) return name;
        name = Regex.Replace(name, @"[._]v?\d+(\.\d+)+$", ""); // trailing version
        return name.Replace('.', ' ').Replace('_', ' ').Trim();
    }

    private static string CleanName(string name) => name.Replace("™", "").Replace("®", "").Replace("(tm)", "").Replace("(TM)", "").Trim();

    // ---------- Steam ----------

    /// <summary>The steamapps folders of every Steam library (empty without Steam).</summary>
    internal static List<string> SteamAppsFolders()
    {
        var steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
                    ?? Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;
        if (steam is null) return [];
        var libraries = new List<string> { steam };
        var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdf)) libraries.AddRange(SteamLibraryPaths(File.ReadAllText(vdf)));
        return libraries.Select(l => Path.Combine(Path.GetFullPath(l).TrimEnd('\\'), "steamapps"))
            .Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists).ToList();
    }

    private static IEnumerable<(string Name, string Folder)> SteamGames()
    {
        foreach (var apps in SteamAppsFolders())
        {
            foreach (var acf in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                string text;
                try { text = File.ReadAllText(acf); }
                catch (IOException) { continue; }
                var game = ParseSteamManifest(text);
                if (game is null) continue;
                yield return (game.Value.Name, Path.Combine(apps, "common", game.Value.InstallDir));
            }
        }
    }

    /// <summary>Library folders from Steam's libraryfolders.vdf.</summary>
    internal static List<string> SteamLibraryPaths(string vdf) =>
        VdfPath().Matches(vdf).Select(m => m.Groups[1].Value.Replace(@"\\", @"\")).ToList();

    /// <summary>Name and install folder from an appmanifest_*.acf; null for Steam's own redistributables and tools.</summary>
    internal static (string Name, string InstallDir)? ParseSteamManifest(string acf)
    {
        string? Field(string key) => AcfField(acf, key);
        var name = Field("name");
        var dir = Field("installdir");
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(dir)) return null;
        if (Field("appid") == "228980" || name.Contains("Redistributable", StringComparison.OrdinalIgnoreCase)) return null; // Steamworks Common Redistributables
        return (name, dir);
    }

    /// <summary>The first <c>"key" "value"</c> in a Steam .acf/.vdf text, or null.</summary>
    internal static string? AcfField(string acf, string key)
    {
        var m = Regex.Match(acf, $"\"{Regex.Escape(key)}\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.Replace(@"\\", @"\") : null;
    }

    [GeneratedRegex("\"path\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.IgnoreCase)]
    private static partial Regex VdfPath();

    // ---------- Epic ----------

    private static IEnumerable<(string Name, string Folder, string? Exe)> EpicGames()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
        if (!Directory.Exists(dir)) yield break;
        foreach (var item in Directory.EnumerateFiles(dir, "*.item"))
        {
            (string, string, string?)? game = null;
            try { game = ParseEpicManifest(File.ReadAllText(item)); }
            catch (Exception e) when (e is IOException or JsonException) { }
            if (game is not null) yield return game.Value;
        }
    }

    /// <summary>Name, install folder and launch program from an Epic Games Launcher .item manifest.</summary>
    internal static (string Name, string Folder, string? Exe)? ParseEpicManifest(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        string? S(string key) => r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var name = S("DisplayName");
        var folder = S("InstallLocation");
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(folder)) return null;
        if (r.TryGetProperty("AppCategories", out var cats) && cats.ValueKind == JsonValueKind.Array
            && cats.EnumerateArray().Any() && !cats.EnumerateArray().Any(c => c.GetString() == "games"))
            return null; // engine versions, plug-ins
        return (name, folder, S("LaunchExecutable"));
    }

    // ---------- GOG ----------

    private static IEnumerable<(string Name, string Folder, string? Exe)> GogGames()
    {
        using var games = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games");
        if (games is null) yield break;
        foreach (var id in games.GetSubKeyNames())
        {
            using var g = games.OpenSubKey(id);
            if (g is null) continue;
            if (g.GetValue("gameName") is string name && g.GetValue("path") is string path)
                yield return (name, path, g.GetValue("exe") as string);
        }
    }

    // ---------- Xbox / Microsoft Store (games installed to <drive>:\XboxGames) ----------

    private static IEnumerable<(string Name, string Folder)> XboxGames()
    {
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.Fixed) continue;
            var root = Path.Combine(drive.Name, "XboxGames");
            if (!Directory.Exists(root)) continue;
            foreach (var game in Directory.EnumerateDirectories(root))
            {
                var content = Path.Combine(game, "Content");
                if (Directory.Exists(content)) yield return (Path.GetFileName(game), content);
            }
        }
    }

    // ---------- Windows' installed programs (Battle.net, Rockstar, EA, Ubisoft... games) ----------

    private static readonly Regex GamePublisher = new(
        @"Blizzard|Rockstar|Electronic Arts|\bEA\b|Ubisoft|Riot Games|Epic Games|CD PROJEKT|Bethesda|Bandai|Square Enix|Capcom|SEGA|Valve|" +
        @"Activision|Paradox|2K|Bungie|Wargaming|Mojang|Hoyoverse|miHoYo|Krafton|Gaijin|Grinding Gear|Digital Extremes|Respawn|FromSoftware|" +
        @"Larian|Wizards of the Coast|Warhorse|Focus|THQ|Devolver|Deep Silver|Codemasters|Frontier|Creative Assembly|Firaxis|Nexon|NCSOFT|Pearl Abyss|Smilegate",
        RegexOptions.IgnoreCase);

    /// <summary>Launchers and helpers from game publishers that aren't games themselves.</summary>
    private static readonly Regex NotAGame = new(
        @"launcher|\bsdk\b|redist|runtime|\bapp\b|connect|battle\.net|client|overlay|anti-?cheat|social club|uplay|\borigin\b|" +
        @"editor|worldbuilder|tools?\b|update|service|desktop",
        RegexOptions.IgnoreCase);

    private static IEnumerable<(string Name, string Folder, string? Exe)> InstalledProgramGames()
    {
        var roots = new[]
        {
            (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
        };
        foreach (var (hive, path) in roots)
        {
            using var key = hive.OpenSubKey(path);
            if (key is null) continue;
            foreach (var sub in key.GetSubKeyNames())
            {
                using var p = key.OpenSubKey(sub);
                if (p?.GetValue("DisplayName") is not string name || p.GetValue("InstallLocation") is not string folder) continue;
                if (string.IsNullOrWhiteSpace(folder) || p.GetValue("SystemComponent") is 1) continue;
                var publisher = p.GetValue("Publisher") as string ?? "";
                bool gameFolder = folder.Contains(@"\Games\", StringComparison.OrdinalIgnoreCase) || folder.Contains(@"\steamapps\", StringComparison.OrdinalIgnoreCase)
                                  || folder.Contains(@"\XboxGames\", StringComparison.OrdinalIgnoreCase);
                if (!gameFolder && !GamePublisher.IsMatch(publisher)) continue;
                if (NotAGame.IsMatch(name)) continue;
                var icon = (p.GetValue("DisplayIcon") as string)?.Split(',')[0].Trim().Trim('"');
                yield return (name, folder.Trim().Trim('"'), icon);
            }
        }
    }

    // ---------- Program files of a game ----------

    /// <summary>Folders that hold installers, redistributables and crash tools rather than the game.</summary>
    private static readonly Regex JunkFolder = new(
        @"\\(_?CommonRedist|Redist(ributables?)?|DirectX|DXSETUP|__Installer|Installers?|Prereq(uisite)?s?|vcredist|dotNetFx|" +
        @"EasyAntiCheat|BattlEye|ThirdParty|Extras|CrashReport(er|Client)?|Support|Uninstall|PhysX|Launcher(Patcher)?)(\\|$)",
        RegexOptions.IgnoreCase);

    /// <summary>Programs that are never the game window.</summary>
    private static readonly Regex JunkExe = new(
        @"^(unins|setup|install|vc_?redist|dxsetup|dotnet|oalinst|physx|ue4prereq|uePrereq|crashpad|cefsharp|7z)|" +
        @"crash|report|redist|anticheat|eac_|battleye|beservice|helper|updat|patch|touchup|cleanup|uninstall|" +
        @"setup$|installer|benchmark|launcher|sandbox|webview|elevat|dumper|uploader|bugsplat|error|editor|server|browser|webclient|" +
        @"subprocess|inject|diagnostic|statistic|overlay|proxy|texconv|texassemble|quicksfv|dowser",
        RegexOptions.IgnoreCase);

    private const int MaxExesPerGame = 12;

    /// <summary>Program names (normalized, without .exe) of the game programs in <paramref name="folder"/> and a few levels below it.</summary>
    internal static List<string> ScanExes(string folder, int maxDepth = 5)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = maxDepth > 0, MaxRecursionDepth = Math.Max(maxDepth, 0), IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        var names = new List<string>();
        foreach (var exe in Directory.EnumerateFiles(folder, "*.exe", options)
                     .OrderBy(f => f.Count(c => c == '\\'))) // shallower first
        {
            var rel = exe[folder.Length..];
            if (JunkFolder.IsMatch(Path.GetDirectoryName(rel) ?? "")) continue;
            var name = AutoSwitcher.NormalizeApp(exe);
            if (JunkExe.IsMatch(name) || names.Contains(name)) continue;
            names.Add(name);
            if (names.Count >= MaxExesPerGame) break;
        }
        return names;
    }

    // ---------- Apps open now ----------

    /// <summary>Windows-shell and background processes that own windows but are never what a profile is for.</summary>
    private static readonly HashSet<string> ShellProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "applicationframehost", "textinputhost", "shellexperiencehost", "startmenuexperiencehost", "searchhost", "searchapp",
        "lockapp", "svchost", "dwm", "sihost", "ctfmon", "taskhostw", "rundll32", "dllhost", "conhost", "widgets", "gamebar",
        "gamebarftserver", "nvidia overlay", "steamwebhelper", "systemsettingsbroker", "runtimebroker", "securityhealthsystray",
    };

    /// <summary>Apps with a visible, titled top-level window right now (not FlayKey Studio, not parts of Windows itself).</summary>
    public static List<AppChoice> OpenApps()
    {
        var titles = new Dictionary<uint, string>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || GetWindow(hwnd, GW_OWNER) != IntPtr.Zero) return true;
            if ((GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64() & WS_EX_TOOLWINDOW) != 0) return true;
            if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
            int len = GetWindowTextLength(hwnd);
            if (len == 0) return true;
            var sb = new StringBuilder(len + 1);
            GetWindowText(hwnd, sb, sb.Capacity);
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid != 0 && !titles.ContainsKey(pid)) titles[pid] = sb.ToString();
            return true;
        }, IntPtr.Zero);

        var own = (uint)Environment.ProcessId;
        var byName = new Dictionary<string, AppChoice>(StringComparer.OrdinalIgnoreCase);
        foreach (var (pid, title) in titles)
        {
            if (pid == own) continue;
            string name;
            try
            {
                using var p = Process.GetProcessById((int)pid);
                name = p.ProcessName.ToLowerInvariant();
            }
            catch (Exception)
            {
                continue; // exited
            }
            if (ShellProcesses.Contains(name) || byName.ContainsKey(name)) continue;
            byName[name] = new AppChoice(title, "Open now", [name]);
        }
        return byName.Values.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private const int GW_OWNER = 4, GWL_EXSTYLE = -20, DWMWA_CLOAKED = 14;
    private const long WS_EX_TOOLWINDOW = 0x80;

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
}
