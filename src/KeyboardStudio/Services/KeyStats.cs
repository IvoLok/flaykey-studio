using System.IO;
using System.Text.Json;

namespace KeyboardStudio.Services;

/// <summary>
/// Key-press counts per key and day for the Typing stats page: only how often each key went down, never which keys
/// came in which order, so nothing you typed can be read back from it. Kept in typing-stats.json in the data folder,
/// on this PC only. Counting runs only while <see cref="AppSettings.CountKeys"/> is on.
/// </summary>
public static class KeyStats
{
    /// <summary>Day ("2026-12-19") → HID key code → presses.</summary>
    private static Dictionary<string, Dictionary<int, int>>? _days;
    private static bool _dirty;
    private static readonly object Lock = new();

    /// <summary>Goes up with every counted press and when the counts are cleared, so the page knows when to redraw.</summary>
    public static int Version => Volatile.Read(ref _version);
    private static int _version;

    private static string FilePath => Path.Combine(AppSettings.Folder, "typing-stats.json");

    internal static string DayKey(DateTime day) => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static Dictionary<string, Dictionary<int, int>> Days()
    {
        if (_days is not null) return _days;
        try
        {
            if (File.Exists(FilePath))
                _days = JsonSerializer.Deserialize<Dictionary<string, Dictionary<int, int>>>(File.ReadAllText(FilePath));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // A damaged file starts the counts over rather than stopping the app.
        }
        return _days ??= new();
    }

    public static void Add(int code, DateTime when)
    {
        lock (Lock)
        {
            var days = Days();
            string key = DayKey(when);
            if (!days.TryGetValue(key, out var counts)) days[key] = counts = new();
            counts[code] = counts.GetValueOrDefault(code) + 1;
            _version++;
            _dirty = true;
        }
    }

    /// <summary>Presses per key over the last <paramref name="days"/> days including today (null: all of them).</summary>
    public static Dictionary<int, int> Totals(int? days, DateTime today)
    {
        lock (Lock)
        {
            var from = days is int n ? DayKey(today.Date.AddDays(1 - n)) : "";
            var result = new Dictionary<int, int>();
            foreach (var (day, counts) in Days())
            {
                if (string.CompareOrdinal(day, from) < 0) continue;
                foreach (var (code, count) in counts) result[code] = result.GetValueOrDefault(code) + count;
            }
            return result;
        }
    }

    /// <summary>Presses per day over the same range, oldest first.</summary>
    public static List<(string Day, int Presses)> PerDay(int? days, DateTime today)
    {
        lock (Lock)
        {
            var from = days is int n ? DayKey(today.Date.AddDays(1 - n)) : "";
            return Days().Where(kv => string.CompareOrdinal(kv.Key, from) >= 0)
                .Select(kv => (kv.Key, kv.Value.Values.Sum())).OrderBy(d => d.Key, StringComparer.Ordinal).ToList();
        }
    }

    /// <summary>Writes the counts if they changed (once a minute and when the app closes).</summary>
    public static void Save()
    {
        string json;
        lock (Lock)
        {
            if (!_dirty || _days is null) return;
            json = JsonSerializer.Serialize(_days);
            _dirty = false;
        }
        try
        {
            Directory.CreateDirectory(AppSettings.Folder);
            File.WriteAllText(FilePath, json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            lock (Lock) _dirty = true;
        }
    }

    public static void Clear()
    {
        lock (Lock)
        {
            _version++;
            _days = new();
            _dirty = false;
        }
        try
        {
            File.Delete(FilePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>For the tests: forget what's loaded without touching the file.</summary>
    internal static void ResetForTests() { lock (Lock) { _days = new(); _dirty = false; } }
}
