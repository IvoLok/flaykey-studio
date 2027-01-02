using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace KeyboardStudio.Services.Live;

/// <summary>A Steam download in progress: the game's name and how far it is, 0..1.</summary>
public sealed record SteamDownload(string AppId, string Name, double Progress);

/// <summary>What one appmanifest_*.acf says about a game's update.</summary>
internal readonly record struct SteamAppState(string AppId, string Name, long Flags, long ToDownload, long Downloaded, long ToStage, long Staged)
{
    // Steam's EAppState flags.
    private const long UpdateRequired = 2, FullyInstalled = 4, UpdateRunning = 256, UpdatePaused = 512, UpdateStarted = 1024, Uninstalling = 2048,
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
    public bool Running => !Paused && (Flags & Uninstalling) == 0 && (Flags & (UpdateRunning | UpdateStarted | Downloading | Staging | Committing)) != 0;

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
/// Watches Steam's appmanifest files for a download in progress. Steam writes a game's manifest when an update starts
/// and ends but not in between, so the progress comes from the update's files in steamapps\downloading\<appid>: Steam
/// creates them at full size as sparse files and fills them as data arrives, so the disk space they really use grows
/// with the download. Steam's content_log.txt says how much was really allocated at the start. Some games' files aren't
/// sparse and take their full space at once; there the data really written to each file counts. <see cref="Poll"/> is
/// called from the live-lighting thread and only starts the work, which runs in the background: a big game has
/// thousands of files and looking at them takes up to a second.
/// </summary>
public sealed class SteamDownloads
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(2), MaxEvery = TimeSpan.FromSeconds(10);
    /// <summary>A download whose byte count moved counts as running this long, even if Steam's flags don't say so.</summary>
    private static readonly TimeSpan MovingHold = TimeSpan.FromSeconds(20);

    private readonly Dictionary<string, (DateTime Written, SteamAppState State)> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _movedAt = new();
    private readonly Dictionary<string, (long Used, double Fill)> _disk = new();
    private readonly Dictionary<string, (long TotalMb, long SparseMb)> _prealloc = new();
    private readonly Dictionary<string, (string Name, DateTime Since)> _ending = new();
    private static readonly TimeSpan EndingWatch = TimeSpan.FromMinutes(15);
    private List<string> _folders = [];
    private DateTime _foldersNext = DateTime.MinValue, _next = DateTime.MinValue;
    private Task<(string? Finished, TimeSpan Took)>? _scan;
    private volatile SteamDownload? _current;

    /// <summary>The download being shown, or null.</summary>
    public SteamDownload? Current { get => _current; private set => _current = value; }

    /// <summary>Returns the name of a game whose download just finished (once), else null. Also updates <see cref="Current"/>.</summary>
    public string? Poll()
    {
        if (_scan is { } scan)
        {
            if (!scan.IsCompleted) return null;
            _scan = null;
            if (scan.IsFaulted)
            {
                LiveLog.Write($"Steam download check failed: {scan.Exception?.GetBaseException().Message}");
                _next = DateTime.Now + MaxEvery;
                return null;
            }
            // A slow look (many files, a busy disk) is repeated less often.
            _next = DateTime.Now + TimeSpan.FromSeconds(Math.Clamp(scan.Result.Took.TotalSeconds * 10, Every.TotalSeconds, MaxEvery.TotalSeconds));
            return scan.Result.Finished;
        }
        if (DateTime.Now < _next) return null;
        _scan = Task.Run(() =>
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var finished = Scan();
            return (finished, watch.Elapsed);
        });
        return null;
    }

    /// <summary>One look at the manifests and the download folders. Only one runs at a time.</summary>
    private string? Scan()
    {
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
            // While an update runs, follow its files on disk.
            foreach (var (path, (_, state)) in _files)
            {
                if (!state.Running) { _disk.Remove(state.AppId); _prealloc.Remove(state.AppId); continue; }
                var dir = Path.Combine(Path.GetDirectoryName(path)!, "downloading", state.AppId);
                if (!Directory.Exists(dir)) continue;
                if (Preallocated(path, state.AppId) is { } pre) _prealloc[state.AppId] = pre;
                var p = _prealloc.TryGetValue(state.AppId, out var pp) ? pp : ((long TotalMb, long SparseMb)?)null;
                bool sparse = p is { SparseMb: > 0 };
                long used = 0, logical = 0;
                foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    long length = 0;
                    try { length = new FileInfo(file).Length; } catch (IOException) { }
                    logical += length;
                    used += sparse ? AllocatedSize(file) : WrittenSize(file, length) ?? AllocatedSize(file);
                }
                double fill = DiskFill(used, logical, p?.TotalMb, p?.SparseMb);
                if (!_disk.TryGetValue(state.AppId, out var last) || last.Used != used) _movedAt[state.AppId] = DateTime.Now;
                _disk[state.AppId] = (used, fill);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
        return Update(_files.Values.Select(f => f.State).ToList());
    }

    /// <summary>
    /// How full a download folder is: the space used beyond what was allocated at the start, out of the sparse part.
    /// Without a sparse part (or Steam's numbers), what was written out of the files' full size.
    /// </summary>
    internal static double DiskFill(long used, long logical, long? preallocMb, long? sparseMb)
    {
        if (preallocMb is > 0 && sparseMb is > 0)
        {
            double start = (preallocMb.Value - sparseMb.Value) * 1048576.0;
            return Math.Clamp((used - start) / (sparseMb.Value * 1048576.0), 0, 1);
        }
        return logical <= 0 ? 0 : Math.Clamp((double)used / logical, 0, 1);
    }

    private static readonly Regex PreallocLine = new(@"AppID (\d+) preallocated \d+ files \((\d+) MB(?:, (\d+) MB as sparse files)?\)");

    /// <summary>The last "preallocated" line for <paramref name="appId"/> in a piece of content_log.txt; 0 MB sparse when it names none.</summary>
    internal static (long TotalMb, long SparseMb)? ParsePreallocated(string log, string appId)
    {
        (long, long)? found = null;
        foreach (Match m in PreallocLine.Matches(log))
            if (m.Groups[1].Value == appId) found = (long.Parse(m.Groups[2].Value), m.Groups[3].Success ? long.Parse(m.Groups[3].Value) : 0);
        return found;
    }

    /// <summary>Reads the end of Steam's content_log.txt (next to steamapps of the main Steam folder).</summary>
    private (long, long)? Preallocated(string manifestPath, string appId)
    {
        foreach (var folder in _folders)
        {
            var log = Path.Combine(Path.GetDirectoryName(folder)!, "logs", "content_log.txt");
            if (!File.Exists(log)) continue;
            try
            {
                using var s = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                s.Seek(Math.Max(0, s.Length - 512 * 1024), SeekOrigin.Begin);
                using var r = new StreamReader(s);
                if (ParsePreallocated(r.ReadToEnd(), appId) is { } p) return p;
            }
            catch (IOException) { }
        }
        return null;
    }

    private static long AllocatedSize(string file)
    {
        uint low = GetCompressedFileSizeW(file, out uint high);
        if (low == 0xFFFFFFFF && Marshal.GetLastWin32Error() != 0) return 0;
        return ((long)high << 32) | low;
    }

    /// <summary>
    /// How much of a file holds written data, or null if Windows can't say. Opened for its attributes only: that takes no
    /// part in file sharing, so it can't get in Steam's way.
    /// </summary>
    internal static long? WrittenSize(string file, long length)
    {
        if (length == 0) return 0;
        using var handle = CreateFileW(file, FileReadAttributes, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero, FileMode.Open, 0, IntPtr.Zero);
        if (handle.IsInvalid) return null;
        // FILE_REGION_OUTPUT: flags, total count, count, reserved (4 bytes each), then regions of offset, length (8 each), usage, reserved (4 each).
        var data = new byte[16 + 24 * 16];
        if (!DeviceIoControl(handle, FsctlQueryFileRegions, IntPtr.Zero, 0, data, data.Length, out int got, IntPtr.Zero) || got < 16) return null;
        long written = 0;
        int count = BitConverter.ToInt32(data, 8);
        for (int i = 0, at = 16; i < count && at + 24 <= got; i++, at += 24)
            if ((BitConverter.ToUInt32(data, at + 16) & ValidData) != 0) written += BitConverter.ToInt64(data, at + 8);
        return Math.Min(written, length);
    }

    private const uint FileReadAttributes = 0x80, FsctlQueryFileRegions = 0x90284, ValidData = 1;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetCompressedFileSizeW(string path, out uint high);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share, IntPtr security, FileMode mode, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, IntPtr input, int inputSize, byte[] output, int outputSize, out int returned, IntPtr overlapped);

    /// <summary>Picks the download to show from the manifests' states and reports one that finished. Pure apart from its own state (tests use it).</summary>
    internal string? Update(IReadOnlyList<SteamAppState> states)
    {
        bool Moving(SteamAppState s) => _movedAt.TryGetValue(s.AppId, out var at) && DateTime.Now - at < MovingHold;
        double Fill(SteamAppState s) => Math.Max(s.Progress, _disk.TryGetValue(s.AppId, out var d) ? d.Fill : 0);
        // A download followed on disk counts only while its files grow (Steam doesn't write the manifest when paused).
        bool Going(SteamAppState s) => _disk.ContainsKey(s.AppId) ? Moving(s) : s.Running || Moving(s);
        var active = states.Where(s => !s.Paused && s.ToDownload + s.ToStage > 0 && Fill(s) < 1 && Going(s))
            .OrderByDescending(s => s.Running).ThenByDescending(s => _movedAt.GetValueOrDefault(s.AppId))
            .FirstOrDefault();

        // A download that stopped showing is watched for a while: Steam may mark it installed only after unpacking.
        if (Current is { } shown && active.AppId != shown.AppId) _ending[shown.AppId] = (shown.Name, DateTime.Now);
        string? finished = null;
        foreach (var (id, (name, since)) in _ending.ToList())
        {
            var now = states.FirstOrDefault(s => s.AppId == id);
            if (now.AppId is not null && now.Done)
            {
                finished = name; // not when it was paused or removed
                _ending.Remove(id);
            }
            else if (now.AppId is null || now.Paused || id == active.AppId || DateTime.Now - since > EndingWatch) _ending.Remove(id);
        }
        Current = active.AppId is null ? null : new SteamDownload(active.AppId, active.Name, Fill(active));
        return finished;
    }

    /// <summary>For tests: mark a game's byte count as just moved.</summary>
    internal void NoteMoved(string appId) => _movedAt[appId] = DateTime.Now;

    /// <summary>For tests: what the download folder of a game shows.</summary>
    internal void NoteDisk(string appId, double fill) { _disk[appId] = (1, fill); _movedAt[appId] = DateTime.Now; }
}
