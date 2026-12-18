using System.IO;

namespace KeyboardStudio.Services.Live;

/// <summary>A Steam download in progress: the game's name and how far it is, 0..1.</summary>
public sealed record SteamDownload(string AppId, string Name, double Progress);

/// <summary>What one appmanifest_*.acf says about a game's update.</summary>
internal readonly record struct SteamAppState(string AppId, string Name, long Flags, long ToDownload, long Downloaded, long ToStage, long Staged)
{
    // Steam's EAppState flags.
    private const long UpdateRequired = 2, FullyInstalled = 4, UpdateRunning = 256, UpdatePaused = 512, Uninstalling = 2048,
                       Downloading = 1048576, Staging = 2097152, Committing = 4194304;

    /// <summary>Downloaded and unpacked so far, 0..1 (download and staging count by their size).</summary>
    public double Progress
    {
        get
        {
            long total = ToDownload + ToStage;
            return total <= 0 ? 0 : Math.Clamp((double)(Math.Min(Downloaded, ToDownload) + Math.Min(Staged, ToStage)) / total, 0, 1);
        }
    }

    public bool Paused => (Flags & UpdatePaused) != 0;

    /// <summary>Steam says it's working on this game's update right now.</summary>
    public bool Running => !Paused && (Flags & Uninstalling) == 0 && (Flags & (UpdateRunning | Downloading | Staging | Committing)) != 0;

    /// <summary>Nothing left to do: installed and up to date (a cancelled or stopped update still needs one).</summary>
    public bool Done => !Running && !Paused && (Flags & FullyInstalled) != 0 && (Flags & UpdateRequired) == 0;

    public static SteamAppState? Parse(string acf)
    {
        var id = GameFinder.AcfField(acf, "appid");
        if (id is null) return null;
        long L(string key) => long.TryParse(GameFinder.AcfField(acf, key), out var v) ? v : 0;
        var name = (GameFinder.AcfField(acf, "name") ?? id).Replace("™", "").Replace("®", "").Trim();
        return new(id, name, L("StateFlags"), L("BytesToDownload"), L("BytesDownloaded"), L("BytesToStage"), L("BytesStaged"));
    }
}

/// <summary>
/// Watches Steam's appmanifest files for a download in progress. Steam rewrites a game's manifest as its update
/// moves along, so only changed files are read again. Called from the live-lighting thread; <see cref="Poll"/> does
/// the work at most every two seconds.
/// </summary>
public sealed class SteamDownloads
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(2);
    /// <summary>A download whose byte count moved counts as running this long, even if Steam's flags don't say so.</summary>
    private static readonly TimeSpan MovingHold = TimeSpan.FromSeconds(20);

    private readonly Dictionary<string, (DateTime Written, SteamAppState State)> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _movedAt = new();
    private List<string> _folders = [];
    private DateTime _foldersNext = DateTime.MinValue, _next = DateTime.MinValue;

    /// <summary>The download being shown, or null.</summary>
    public SteamDownload? Current { get; private set; }

    /// <summary>Returns the name of a game whose download just finished (once), else null. Also updates <see cref="Current"/>.</summary>
    public string? Poll()
    {
        if (DateTime.Now < _next) return null;
        _next = DateTime.Now + Every;
        try
        {
            if (DateTime.Now >= _foldersNext)
            {
                _folders = GameFinder.SteamAppsFolders();
                _foldersNext = DateTime.Now.AddMinutes(1);
            }
            foreach (var folder in _folders)
            {
                foreach (var path in Directory.EnumerateFiles(folder, "appmanifest_*.acf"))
                {
                    DateTime written;
                    try { written = File.GetLastWriteTimeUtc(path); }
                    catch (IOException) { continue; }
                    if (_files.TryGetValue(path, out var old) && old.Written == written) continue;
                    string text;
                    try { text = File.ReadAllText(path); }
                    catch (IOException) { continue; } // Steam is writing it; next time
                    if (SteamAppState.Parse(text) is not { } state) continue;
                    if (_files.ContainsKey(path) && (old.State.Downloaded != state.Downloaded || old.State.Staged != state.Staged))
                        _movedAt[state.AppId] = DateTime.Now;
                    _files[path] = (written, state);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
        return Update(_files.Values.Select(f => f.State).ToList());
    }

    /// <summary>Picks the download to show from the manifests' states and reports one that finished. Pure apart from its own state (tests use it).</summary>
    internal string? Update(IReadOnlyList<SteamAppState> states)
    {
        bool Moving(SteamAppState s) => _movedAt.TryGetValue(s.AppId, out var at) && DateTime.Now - at < MovingHold;
        var active = states.Where(s => !s.Paused && s.ToDownload + s.ToStage > 0 && s.Progress < 1 && (s.Running || Moving(s)))
            .OrderByDescending(s => s.Running).ThenByDescending(s => _movedAt.GetValueOrDefault(s.AppId))
            .FirstOrDefault();

        string? finished = null;
        if (Current is { } shown && (active.AppId != shown.AppId))
        {
            var now = states.FirstOrDefault(s => s.AppId == shown.AppId);
            if (now.AppId is not null && now.Done) finished = shown.Name; // not when it was paused or removed
        }
        Current = active.AppId is null ? null : new SteamDownload(active.AppId, active.Name, active.Progress);
        return finished;
    }

    /// <summary>For tests: mark a game's byte count as just moved.</summary>
    internal void NoteMoved(string appId) => _movedAt[appId] = DateTime.Now;
}
