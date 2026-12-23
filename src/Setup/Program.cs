using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Win32;

namespace KeyboardStudioSetup;

/// <summary>
/// Installs FlayKey Studio for the current user, without admin rights, like scripts\install.cmd does from source:
/// the program in %LOCALAPPDATA%\Programs\KeyboardStudio, a Start menu shortcut, an entry under Settings > Apps
/// (with this setup copied there as Uninstall.exe), and "start with Windows" moved to the installed copy if it was on.
/// Settings stay in %LOCALAPPDATA%\KeyboardStudio, also when uninstalling.
/// Arguments: --uninstall, --quiet (no windows; for scripts and tests).
/// For trying it out, KBSTUDIO_INSTALL_DIR, KBSTUDIO_MENU_DIR, KBSTUDIO_UNINSTALL_KEY and KBSTUDIO_NO_AUTOSTART=1
/// move or skip what it touches.
/// </summary>
internal static class Program
{
    private const string AppName = "FlayKey Studio";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "KeyboardStudio"; // the name the app's own "Start with Windows" uses

    private static string InstallDir => Env("KBSTUDIO_INSTALL_DIR",
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "KeyboardStudio"));
    private static string MenuDir => Env("KBSTUDIO_MENU_DIR", Environment.GetFolderPath(Environment.SpecialFolder.Programs));
    private static string UninstallKey => Env("KBSTUDIO_UNINSTALL_KEY", @"Software\Microsoft\Windows\CurrentVersion\Uninstall\KeyboardStudio");
    private static bool TouchAutostart => Environment.GetEnvironmentVariable("KBSTUDIO_NO_AUTOSTART") != "1";
    private static string AppExe => Path.Combine(InstallDir, "FlayKeyStudio.exe");
    /// <summary>The program's earlier names (up to 1.0, up to 1.2); removed when installing over them.</summary>
    private static string[] OldExes => new[] { "KeyboardStudio.exe", "KeyGlowStudio.exe" }.Select(n => Path.Combine(InstallDir, n)).ToArray();
    private static string UninstallExe => Path.Combine(InstallDir, "Uninstall.exe");
    private static string Shortcut => Path.Combine(MenuDir, AppName + ".lnk");
    /// <summary>The shortcut's earlier names.</summary>
    private static string[] OldShortcuts => new[] { "Keyboard Studio.lnk", "KeyGlow Studio.lnk" }.Select(n => Path.Combine(MenuDir, n)).ToArray();

    private static string LicenseFile => Path.Combine(InstallDir, "LICENSE.txt");
    private static string SelfPath => Application.ExecutablePath;

    private static string Env(string name, string fallback) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : fallback;

    [STAThread]
    private static int Main(string[] args)
    {
        bool quiet = args.Contains("--quiet");
        bool uninstall = args.Contains("--uninstall");
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        try
        {
            if (uninstall) return Uninstall(quiet);
            if (quiet) { Install(); return 0; }
            Application.Run(new SetupForm());
            return 0;
        }
        catch (Exception ex)
        {
            if (!quiet) MessageBox.Show(ex.Message, AppName + " Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            else Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    internal static bool IsInstalled => File.Exists(AppExe);

    /// <summary>The installed copy, if it's running (the setup can't replace or remove a running program).</summary>
    private static void FailIfRunning()
    {
        foreach (var p in new[] { "FlayKeyStudio", "KeyGlowStudio", "KeyboardStudio" }.SelectMany(Process.GetProcessesByName))
        {
            string? path = null;
            try { path = p.MainModule?.FileName; } catch { }
            if (path is not null && (string.Equals(Path.GetFullPath(path), Path.GetFullPath(AppExe), StringComparison.OrdinalIgnoreCase)
                                     || OldExes.Any(o => string.Equals(Path.GetFullPath(path), Path.GetFullPath(o), StringComparison.OrdinalIgnoreCase))))
                throw new InvalidOperationException(
                    "FlayKey Studio is running. Quit it from its tray icon (right-click, Exit), then try again.");
        }
    }

    /// <summary>Installs or updates. Returns the installed version.</summary>
    internal static string Install()
    {
        FailIfRunning();
        Directory.CreateDirectory(InstallDir);

        // The program: written next to its place first, so a failed copy never leaves half a program behind.
        using (var src = Assembly.GetExecutingAssembly().GetManifestResourceStream("FlayKeyStudio.exe")
                         ?? throw new InvalidOperationException("This setup doesn't contain the program. Build it with scripts\\make-setup.cmd."))
        {
            string tmp = AppExe + ".new";
            using (var dst = File.Create(tmp)) src.CopyTo(dst);
            if (File.Exists(AppExe)) File.Delete(AppExe);
            File.Move(tmp, AppExe);
            foreach (var old in OldExes) if (File.Exists(old)) File.Delete(old);
        }

        // The MIT license (donglover69's and IvoLok's copyright notice) goes with every copy of the program, and so do
        // the licenses of what it includes (icons, .NET).
        using (var lic = Assembly.GetExecutingAssembly().GetManifestResourceStream("LICENSE.txt"))
        using (var others = Assembly.GetExecutingAssembly().GetManifestResourceStream("THIRD-PARTY-NOTICES.txt"))
        using (var dst = File.Create(LicenseFile))
        {
            lic?.CopyTo(dst);
            dst.Write(new byte[] { 13, 10, 13, 10 }, 0, 4);
            others?.CopyTo(dst);
        }

        // This setup, kept as the uninstaller (unless it's already running from there).
        string self = SelfPath;
        if (!string.Equals(Path.GetFullPath(self), Path.GetFullPath(UninstallExe), StringComparison.OrdinalIgnoreCase))
            File.Copy(self, UninstallExe, overwrite: true);

        // Start menu shortcut.
        Directory.CreateDirectory(MenuDir);
        foreach (var old in OldShortcuts) if (File.Exists(old)) File.Delete(old);
        var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Windows Script Host isn't available to make the Start menu shortcut.");
        dynamic shell = Activator.CreateInstance(shellType)!;
        dynamic link = shell.CreateShortcut(Shortcut);
        link.TargetPath = AppExe;
        link.WorkingDirectory = InstallDir;
        link.Description = AppName;
        link.Save();

        // Settings > Apps entry.
        string version = FileVersionInfo.GetVersionInfo(AppExe).ProductVersion?.Split('+')[0] ?? "";
        using (var key = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            key.SetValue("DisplayName", AppName);
            key.SetValue("DisplayVersion", version);
            key.SetValue("DisplayIcon", AppExe);
            key.SetValue("InstallLocation", InstallDir);
            key.SetValue("UninstallString", $"\"{UninstallExe}\" --uninstall");
            key.SetValue("QuietUninstallString", $"\"{UninstallExe}\" --uninstall --quiet");
            key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            key.SetValue("EstimatedSize", (int)((new FileInfo(AppExe).Length + new FileInfo(UninstallExe).Length) / 1024), RegistryValueKind.DWord);
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }

        // If FlayKey Studio already starts with Windows (from another copy), start the installed one instead.
        if (TouchAutostart)
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (run?.GetValue(RunValue) is string)
                run.SetValue(RunValue, $"\"{AppExe}\" --minimized");
        }
        return version;
    }

    private static int Uninstall(bool quiet)
    {
        if (!quiet && MessageBox.Show(
                "Remove FlayKey Studio from this PC?\n\nYour settings, profiles and backups stay in " +
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KeyboardStudio") +
                ", so a reinstall picks them up again.",
                AppName, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
            return 1;

        FailIfRunning();
        if (TouchAutostart)
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (run?.GetValue(RunValue) is string v && (v.IndexOf(AppExe, StringComparison.OrdinalIgnoreCase) >= 0 || OldExes.Any(o => v.IndexOf(o, StringComparison.OrdinalIgnoreCase) >= 0)))
                run.DeleteValue(RunValue);
        }
        if (File.Exists(Shortcut)) File.Delete(Shortcut);
        foreach (var old in OldShortcuts) if (File.Exists(old)) File.Delete(old);
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
        if (File.Exists(AppExe)) File.Delete(AppExe);
        foreach (var old in OldExes) if (File.Exists(old)) File.Delete(old);
        if (File.Exists(LicenseFile)) File.Delete(LicenseFile);

        // This uninstaller can't delete itself while it runs: a hidden command removes the folder once it has exited.
        bool runningFromInstallDir = string.Equals(Path.GetDirectoryName(Path.GetFullPath(SelfPath)),
            Path.GetFullPath(InstallDir), StringComparison.OrdinalIgnoreCase);
        if (runningFromInstallDir)
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping 127.0.0.1 -n 3 >nul & rmdir /s /q \"{InstallDir}\"")
            { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
        else if (Directory.Exists(InstallDir))
            Directory.Delete(InstallDir, recursive: true);

        if (!quiet) MessageBox.Show("FlayKey Studio was removed.", AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
        return 0;
    }

    internal static void StartApp() =>
        Process.Start(new ProcessStartInfo(AppExe) { UseShellExecute = true, WorkingDirectory = InstallDir });

    internal static string Where => InstallDir;
}

/// <summary>The setup window: what it does, Install, and "start it when done".</summary>
internal sealed class SetupForm : Form
{
    private readonly Label _status = new() { AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    private readonly CheckBox _start = new() { Text = "Start FlayKey Studio when done", Checked = true, AutoSize = true };
    private readonly Button _install = new() { AutoSize = true, Padding = new Padding(10, 2, 10, 2) };
    private readonly Button _close = new() { Text = "Cancel", AutoSize = true, Padding = new Padding(10, 2, 10, 2), DialogResult = DialogResult.Cancel };

    public SetupForm()
    {
        bool update = Program.IsInstalled;
        Text = "FlayKey Studio Setup";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9.5f);
        ClientSize = new Size(540, 290);
        Padding = new Padding(24, 20, 24, 16);

        var title = new Label { Text = update ? "Update FlayKey Studio" : "Install FlayKey Studio", Font = new Font("Segoe UI Semibold", 15f), AutoSize = true };
        var text = new Label
        {
            AutoSize = false, Height = 130, Dock = DockStyle.Top,
            Text = (update ? "Replaces the installed copy with this version. " : "Installs FlayKey Studio for your Windows account, with a Start menu shortcut. ") +
                   "No admin rights are needed.\n\nInstalls to: " + Program.Where +
                   "\nYour settings, profiles and backups are kept. Nothing is sent to the keyboard.",
        };
        _install.Text = update ? "Update" : "Install";
        _install.Click += (_, _) => DoInstall();
        _close.Click += (_, _) => Close();
        AcceptButton = _install;
        CancelButton = _close;

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        buttons.Controls.Add(_close);
        buttons.Controls.Add(_install);
        var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 30, ColumnCount = 1 };
        bottom.Controls.Add(_status);

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        top.Controls.Add(title);
        Controls.Add(_start);
        _start.Dock = DockStyle.Top;
        Controls.Add(text);
        Controls.Add(top);
        Controls.Add(bottom);
        Controls.Add(buttons);
        text.Margin = new Padding(0, 8, 0, 0);
    }

    private void DoInstall()
    {
        _install.Enabled = false;
        _status.Text = "Installing…";
        Refresh();
        try
        {
            string version = Program.Install();
            _status.Text = $"FlayKey Studio {version} is installed.";
            if (_start.Checked) Program.StartApp();
            _install.Visible = false;
            _start.Enabled = false;
            _close.Text = "Close";
            _close.DialogResult = DialogResult.OK;
            _close.Focus();
        }
        catch (Exception ex)
        {
            _status.Text = "";
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _install.Enabled = true;
        }
    }
}
