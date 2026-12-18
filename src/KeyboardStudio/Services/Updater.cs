using System.Diagnostics;
using System.IO;

namespace KeyboardStudio.Services;

/// <summary>
/// Updates the installed app from its source folder: quits, runs scripts\install.cmd (tests, build, install) in a
/// console window, then starts the installed copy again, the new one or, if the install failed, the old one.
/// install.cmd leaves source.txt next to the exe so the app knows where it was built from.
/// </summary>
public static class Updater
{
    public static string InstallDir { get; } =
        Environment.GetEnvironmentVariable("KBSTUDIO_INSTALL_DIR") is { Length: > 0 } d ? d
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "KeyboardStudio");

    public static string InstalledExe => Path.Combine(InstallDir, "KeyboardStudio.exe");

    /// <summary>The project folder (the one holding scripts\install.cmd), or null if it isn't known or is gone.</summary>
    public static string? SourceFolder
    {
        get
        {
            var candidates = new List<string?> { App.Settings.SourceFolder };
            try
            {
                var note = Path.Combine(InstallDir, "source.txt");
                if (File.Exists(note)) candidates.Insert(0, File.ReadAllText(note).Trim());
            }
            catch (IOException) { }
            return candidates.FirstOrDefault(IsSourceFolder);
        }
    }

    public static bool IsSourceFolder(string? folder) =>
        !string.IsNullOrWhiteSpace(folder) && File.Exists(Path.Combine(folder, "scripts", "install.cmd"))
        && Directory.Exists(Path.Combine(folder, "src", "KeyboardStudio"));

    /// <summary>
    /// Newest change to the app's code in <paramref name="folder"/> (C#, XAML, project and script files, not build output).
    /// </summary>
    public static DateTime NewestSource(string folder)
    {
        var newest = DateTime.MinValue;
        foreach (var dir in new[] { "src", "scripts" })
        {
            var root = Path.Combine(folder, dir);
            if (!Directory.Exists(root)) continue;
            foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                if (IsBuildOutput(f)) continue;
                var ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext is not (".cs" or ".xaml" or ".csproj" or ".cmd" or ".json" or ".ico" or ".xml")) continue;
                var t = File.GetLastWriteTime(f);
                if (t > newest) newest = t;
            }
        }
        return newest;
    }

    internal static bool IsBuildOutput(string path) =>
        path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
        || path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);

    /// <summary>When the installed copy was built, or null if it isn't installed.</summary>
    public static DateTime? InstalledAt => File.Exists(InstalledExe) ? File.GetLastWriteTime(InstalledExe) : null;

    /// <summary>The console script that waits for this process to end, installs, and starts the app again.</summary>
    internal static string Script(string sourceFolder, int pid, string exe) => $"""
        @echo off
        title Updating KeyGlow Studio
        echo Waiting for KeyGlow Studio to close...
        :wait
        tasklist /fi "PID eq {pid}" /nh 2>nul | find " {pid} " >nul && (ping -n 2 127.0.0.1 >nul & goto wait)
        call "{Path.Combine(sourceFolder, "scripts", "install.cmd")}"
        if errorlevel 1 (
            echo.
            echo The update wasn't installed ^(see above^). Your current version starts again.
            pause
            if exist "{exe}" start "" "{exe}"
            exit /b 1
        )
        echo Starting the new version...
        start "" "{exe}"
        ping -n 4 127.0.0.1 >nul
        """;

    /// <summary>Starts the update; the caller then quits the app. Throws if the console can't start.</summary>
    public static void Start(string sourceFolder)
    {
        var script = Path.Combine(Path.GetTempPath(), "KeyGlowStudio-update.cmd");
        File.WriteAllText(script, Script(sourceFolder, Environment.ProcessId, InstalledExe).Replace("\n", "\r\n").Replace("\r\r\n", "\r\n"));
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"\"{script}\"\"")
        {
            UseShellExecute = true,
            WorkingDirectory = sourceFolder,
        });
    }
}
