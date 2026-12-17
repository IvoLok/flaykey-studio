using System.Globalization;
using System.IO;
using Sonix.Keyboard;

namespace KeyboardStudio.Services;

/// <summary>
/// Battery readings over time for one keyboard (devices\&lt;id&gt;-battery.csv: "time,percent"). A reading is kept when
/// the level changes or 10 minutes after the last kept one, for 30 days. Readings only exist while the keyboard is
/// in 2.4G mode and the app runs.
/// </summary>
public sealed class BatteryHistory
{
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(30);
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(10);

    private readonly string _file;
    private readonly List<(DateTime Time, int Percent)> _readings = new();
    private bool _loaded;

    public BatteryHistory(KeyboardModel model) => _file = Path.Combine(DeviceSettings.Folder, $"{model.Id}-battery.csv");

    public IReadOnlyList<(DateTime Time, int Percent)> Readings
    {
        get
        {
            Load();
            return _readings;
        }
    }

    public void Add(int percent, DateTime? at = null)
    {
        Load();
        var now = at ?? DateTime.Now;
        if (_readings.Count > 0 && _readings[^1].Percent == percent && now - _readings[^1].Time < Every) return;
        _readings.Add((now, percent));
        try
        {
            if (_readings[0].Time < now - KeepFor)
            {
                _readings.RemoveAll(r => r.Time < now - KeepFor);
                File.WriteAllLines(_file, _readings.Select(Line));
            }
            else
            {
                File.AppendAllLines(_file, [Line(_readings[^1])]);
            }
        }
        catch (IOException)
        {
            // History is a nicety; a locked or full disk must not disturb the battery check.
        }
    }

    private static string Line((DateTime Time, int Percent) r) => $"{r.Time.ToString("o", CultureInfo.InvariantCulture)},{r.Percent}";

    private void Load()
    {
        if (_loaded) return;
        _loaded = true;
        if (!File.Exists(_file)) return;
        try
        {
            foreach (var line in File.ReadLines(_file))
            {
                var parts = line.Split(',');
                if (parts.Length == 2
                    && DateTime.TryParse(parts[0], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t)
                    && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) && p is >= 0 and <= 100)
                    _readings.Add((t, p));
            }
            _readings.Sort((a, b) => a.Time.CompareTo(b.Time));
        }
        catch (IOException)
        {
        }
    }

    /// <summary>
    /// How long the battery should last at the rate it has drained since the last charge, or null while there isn't
    /// enough to go on (less than an hour of draining or less than 2% used, or it's charging).
    /// </summary>
    public static TimeSpan? Estimate(IReadOnlyList<(DateTime Time, int Percent)> readings)
    {
        if (readings.Count < 2) return null;
        // The current discharge: back from the newest reading until the level was lower before (a charge).
        int start = readings.Count - 1;
        while (start > 0 && readings[start - 1].Percent >= readings[start].Percent) start--;
        var run = readings.Skip(start).ToList();
        var span = run[^1].Time - run[0].Time;
        if (span < TimeSpan.FromHours(1) || run[0].Percent - run[^1].Percent < 2) return null;

        // Least-squares slope in percent per hour.
        double t0 = run[0].Time.Ticks;
        var xs = run.Select(r => (r.Time.Ticks - t0) / TimeSpan.TicksPerHour).ToArray();
        var ys = run.Select(r => (double)r.Percent).ToArray();
        double mx = xs.Average(), my = ys.Average();
        double sxx = xs.Sum(x => (x - mx) * (x - mx)), sxy = xs.Zip(ys).Sum(p => (p.First - mx) * (p.Second - my));
        if (sxx <= 0) return null;
        double slope = sxy / sxx;
        if (slope >= -0.01) return null;
        double hours = run[^1].Percent / -slope;
        return TimeSpan.FromHours(Math.Min(hours, 24 * 60));
    }

    /// <summary>"about 3 days", "about 14 h", "under an hour".</summary>
    public static string Describe(TimeSpan left) =>
        left.TotalHours < 1 ? "under an hour"
        : left.TotalHours < 48 ? $"about {Math.Round(left.TotalHours):0} h"
        : $"about {Math.Round(left.TotalDays):0} days";
}
