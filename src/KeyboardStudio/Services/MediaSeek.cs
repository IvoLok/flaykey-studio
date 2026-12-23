using System.Runtime.InteropServices;
using Windows.Media.Control;

namespace KeyboardStudio.Services;

/// <summary>
/// Rewinds and fast-forwards what's playing (the knob's job), through Windows' media controls: the ones behind the
/// play button in the volume popup. A player has to allow it; the popup says so when it doesn't.
/// </summary>
internal static class MediaSeek
{
    private static readonly TimeSpan Step = TimeSpan.FromSeconds(5);
    /// <summary>Players report their position late: for this long after a jump, the next one counts from where that went.</summary>
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(2);

    private static GlobalSystemMediaTransportControlsSessionManager? _manager;
    private static int _clicks;
    private static bool _busy;
    private static (string App, string Title, TimeSpan Position, DateTime At)? _last;

    /// <summary>One click of the knob (UI thread). Clicks made while a jump is on its way are added up for the next one.</summary>
    public static async void Turn(int direction, Action<string> show)
    {
        _clicks += direction;
        if (_busy) return;
        _busy = true;
        try
        {
            while (_clicks != 0)
            {
                int clicks = _clicks;
                _clicks = 0;
                show(await Jump(clicks));
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            _manager = null; // asked for again next time
            show("Rewind / fast-forward: the player didn't answer");
        }
        finally
        {
            _clicks = 0;
            _busy = false;
        }
    }

    private static async Task<string> Jump(int clicks)
    {
        _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        if (_manager.GetCurrentSession() is not { } session) return "Nothing is playing";
        var info = session.GetPlaybackInfo();
        var line = session.GetTimelineProperties();
        if (info?.Controls is not { IsPlaybackPositionEnabled: true } || line is null || line.EndTime <= line.StartTime)
            return "This player doesn't allow rewind / fast-forward";

        string title = (await session.TryGetMediaPropertiesAsync())?.Title ?? "";
        var now = DateTime.UtcNow;
        bool playing = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        double rate = info.PlaybackRate ?? 1;
        var from = _last is { } last && last.App == session.SourceAppUserModelId && last.Title == title && now - last.At < Fresh
            ? Now(last.Position, last.At, now, playing, rate)
            : Now(line.Position, line.LastUpdatedTime.UtcDateTime, now, playing, rate);
        var to = Target(from, clicks, line.StartTime, line.EndTime);
        if (!await session.TryChangePlaybackPositionAsync(to.Ticks)) return "This player doesn't allow rewind / fast-forward";
        _last = (session.SourceAppUserModelId, title, to, now);
        return $"{(clicks < 0 ? "⏪" : "⏩")} {Clock(to - line.StartTime)} / {Clock(line.EndTime - line.StartTime)}";
    }

    /// <summary>Where the player is now, from where it was at <paramref name="at"/>.</summary>
    internal static TimeSpan Now(TimeSpan position, DateTime at, DateTime now, bool playing, double rate)
    {
        var passed = now - at;
        return playing && passed > TimeSpan.Zero && passed < TimeSpan.FromDays(1) ? position + passed * rate : position;
    }

    /// <summary>Five seconds per click, kept inside the song or video (and a second before its end, so it doesn't skip to the next).</summary>
    internal static TimeSpan Target(TimeSpan from, int clicks, TimeSpan start, TimeSpan end)
    {
        var to = from + Step * clicks;
        var latest = end - TimeSpan.FromSeconds(1);
        if (to > latest) to = latest;
        return to < start ? start : to;
    }

    private static string Clock(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
}
