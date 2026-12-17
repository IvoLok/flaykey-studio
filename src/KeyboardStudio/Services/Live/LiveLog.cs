using System.IO;

namespace KeyboardStudio.Services.Live;

/// <summary>
/// A small text log of live-lighting hiccups (slow frames, lost connection, errors) in the app's data folder, so
/// freezes can be traced. Only problems and state changes are written, never every frame; it rolls over at 256 KB.
/// </summary>
internal static class LiveLog
{
    private static readonly object Gate = new();
    public static string File { get; } = Path.Combine(AppSettings.Folder, "live-lighting.log");

    public static void Write(string line)
    {
        try
        {
            lock (Gate)
            {
                var info = new FileInfo(File);
                if (info.Exists && info.Length > 256 * 1024) System.IO.File.Move(File, File + ".old", overwrite: true);
                System.IO.File.AppendAllText(File, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {line}{Environment.NewLine}");
            }
        }
        catch (IOException)
        {
            // Logging must never disturb the lighting.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
