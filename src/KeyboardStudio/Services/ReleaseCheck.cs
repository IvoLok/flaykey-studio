using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Threading;

namespace KeyboardStudio.Services;

/// <summary>
/// Asks GitHub about once a day whether a newer release is out (Settings → Updates turns it off). It only tells the
/// user and opens the release page: nothing is downloaded or installed by itself.
/// </summary>
public static class ReleaseCheck
{
    private const string Api = "https://api.github.com/repos/IvoLok/flaykey-studio/releases/latest";
    private const string Page = "https://github.com/IvoLok/flaykey-studio/releases/latest";
    private static readonly TimeSpan Every = TimeSpan.FromHours(24);

    private static DispatcherTimer? _timer;
    private static Task<bool>? _running;

    /// <summary>Raised on the UI thread after a check, or when checking is turned on or off.</summary>
    public static event Action? Changed;

    public static Version Current { get; } = Normalize(typeof(ReleaseCheck).Assembly.GetName().Version ?? new Version(0, 0));

    /// <summary>The newer version to tell the user about, or null.</summary>
    public static Version? Available =>
        App.Settings.CheckForUpdates && Parse(App.Settings.LatestVersion) is { } v && v > Current ? v : null;

    /// <summary>First check shortly after the start, then a look every hour whether a day has passed (also after sleep).</summary>
    public static void Start()
    {
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _timer.Tick += async (_, _) =>
        {
            _timer.Interval = TimeSpan.FromHours(1);
            if (App.Settings.CheckForUpdates && IsDue(App.Settings.LastUpdateCheck, DateTime.UtcNow)) await CheckAsync();
        };
        _timer.Start();
    }

    /// <summary>Asks GitHub now. False if it couldn't be reached; the hourly look then tries again.</summary>
    public static async Task<bool> CheckAsync()
    {
        var run = _running ??= AskAsync();
        try { return await run; }
        finally { _running = null; }
    }

    private static async Task<bool> AskAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("FlayKeyStudio"); // GitHub refuses requests without one
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            if (LatestFrom(await http.GetStringAsync(Api)) is not { } latest) return false;
            App.Settings.LatestVersion = latest.ToString();
            App.Settings.LastUpdateCheck = DateTime.UtcNow;
            App.Settings.Save();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
        Changed?.Invoke();
        return true;
    }

    public static void SetEnabled(bool on)
    {
        App.Settings.CheckForUpdates = on;
        App.Settings.Save();
        Changed?.Invoke();
    }

    public static void OpenPage()
    {
        try { Process.Start(new ProcessStartInfo(Page) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { } // no browser set
    }

    /// <summary>Due when never checked, a day has passed, or the clock was set back.</summary>
    internal static bool IsDue(DateTime? last, DateTime now) => last is not { } l || now - l >= Every || l > now;

    /// <summary>The version in GitHub's answer, or null if it isn't one we understand.</summary>
    internal static Version? LatestFrom(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("tag_name", out var tag)
                && tag.ValueKind == JsonValueKind.String ? Parse(tag.GetString()) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>"v1.4", "1.4" and "1.4.0" are all 1.4.0.</summary>
    internal static Version? Parse(string? text) =>
        Version.TryParse(text?.Trim().TrimStart('v', 'V'), out var v) ? Normalize(v) : null;

    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));
}
