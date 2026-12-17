using System.IO;
using System.Text.Json;
using Sonix.Keyboard;

namespace KeyboardStudio.Services;

/// <summary>One saved copy of what was on the keyboard right before a write changed it.</summary>
public sealed class Backup
{
    public DateTime Time { get; set; }
    /// <summary>What replaced it, e.g. "Key remaps saved" or "Profile: Gaming".</summary>
    public string Reason { get; set; } = "";
    /// <summary>The sections that write changed.</summary>
    public List<SetupSection> Changed { get; set; } = new();
    /// <summary>Everything the app knew to be on the keyboard before the write.</summary>
    public KeyboardSetup Setup { get; set; } = new();

    [System.Text.Json.Serialization.JsonIgnore]
    public string File { get; set; } = "";
}

/// <summary>
/// Automatic backups of a keyboard's configuration, one JSON file each in devices\&lt;model&gt;-backups\.
/// A backup is made after every successful write that changed something, holding the state from before it.
/// </summary>
public sealed class BackupStore
{
    public const int Keep = 50;

    /// <summary>Live lighting edits send a command per slider step; within this window they share one backup.</summary>
    private static readonly TimeSpan Coalesce = TimeSpan.FromSeconds(90);

    private readonly string _folder;

    public BackupStore(KeyboardModel model)
    {
        _folder = Path.Combine(DeviceSettings.Folder, $"{model.Id}-backups");
    }

    public static event Action? Changed;

    public List<Backup> List()
    {
        var result = new List<Backup>();
        if (!Directory.Exists(_folder)) return result;
        foreach (var file in Directory.EnumerateFiles(_folder, "*.json"))
        {
            try
            {
                var b = JsonSerializer.Deserialize<Backup>(System.IO.File.ReadAllText(file), KeyboardSetup.Json);
                if (b?.Setup is null) continue;
                b.File = file;
                result.Add(b);
            }
            catch (Exception)
            {
                // A damaged backup is skipped, never fatal.
            }
        }
        return result.OrderByDescending(b => b.Time).ToList();
    }

    /// <summary>
    /// Keeps <paramref name="before"/> if the write that produced <paramref name="after"/> changed a section whose old
    /// value is known. Returns true if a backup was written.
    /// </summary>
    public bool Record(KeyboardSetup before, KeyboardSetup after, IReadOnlyCollection<SetupSection> written, string reason)
    {
        var changed = written.Where(s => before.Has(s) && before.Fingerprint(s) != after.Fingerprint(s)).ToList();
        if (changed.Count == 0) return false;

        var newest = List().FirstOrDefault();
        if (newest is not null && DateTime.Now - newest.Time < Coalesce && newest.Reason == reason && newest.Changed.SequenceEqual(changed))
            return false; // the earlier backup already holds the state from before this run of edits

        try
        {
            Directory.CreateDirectory(_folder);
            var b = new Backup { Time = DateTime.Now, Reason = reason, Changed = changed, Setup = before.Clone() };
            var path = Path.Combine(_folder, $"{b.Time:yyyyMMdd-HHmmss-fff}.json");
            System.IO.File.WriteAllText(path, JsonSerializer.Serialize(b, KeyboardSetup.Json));
            foreach (var old in List().Skip(Keep)) System.IO.File.Delete(old.File);
        }
        catch (IOException)
        {
            return false; // a full disk must not fail the write that already happened
        }
        Changed?.Invoke();
        return true;
    }

    public void Delete(Backup b)
    {
        try { System.IO.File.Delete(b.File); } catch (IOException) { }
        Changed?.Invoke();
    }
}
