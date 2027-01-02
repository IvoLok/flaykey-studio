using System.IO;
using KeyboardStudio.Services;
using KeyboardStudio.Services.Live;
using Sonix.Keyboard;
using Sonix.Keyboard.Layout;

namespace KeyboardStudio.Tests;

/// <summary>The app's own logic: setup files, backups, profiles' app names and the music visualizer. Runs on a temporary data folder.</summary>
internal static class AppTests
{
    public static IEnumerable<(string Name, Action Run)> All() =>
    [
        ("new versions: tags, junk answers and the daily check", NewVersions),
        ("remaps: the F108 Pro's own Fn keys are kept free", FnFixedKeys),
        ("volume lights: colors, app colors and flashes", VolumeLights),
        ("setup file: export and import round trip", SetupRoundTrip),
        ("setup file: refuses keys this keyboard doesn't have", SetupStrictKeys),
        ("setup file: refuses another keyboard's setup", SetupOtherModel),
        ("setup file: refuses junk and newer versions", SetupJunk),
        ("setup validation: catches out-of-range values", SetupValidation),
        ("backups: only when a known section changes", BackupWhenChanged),
        ("backups: a run of edits shares one backup", BackupCoalesce),
        ("macro file: export and import round trip", MacroFileRoundTrip),
        ("macro file: refuses bad values and junk", MacroFileRejects),
        ("macro file: import must fit the keyboard", MacroFileFits),
        ("battery: time left from the drain since the last charge", BatteryEstimate),
        ("battery: history keeps changes and a reading every 10 min", BatteryHistoryFile),
        ("screen: scrolling banner stays within frame and timing limits", BannerScroll),
        ("screen: still banner fits its text on screen", BannerStill),
        ("screen: slideshow holds each picture and cuts what doesn't fit", Slideshow),
        ("live: CPU load meter fills with the load", CpuMeterFill),
        ("live: number-pad meters and GPU use", StatsPadMeters),
        ("live: typing effects and screen colors", TypingEffects),
        ("hwinfo: setup, sensor choice and warnings", HwInfoSensors),
        ("wow: keybinds from the bindings file", WowKeybinds),
        ("live: away and night dimming", AwayAndNight),
        ("live: effect hotkeys", EffectHotkeyCycle),
        ("live: discord voice meter, typing stats", DiscordVoiceAndStats),
        ("alerts: the copy flash blinks twice on a dimmed keyboard, then fades back", CopyFlash),
        ("alerts: held modifiers pick the right shortcuts", ShortcutGroups),
        ("alerts: language switch keys follow the Windows setting", LanguageKeys),
        ("alerts: app colors and old settings files", AlertSettings),
        ("profiles: app names are normalized", AppNames),
        ("profiles: Steam and Epic manifests are read", GameManifests),
        ("profiles: a game's programs skip installers and crash tools", GameExes),
        ("alerts: Steam downloads, pauses and finishes", SteamDownloadStates),
        ("alerts: Steam progress from the download folder", SteamDiskProgress),
        ("alerts: F-row bars fill from the left", FRowBar),
        ("tester: counts, held keys and chatter", TesterChatter),
        ("tester: number pad and Enter keys are told apart", TesterCodes),
        ("update: script waits, installs, falls back to the old copy", UpdateScript),
        ("discord: message pings count, long sounds don't", DiscordPingShapes),
        ("music: bars follow pitch (low left, high right)", SpectrumPitch),
        ("music: silence, hiss and mute give no bars", SpectrumSilence),
        ("music: Windows volume shrinks the bars", SpectrumVolume),
        ("music: color level follows loudness smoothly", SpectrumLevel),
    ];

    private static readonly KeyboardModel Model = KeyboardModel.F108Pro;

    private static string TempFile() => Path.Combine(Path.GetTempPath(), $"kbstudio-test-{Guid.NewGuid():N}{SetupFile.Extension}");

    private static int ValidKey(int nth = 0) => KeyboardLayout.Load(Model).Keys.Select(k => k.Index).Distinct().OrderBy(i => i).ElementAt(10 + nth);

    private static KeyboardSetup SampleSetup() => new()
    {
        Lighting = LightingKind.Effect,
        Light = new LightSettings { Mode = 7, R = 1, G = 2, B = 3 },
        Options = new KeyboardOptions { DisableWinKey = true },
        KeyMapTop = new() { [ValidKey()] = new KeyAction { Kind = KeyActionKind.Disabled } },
        KeyMapFn = new(),
        Macros = [new Macro { Name = "hi", Steps = Macro.TextSteps("hi") }],
    };

    private static void SetupRoundTrip()
    {
        var path = TempFile();
        try
        {
            var setup = SampleSetup();
            new SetupFile { Model = Model.Id, Name = "Test", Apps = ["game"], Setup = setup }.Write(path);
            var back = SetupFile.Read(path, Model);
            Check.Eq("Test", back.Name, "name");
            Check.Eq("game", back.Apps.Single(), "apps");
            foreach (var s in KeyboardSetup.AllSections)
                Check.Eq(setup.Fingerprint(s), back.Setup.Fingerprint(s), $"{s} survives the round trip");
        }
        finally { File.Delete(path); }
    }

    private static void SetupStrictKeys()
    {
        var path = TempFile();
        try
        {
            var setup = SampleSetup();
            int missing = Enumerable.Range(1, 142).First(i => !KeyboardLayout.Load(Model).Keys.Any(k => k.Index == i));
            setup.KeyMapTop![missing] = new KeyAction { Kind = KeyActionKind.Disabled };
            new SetupFile { Model = Model.Id, Setup = setup }.Write(path);
            Check.Throws<InvalidDataException>(() => SetupFile.Read(path, Model), $"remap on key index {missing}, which the F108 Pro doesn't have");
        }
        finally { File.Delete(path); }
    }

    private static void SetupOtherModel()
    {
        var path = TempFile();
        try
        {
            new SetupFile { Model = Model.Id, Setup = SampleSetup() }.Write(path);
            try
            {
                SetupFile.Read(path, KeyboardModel.Ak980);
                throw new CheckFailed("an F108 Pro setup was accepted for the AK980");
            }
            catch (InvalidDataException e)
            {
                Check.True(e.Message.Contains(Model.Name), $"message names the keyboard it's for ({e.Message})");
            }
        }
        finally { File.Delete(path); }
    }

    private static void SetupJunk()
    {
        var path = TempFile();
        try
        {
            File.WriteAllText(path, "not json at all");
            Check.Throws<InvalidDataException>(() => SetupFile.Read(path, Model), "junk text");
            File.WriteAllText(path, "{\"Format\":\"something-else\"}");
            Check.Throws<InvalidDataException>(() => SetupFile.Read(path, Model), "another app's JSON");
            File.WriteAllText(path, $"{{\"Format\":\"{SetupFile.FormatName}\",\"Version\":2,\"Model\":\"{Model.Id}\"}}");
            Check.Throws<InvalidDataException>(() => SetupFile.Read(path, Model), "a newer version");
        }
        finally { File.Delete(path); }
    }

    private static void SetupValidation()
    {
        Check.Eq(0, SampleSetup().Validate(Model, strict: true).Count, "the sample is valid");
        var s = SampleSetup();
        s.Light = s.Light! with { Brightness = 9 };
        Check.True(s.Validate(Model).Count > 0, "brightness 9");
        s = SampleSetup();
        s.Light = s.Light! with { Mode = 42 };
        Check.True(s.Validate(Model).Count > 0, "lighting effect 42");
        s = SampleSetup();
        s.KeyMapTop![ValidKey()] = new KeyAction { Kind = KeyActionKind.Macro, MacroIndex = 100 };
        Check.True(s.Validate(Model).Count > 0, "macro slot 100");
    }

    private static void BackupWhenChanged()
    {
        var store = new BackupStore(KeyboardModel.Ak980); // its own folder, separate from the next test
        foreach (var b in store.List()) store.Delete(b);
        var before = SampleSetup();
        Check.True(!store.Record(before, before.Clone(), [SetupSection.Keys], "Keys"), "same keys: no backup");
        Check.True(!store.Record(new KeyboardSetup(), SampleSetup(), [SetupSection.Keys], "Keys"), "nothing known before: no backup");
        var after = before.Clone();
        after.KeyMapTop![ValidKey(1)] = new KeyAction { Kind = KeyActionKind.Disabled };
        Check.True(store.Record(before, after, [SetupSection.Keys, SetupSection.Lighting], "Keys"), "changed keys: backup");
        var saved = store.List().Single();
        Check.Eq(SetupSection.Keys, saved.Changed.Single(), "only the changed section is listed");
        Check.Eq(before.Fingerprint(SetupSection.Keys), saved.Setup.Fingerprint(SetupSection.Keys), "the backup holds the state from before");
    }

    private static void BackupCoalesce()
    {
        var store = new BackupStore(Model);
        foreach (var b in store.List()) store.Delete(b);
        KeyboardSetup Light(byte mode) { var s = SampleSetup(); s.Light = s.Light! with { Mode = mode }; return s; }
        Check.True(store.Record(Light(1), Light(2), [SetupSection.Lighting], "Lighting"), "first edit");
        Check.True(!store.Record(Light(2), Light(3), [SetupSection.Lighting], "Lighting"), "second edit right after: same backup");
        Check.True(store.Record(Light(3), Light(4), [SetupSection.Lighting], "Restore"), "a different action: new backup");
        Check.Eq(2, store.List().Count, "two backups");
        Check.Eq((byte)1, store.List().Last().Setup.Light!.Mode, "the first backup keeps the state before the whole run");
    }

    private static void AppNames()
    {
        Check.Eq("game", AutoSwitcher.NormalizeApp("  \"C:\\Games\\Game.EXE\" "), "path, quotes, case, .exe");
        Check.Eq("code", AutoSwitcher.NormalizeApp("Code"), "plain name");
    }

    private static void GameManifests()
    {
        var vdf = "\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"C:\\\\Program Files (x86)\\\\Steam\"\n\t}\n\t\"1\"\n\t{\n\t\t\"path\"\t\t\"D:\\\\Games\\\\Steam Library\"\n\t}\n}";
        var libs = GameFinder.SteamLibraryPaths(vdf);
        Check.Eq(2, libs.Count, "two libraries");
        Check.Eq(@"D:\Games\Steam Library", libs[1], "escaped backslashes");

        var acf = "\"AppState\"\n{\n\t\"appid\"\t\t\"1623730\"\n\t\"name\"\t\t\"Palworld\"\n\t\"installdir\"\t\t\"Palworld\"\n}";
        Check.Eq(("Palworld", "Palworld"), GameFinder.ParseSteamManifest(acf)!.Value, "name and folder");
        var redist = "\"AppState\"\n{\n\t\"appid\"\t\t\"228980\"\n\t\"name\"\t\t\"Steamworks Common Redistributables\"\n\t\"installdir\"\t\t\"Steamworks Shared\"\n}";
        Check.True(GameFinder.ParseSteamManifest(redist) is null, "redistributables skipped");

        var epic = """{"DisplayName":"Fortnite","InstallLocation":"C:\\Epic\\Fortnite","LaunchExecutable":"FortniteGame/Binaries/Win64/FortniteLauncher.exe","AppCategories":["public","games"]}""";
        var g = GameFinder.ParseEpicManifest(epic)!.Value;
        Check.Eq("Fortnite", g.Name, "epic name");
        Check.Eq(@"C:\Epic\Fortnite", g.Folder, "epic folder");
        var engine = """{"DisplayName":"Unreal Engine","InstallLocation":"C:\\UE","AppCategories":["engines"]}""";
        Check.True(GameFinder.ParseEpicManifest(engine) is null, "engines skipped");
    }

    private static string Acf(string id, long flags, long toDl, long dl, long toStage = 0, long staged = 0) =>
        $"\"AppState\"\n{{\n\t\"appid\"\t\t\"{id}\"\n\t\"name\"\t\t\"Game {id}™\"\n\t\"StateFlags\"\t\t\"{flags}\"\n" +
        $"\t\"BytesToDownload\"\t\t\"{toDl}\"\n\t\"BytesDownloaded\"\t\t\"{dl}\"\n\t\"BytesToStage\"\t\t\"{toStage}\"\n\t\"BytesStaged\"\t\t\"{staged}\"\n}}";

    private static void SteamDownloadStates()
    {
        var s = SteamAppState.Parse(Acf("10", 1026 | 1048576, 1000, 250, 1000, 250))!.Value;
        Check.Eq("Game 10", s.Name, "name without ™");
        Check.True(s.Running, "downloading counts as running");
        Check.True(Math.Abs(s.Progress - 0.25) < 1e-9, "progress counts download and staging");

        // An update waiting to start (as Jedi: Fallen Order on this PC: flags 6, nothing downloaded) shows nothing.
        var watch = new SteamDownloads();
        Check.True(watch.Update([SteamAppState.Parse(Acf("1", 6, 251940096, 0))!.Value]) is null && watch.Current is null, "pending update: no bar");

        // Running, then done: one finish.
        Check.True(watch.Update([SteamAppState.Parse(Acf("2", 4 | 256 | 1048576, 1000, 400))!.Value]) is null, "running: nothing finished");
        Check.Eq("Game 2", watch.Current?.Name, "shown");
        Check.Eq("Game 2", watch.Update([SteamAppState.Parse(Acf("2", 4, 1000, 1000))!.Value]), "finished once");
        Check.True(watch.Current is null && watch.Update([SteamAppState.Parse(Acf("2", 4, 1000, 1000))!.Value]) is null, "and only once");

        // Paused or cancelled: no "done" flash.
        watch.Update([SteamAppState.Parse(Acf("3", 4 | 256, 1000, 100))!.Value]);
        Check.True(watch.Update([SteamAppState.Parse(Acf("3", 4 | 512, 1000, 100))!.Value]) is null && watch.Current is null, "paused: hidden, no flash");
        watch.Update([SteamAppState.Parse(Acf("4", 4 | 256, 1000, 100))!.Value]);
        Check.True(watch.Update([SteamAppState.Parse(Acf("4", 6, 1000, 100))!.Value]) is null, "stopped with an update still needed: no flash");

        // Flags that don't say "running" but bytes that move still show.
        var moving = new SteamDownloads();
        moving.NoteMoved("5");
        moving.Update([SteamAppState.Parse(Acf("5", 6, 1000, 600))!.Value]);
        Check.Eq("Game 5", moving.Current?.Name, "moving bytes count");
    }

    private static void TesterChatter()
    {
        var t = new KeyTester { ChatterMs = 30 };
        const int A = 0x04, Space = 0x2C;
        t.Down(A, 1000);
        t.Down(A, 1030); // auto-repeat while held
        Check.True(t.Held.Contains(A) && t.Counts[A] == 1, "held, repeat not counted");
        t.Up(A, 1090);
        Check.Eq((A, 90), t.Last!.Value, "held time");
        Check.True(t.Down(A, 1200) is null, "a normal second press (110 ms later) isn't chatter");
        t.Up(A, 1260);
        var bounce = t.Down(A, 1268);
        Check.Eq(8, bounce?.GapMs, "8 ms after release is chatter");
        Check.True(t.Chattered(A) && !t.Chattered(Space) && t.Counts[A] == 3, "only that key");
        t.Up(A, 1300);
        // Tick count wraps around after 49.7 days.
        t.Down(Space, uint.MaxValue - 5);
        t.Up(Space, uint.MaxValue - 1);
        Check.Eq(10, t.Down(Space, 8)?.GapMs, "gap across the wrap");
        t.Reset();
        Check.True(t.Counts.Count == 0 && t.Chatter.Count == 0 && t.Last is null, "reset");
    }

    private static void TesterCodes()
    {
        Check.Eq(0x28, KeyTester.CodeFromHook(0x0D, 0x1C, extended: false), "Enter");
        Check.Eq(0x58, KeyTester.CodeFromHook(0x0D, 0x1C, extended: true), "Num Enter");
        Check.Eq(0x4A, KeyTester.CodeFromHook(0x24, 0x47, extended: true), "Home");
        Check.Eq(0x5F, KeyTester.CodeFromHook(0x24, 0x47, extended: false), "Num 7 with Num Lock off");
        Check.Eq(0x5F, KeyTester.CodeFromHook(0x67, 0x47, extended: false), "Num 7 with Num Lock on");
        Check.Eq(0x4C, KeyTester.CodeFromHook(0x2E, 0x53, extended: true), "Delete");
        Check.Eq(0x63, KeyTester.CodeFromHook(0x2E, 0x53, extended: false), "Num . with Num Lock off");
        Check.Eq(0xE4, KeyTester.CodeFromHook(0xA3, 0x1D, extended: true), "Right Ctrl");
        Check.Eq(0, KeyTester.CodeFromHook(0xAF, 0, extended: true), "Volume up isn't on the layout");
        Check.Eq("Volume up", KeyTester.OtherKeyName(0xAF), "but it has a name");
    }

    private static void UpdateScript()
    {
        var s = Updater.Script(@"D:\Src\FlayKey", 4242, @"C:\Apps\KeyboardStudio.exe");
        Check.True(s.Contains("PID eq 4242") && s.Contains("find \" 4242 \""), "waits for this process");
        Check.True(s.Contains(@"call ""D:\Src\FlayKey\scripts\install.cmd"""), "runs install.cmd from the source folder");
        Check.True(s.IndexOf("call ", StringComparison.Ordinal) < s.IndexOf("errorlevel", StringComparison.Ordinal), "checks the result after installing");
        Check.Eq(2, s.Split(@"start """" ""C:\Apps\KeyboardStudio.exe""").Length - 1, "starts the app after success and after failure");
        Check.True(Updater.IsBuildOutput(@"D:\Src\FlayKey\src\KeyboardStudio\obj\Debug\App.g.cs"), "obj is build output");
        Check.True(!Updater.IsBuildOutput(@"D:\Src\FlayKey\src\KeyboardStudio\Pages\TesterPage.xaml.cs"), "pages are source");
    }

    /// <summary>Feeds a level of <paramref name="peak"/> from <paramref name="from"/> to <paramref name="to"/> ms every 25 ms; counts pings.</summary>
    private static int FeedPings(PingDetector d, params (long From, long To, float Peak)[] parts)
    {
        int pings = 0;
        foreach (var (from, to, peak) in parts)
            for (long t = from; t < to; t += 25)
                if (d.Feed(peak, t)) pings++;
        return pings;
    }

    private static void DiscordPingShapes()
    {
        // The pings measured on the user's PC: ~250-285 ms at 0.22, about 1 s apart.
        Check.Eq(3, FeedPings(new PingDetector(), (0, 500, 0), (500, 765, 0.22f), (765, 1500, 0), (1500, 1751, 0.22f), (1751, 2500, 0),
            (2500, 2780, 0.22f), (2780, 3500, 0)), "three pings");
        Check.Eq(0, FeedPings(new PingDetector(), (0, 6700, 0.12f), (6700, 8000, 0)), "a 6.7 s sound isn't a ping");
        Check.Eq(0, FeedPings(new PingDetector(), (0, 50, 0.2f), (50, 1000, 0)), "a 50 ms click isn't either");
        Check.Eq(0, FeedPings(new PingDetector(), (0, 300, 0.005f), (300, 1000, 0)), "too quiet");
        Check.Eq(1, FeedPings(new PingDetector(), (0, 300, 0.22f), (300, 400, 0.015f), (400, 1000, 0)), "the fading tail stays part of the ping");
        Check.True(DiscordPings.IsAudioHelperCommandLine("\"C:\\Discord.exe\" --type=utility --utility-sub-type=audio.mojom.AudioService --lang=en-US"), "audio helper");
        Check.True(!DiscordPings.IsAudioHelperCommandLine("\"C:\\Discord.exe\" --type=renderer"), "the window's process (voice) isn't");
        // Measured: a tone (0.092) and Edge (0.070, then 0.168) played; Discord, only listening, read the mix (0.149, 0.238).
        Check.True(DiscordPings.VoicePeak(0.149f, 0.092f + 0.070f) == 0 && DiscordPings.VoicePeak(0.238f, 0.092f + 0.168f) == 0, "music Discord only listens to is not talking");
        Check.True(DiscordPings.VoicePeak(0.3f, 0) > 0.29f, "a voice with nothing else playing shows fully");
        Check.True(DiscordPings.VoicePeak(0.45f, 0.2f) > VoiceMeter.Floor, "a voice over music still shows");
    }

    private static void SteamDiskProgress()
    {
        // From the user's PEAK download: content_log line, then the folder's real disk use.
        const string log = "[2026-12-18 21:08:18] AppID 3527290 preallocated 65 files (15683 MB, 13856 MB as sparse files) \n" +
                           "[2026-12-18 21:08:18] AppID 3527290 App update changed : Running Update,\n";
        var pre = SteamDownloads.ParsePreallocated(log, "3527290");
        Check.Eq((15683L, 13856L), pre!.Value, "preallocated line");
        Check.True(SteamDownloads.ParsePreallocated(log, "578080") is null, "other games aren't matched");
        Check.Eq(0.0, SteamDownloads.DiskFill((15683L - 13856L) * 1048576, 15694L * 1048576, 15683, 13856), "starts at 0");
        double mid = SteamDownloads.DiskFill(7107L * 1048576, 15694L * 1048576, 15683, 13856);
        Check.True(mid is > 0.38 and < 0.39, $"7.1 GB used is about 38% ({mid:0.000})");
        Check.Eq(0.5, SteamDownloads.DiskFill(50, 100, null, null), "without the log line: used / full size");

        // From the user's XCOM 2 download: no sparse files, so the full space is taken at once. An older sparse line must not count.
        const string full = "[2026-12-01 10:00:00] AppID 268500 preallocated 3 files (2480 MB, 2253 MB as sparse files) \n" +
                            "[2027-01-02 02:05:45] AppID 268500 preallocated 9716 files (73706 MB) \n";
        Check.Eq((73706L, 0L), SteamDownloads.ParsePreallocated(full, "268500")!.Value, "preallocated without sparse files");
        double written = SteamDownloads.DiskFill(16604303246, 77704499368, 73706, 0);
        Check.True(written is > 0.21 and < 0.22, $"16.6 GB written is about 21% ({written:0.000})");
        var temp = Path.GetTempFileName();
        try
        {
            using (var f = new FileStream(temp, FileMode.Open, FileAccess.Write, FileShare.None))
            {
                f.SetLength(8 << 20);
                f.Write(new byte[1 << 20]);
                f.Flush(true);
                // Open and locked by its writer, as with Steam.
                Check.Eq(1L << 20, SteamDownloads.WrittenSize(temp, 8 << 20), "1 of 8 MB written");
            }
        }
        finally { File.Delete(temp); }

        // Flags 1030 (update started) with a manifest that still says 0 bytes: the disk decides.
        var acf = "\"AppState\"\n{\n\t\"appid\"\t\t\"3527290\"\n\t\"name\"\t\t\"PEAK\"\n\t\"StateFlags\"\t\t\"1030\"\n" +
                  "\t\"BytesToDownload\"\t\t\"11572647920\"\n\t\"BytesDownloaded\"\t\t\"0\"\n\t\"BytesToStage\"\t\t\"16456686917\"\n\t\"BytesStaged\"\t\t\"0\"\n}";
        var state = SteamAppState.Parse(acf)!.Value;
        Check.True(state.Running, "1030 counts as running");
        var w = new SteamDownloads();
        w.NoteDisk("3527290", 0.37);
        w.Update([state]);
        Check.Eq(0.37, w.Current?.Progress, "progress from the disk");
        // Downloaded, then Steam unpacks for a while before writing "installed": the flash still comes, once.
        var unpacking = state with { Flags = 1030 };
        w.NoteDisk("3527290", 1.0);
        Check.True(w.Update([unpacking]) is null && w.Current is null, "full: no bar, not done yet");
        var installed = state with { Flags = 4 };
        Check.Eq("PEAK", w.Update([installed]), "done once Steam says installed");
        Check.True(w.Update([installed]) is null, "only once");
    }

    private static void StatsPadMeters()
    {
        var low = new Rgb(0, 1, 0);
        var high = new Rgb(1, 0, 0);
        double Lum(Rgb c) => Math.Max(c.R, Math.Max(c.G, c.B));
        int Lit(double load) => Enumerable.Range(0, 4).Count(i => Lum(LiveEngine.PadMeterKey(low, high, load, i)) > 0.5);
        Check.Eq(0, Lit(0), "idle: nothing lit");
        Check.Eq(1, Lit(0.25), "25%: the bottom key");
        Check.Eq(2, Lit(0.6), "60%: two keys full, the third partly");
        Check.Eq(4, Lit(1), "100%: the whole column");
        var full = LiveEngine.PadMeterKey(low, high, 1, 3);
        Check.True(full.R > 0.99 && full.G < 0.01, "full load is the high color");
        var calm = LiveEngine.PadMeterKey(low, high, 0.25, 0);
        Check.True(calm.G > calm.R, "light load leans to the low color");
        Check.Eq(3, LiveEngine.PadColumns.Length, "CPU, GPU, RAM");

        // GPU: processes add up per engine; the busiest engine counts.
        double gpu = GpuCounter.Busiest([
            ("pid_100_luid_0x0_0xD1F2_phys_0_eng_0_engtype_3D", 30),
            ("pid_200_luid_0x0_0xD1F2_phys_0_eng_0_engtype_3D", 25),
            ("pid_200_luid_0x0_0xD1F2_phys_0_eng_3_engtype_VideoDecode", 40),
        ]);
        Check.True(Math.Abs(gpu - 0.55) < 1e-9, $"3D engine 30% + 25% = 55% ({gpu})");
        Check.Eq(0.0, GpuCounter.Busiest([]), "no counters, no use");
    }

    private static void TypingEffects()
    {
        Check.Eq(60.0, LiveEngine.Wpm(30, 6), "30 keys in 6 s = 60 words per minute");
        Check.Eq(1.0, LiveEngine.GlowLevel(0, 0.6), "a pressed key glows fully");
        Check.True(LiveEngine.GlowLevel(0.6, 0.6) < 0.15, "and has mostly faded after the fade time");
        // Ripple: the ring is at the pressed key first, then moves out.
        Check.True(LiveEngine.RippleLevel(0, 0, 1) > 0.9 && LiveEngine.RippleLevel(5, 0, 1) < 0.01, "starts at the key");
        double at = 5 / 14.0;
        Check.True(LiveEngine.RippleLevel(5, at, 1) > 0.6 && LiveEngine.RippleLevel(0, at, 1) < 0.01, "5 keys away after 0.36 s");
        Check.Eq(0.0, LiveEngine.RippleLevel(5, 2, 1), "gone after 1.5 s");
        Check.True(LiveEngine.SplashLevel(1.5, 0.35, 1) > 0.5 && LiveEngine.SplashLevel(4, 0.35, 1) == 0, "a splash covers its neighbors only");
        var cold = LiveEngine.HeatColor(0);
        var hot = LiveEngine.HeatColor(1);
        Check.True(Math.Max(cold.R, Math.Max(cold.G, cold.B)) < 0.1 && hot.R > 0.99 && hot.G > 0.99 && hot.B > 0.99, "dark when cold, white when hot");
        Check.True(LiveEngine.HeatColor(0.2).B > LiveEngine.HeatColor(0.2).R, "warming keys start blue");
        Check.True(LiveEngine.IsTyping(LiveEffect.TypingHeat) && !LiveEngine.IsTyping(LiveEffect.Ambient), "only typing effects watch keys");
        // Screen colors: dim and grayish come out brighter and stronger, black stays black.
        var v = ScreenSampler.Vivid(new Rgb(0.2, 0.1, 0.1));
        Check.True(v.R > 0.2 && v.R - v.G > 0.1, $"more vivid ({v})");
        Check.Eq(new Rgb(0, 0, 0), ScreenSampler.Vivid(new Rgb(0, 0, 0)), "black stays black");
    }

    private static void HwInfoSensors()
    {
        // The user's HWiNFO64.INI as found: other settings stay, sharing is added to [Settings].
        const string ini = "[Settings]\r\nTheme=1\r\nAutoUpdateBetaDisable=1\r\n";
        var changed = HwInfo.WithSharing(ini);
        Check.Eq("[Settings]\r\nTheme=1\r\nAutoUpdateBetaDisable=1\r\nSensorsSM=1\r\nSensorsOnly=1\r\n", changed, "keys added");
        Check.Eq(changed, HwInfo.WithSharing(changed), "running it twice changes nothing");
        Check.Eq("[Settings]\r\nSensorsSM=1\r\nSensorsOnly=1\r\n[Other]\r\nX=1\r\n", HwInfo.WithSharing("[Settings]\r\nSensorsSM=0\r\n[Other]\r\nX=1"), "an existing 0 becomes 1, other sections untouched");
        Check.Eq("[Settings]\r\nSensorsSM=1\r\nSensorsOnly=1\r\n", HwInfo.WithSharing(""), "an empty file");

        // Measured voltage wins over the requested one (VID); package temperature over the hottest core.
        var s = HwInfo.Pick([
            (2, "CPU [#0]", "Core VIDs (avg)", 1.31), (2, "ASUS Z790", "Vcore", 1.26),
            (1, "CPU [#0]", "Core Max", 71), (1, "CPU [#0]", "CPU Package", 68), (1, "GPU", "GPU Temperature", 60),
        ]);
        Check.Eq(new HwReading("CPU Package", 68), s.Temperature!.Value, "package temperature");
        Check.Eq(new HwReading("Vcore", 1.26), s.Voltage!.Value, "board Vcore");
        Check.Eq(new HwReading("Core VIDs (avg)", 1.31), HwInfo.Pick([(2, "CPU", "Core VIDs (avg)", 1.31)]).Voltage!.Value, "VID if nothing measures");

        // Warnings: on after two readings over the limit in a row, stays on until a bit under it.
        var w = new LimitWatch();
        Check.True(!w.Feed(1.52, 1.50, 0.02), "one spike: no warning");
        Check.True(!w.Feed(1.30, 1.50, 0.02), "back down");
        Check.True(!w.Feed(1.52, 1.50, 0.02) && w.Feed(1.51, 1.50, 0.02) && w.Active, "two in a row: warning on");
        Check.True(!w.Feed(1.55, 1.50, 0.02) && w.Active, "still over: stays on, no new start");
        Check.True(!w.Feed(1.49, 1.50, 0.02) && w.Active, "just under the line: still on");
        Check.True(!w.Feed(1.47, 1.50, 0.02) && !w.Active, "clearly under: off");
        w.Feed(1.52, 1.50, 0.02);
        w.Feed(1.52, 1.50, 0.02);
        Check.True(w.Active && !w.Feed(null, 1.50, 0.02) && !w.Active, "no reading: off");
        // Temperature column: 3 keys.
        Check.True(Math.Max(LiveEngine.PadMeterKey(new Rgb(0, 1, 0), new Rgb(1, 0, 0), 2 / 3.0, 1, 3).G, 0) > 0.3, "two of three keys at two thirds");
    }

    private static void WowKeybinds()
    {
        // The file lists only changes from the defaults; 1..= are the main bar unless changed. A made-up account's file.
        const string file = "bind Q MULTIACTIONBAR1BUTTON1\nbind 5 NONE\nbind SHIFT-1 MULTIACTIONBAR2BUTTON1\nbind CTRL-- MULTIACTIONBAR7BUTTON2\n" +
                            "bind ALT-CTRL-F SPELL Fireball\nbind NUMPAD0 MULTIACTIONBAR7BUTTON1\nbind V INTERACTTARGET\nbind MOUSEWHEELUP ACTIONBUTTON5\n" +
                            "bind BUTTON4 NONE\nbind CTRL-SHIFT-PAD1 NONE\nbind = NONE\nmodifiedclick CTRL MOUSEOVERCAST\n";
        var b = WowBindings.Parse(file);
        var plain = b[WowMods.None];
        Check.Eq(1, plain[0x1E], "1 keeps the main bar");
        Check.True(!plain.ContainsKey(0x22), "5 unbound");
        Check.True(!plain.ContainsKey(0x2E), "= unbound");
        Check.Eq(1, plain[0x2D], "- keeps the main bar without Ctrl");
        Check.Eq(2, plain[0x14], "Q on bar 2 (MULTIACTIONBAR1)");
        Check.Eq(8, plain[0x62], "Num 0 on bar 8 (MULTIACTIONBAR7)");
        Check.True(!plain.ContainsKey(0x19), "V is no spell");
        Check.Eq(3, b[WowMods.Shift][0x1E], "Shift+1 on bar 3");
        Check.Eq(8, b[WowMods.Ctrl][0x2D], "Ctrl+- (the key is a minus)");
        Check.Eq(9, b[WowMods.Ctrl | WowMods.Alt][0x09], "a spell bound straight to Alt+Ctrl+F is 'other'");
        Check.Eq(12, WowBindings.Parse("")[WowMods.None].Count, "no file: just the main bar");
        Check.Eq(0x3A + 11, WowBindings.CodeOf("F12"), "F12");
        Check.Eq(0x59, WowBindings.CodeOf("NUMPAD1"), "Num 1");
        Check.Eq(0, WowBindings.CodeOf("BUTTON3"), "mouse buttons have no key");
        Check.True(WowBindings.IsGameExe(Path.Combine(Path.GetTempPath(), "Wow.exe")) == Directory.Exists(Path.Combine(Path.GetTempPath(), "WTF")), "a game needs its WTF folder");
        Check.True(LiveEngine.WowModifierKeys(WowMods.Shift | WowMods.Alt).SetEquals([Shortcuts.LeftShift, Shortcuts.RightShift, Shortcuts.LeftAlt, Shortcuts.RightAlt]), "held modifier keys");
        var s = new LiveSettings();
        Check.Eq("#FF3B30", s.WowColor(1), "bar 1 color");
        Check.Eq("#FFFFFF", s.WowColor(9), "other spells color");
        Check.Eq("#FFFFFF", (s with { WowBarColors = ["#000000"] }).WowColor(9), "a short saved list falls back");
    }

    private static void AwayAndNight()
    {
        var on = new LiveSettings { LockedGlow = true, AwayIdleMinutes = 10 };
        Check.True(!LiveEngine.IsAway(on with { LockedGlow = false }, true, true, 9999), "off: never away");
        Check.True(LiveEngine.IsAway(on, locked: true, displayOff: false, idleSeconds: 5), "locked");
        Check.True(!LiveEngine.IsAway(on, locked: true, displayOff: false, idleSeconds: 1), "locked but a key was just pressed");
        Check.True(LiveEngine.IsAway(on, locked: true, displayOff: false, idleSeconds: 0.3, sinceSignal: 0.2), "just locked with Win+L: dim at once");
        Check.True(!LiveEngine.IsAway(on, locked: true, displayOff: false, idleSeconds: 0.5, sinceSignal: 10), "a key pressed on the lock screen lights it up");
        Check.True(LiveEngine.IsAway(on, locked: false, displayOff: true, idleSeconds: 30), "screen off");
        Check.True(!LiveEngine.IsAway(on, false, false, 599), "9:59 idle");
        Check.True(LiveEngine.IsAway(on, false, false, 600), "10 minutes idle");
        Check.True(!LiveEngine.IsAway(on with { AwayIdleMinutes = 0 }, false, false, 99999), "idle time off");
        var d = new DateTime(2026, 12, 19, 0, 0, 0);
        Check.True(SystemSignals.InHours(d.AddHours(23), 23, 7) && SystemSignals.InHours(d.AddHours(3), 23, 7), "23:00 and 03:00 in 23–7");
        Check.True(!SystemSignals.InHours(d.AddHours(7), 23, 7) && !SystemSignals.InHours(d.AddHours(12), 23, 7), "07:00 and noon not");
        Check.True(SystemSignals.InHours(d.AddHours(13), 13, 15) && !SystemSignals.InHours(d.AddHours(15), 13, 15), "a span in the day");
        Check.True(!SystemSignals.InHours(d.AddHours(5), 5, 5), "same start and end: never");
    }

    private static void EffectHotkeyCycle()
    {
        LiveEffect[] two = [LiveEffect.Breathing, LiveEffect.TypingHeat];
        Check.Eq((LiveEffect.TypingHeat, true), EffectHotkeys.Step(two, LiveEffect.Breathing, true, 1), "next");
        Check.Eq((LiveEffect.TypingHeat, false), EffectHotkeys.Step(two, LiveEffect.TypingHeat, true, 1), "after the last: off");
        Check.Eq((LiveEffect.Breathing, true), EffectHotkeys.Step(two, LiveEffect.TypingHeat, false, 1), "from off: the first");
        Check.Eq((LiveEffect.TypingHeat, true), EffectHotkeys.Step(two, LiveEffect.Breathing, false, -1), "back from off: the last");
        Check.Eq((LiveEffect.Breathing, false), EffectHotkeys.Step(two, LiveEffect.Breathing, true, -1), "back from the first: off");
        Check.Eq((LiveEffect.Breathing, true), EffectHotkeys.Step(two, LiveEffect.Music, true, 1), "playing one not in the list: the first");
        Check.Eq((EffectHotkeys.All[1], true), EffectHotkeys.Step([], EffectHotkeys.All[0], true, 1), "none picked: all effects");
        LiveEffect[] mine = [LiveEffect.TypingHeat, LiveEffect.Breathing];
        Check.Eq((LiveEffect.Breathing, true), EffectHotkeys.Step(mine, LiveEffect.TypingHeat, true, 1), "own order: Typing heat, then Breathing");
        Check.Eq((LiveEffect.TypingHeat, true), EffectHotkeys.Step(mine, LiveEffect.Breathing, false, 1), "own order: first after off");
        Check.Eq(LivePageEffects(), EffectHotkeys.All.Length, "every effect on the page can be switched to");
    }

    private static int LivePageEffects() => KeyboardStudio.Pages.LivePage.Effects.Count(e => EffectHotkeys.All.Contains(e.Effect));

    private static void DiscordVoiceAndStats()
    {
        var v = new VoiceMeter();
        Check.Eq(0.0, v.Feed(0.004f), "hiss stays dark");
        double talking = v.Feed(0.1f);
        Check.True(talking > 0.4, "talking lights up at once");
        double after = talking;
        for (int i = 0; i < 4; i++) after = v.Feed(0);
        Check.True(after > 0.2 && after < talking, "a gap between words: still glowing");
        for (int i = 0; i < 40; i++) after = v.Feed(0);
        Check.Eq(0.0, after, "dark a second after they stop");
        Check.Eq(0.0, LiveEngine.VoiceKeyFill(0, 0), "silence: pad dark");
        Check.Eq(1.0, LiveEngine.VoiceKeyFill(0.3, 0), "quiet talk fills the bottom row");
        Check.Eq(0.0, LiveEngine.VoiceKeyFill(0.3, 1), "but not the top row");
        Check.Eq(1.0, LiveEngine.VoiceKeyFill(1, 1), "loud fills the top row");
        Check.True(LiveEngine.VoiceKeyFill(0.5, 0.5) is > 0 and < 1, "the edge row is partly lit");
        var vs = new LiveSettings { DiscordVoiceColor = "#00FF00", DiscordVoiceColor2 = "#FF0000" };
        Check.Eq((Rgb.Parse("#5865F2"), Rgb.Parse("#5865F2")), LiveEngine.VoiceMeterColors(vs), "Discord's color by default");
        var custom = vs with { AttentionColors = new(StringComparer.OrdinalIgnoreCase) { ["discord"] = "#FFFF00" } };
        Check.Eq((Rgb.Parse("#FFFF00"), Rgb.Parse("#FFFF00")), LiveEngine.VoiceMeterColors(custom), "follows Discord's app color");
        Check.Eq((Rgb.Parse("#00FF00"), Rgb.Parse("#00FF00")), LiveEngine.VoiceMeterColors(vs with { DiscordVoiceColors = VoiceColors.One }), "one color");
        Check.Eq((Rgb.Parse("#00FF00"), Rgb.Parse("#FF0000")), LiveEngine.VoiceMeterColors(vs with { DiscordVoiceColors = VoiceColors.Two }), "bottom and top");

        KeyStats.ResetForTests();
        var today = new DateTime(2026, 12, 19, 15, 0, 0);
        KeyStats.Add(0x04, today);
        KeyStats.Add(0x04, today);
        KeyStats.Add(0x05, today.AddDays(-3));
        KeyStats.Add(0x06, today.AddDays(-40));
        Check.Eq(2, KeyStats.Totals(1, today)[0x04], "today");
        Check.True(!KeyStats.Totals(1, today).ContainsKey(0x05), "3 days ago isn't today");
        Check.Eq(2, KeyStats.Totals(7, today).Count, "last 7 days");
        Check.Eq(3, KeyStats.Totals(null, today).Count, "all time");
        Check.Eq(4, KeyStats.PerDay(null, today).Sum(d => d.Presses), "per day adds up");
        Check.Eq("2026-11-09", KeyStats.PerDay(null, today)[0].Day, "oldest day first");
        KeyStats.ResetForTests();
    }

    private static void FRowBar()
    {
        var c = new Rgb(1, 0.5, 0);
        Check.True(LiveEngine.BarKey(c, 0.5, 5, 12) == c, "key 6 of 12 fully lit at 50%");
        Check.True(LiveEngine.BarKey(c, 0.5, 6, 12) == c * 0.08, "key 7 dim at 50%");
        var half = LiveEngine.BarKey(c, 0.5 + 0.5 / 12, 6, 12);
        Check.True(Math.Abs(half.R - (0.08 + 0.92 * 0.5)) < 1e-9, "the edge key is partly lit");
        Check.True(LiveEngine.BarKey(c, 1, 11, 12) == c && LiveEngine.BarKey(c, 0, 0, 12) == c * 0.08, "full and empty");
    }

    private static void GameExes()
    {
        var root = Path.Combine(Path.GetTempPath(), $"kbstudio-game-{Guid.NewGuid():N}");
        try
        {
            foreach (var f in new[]
                     {
                         "Palworld.exe", @"Pal\Binaries\Win64\Palworld-Win64-Shipping.exe", @"Engine\Binaries\Win64\CrashReportClient.exe",
                         @"_CommonRedist\vcredist\vc_redist.x64.exe", "unins000.exe", @"EasyAntiCheat\EasyAntiCheat_EOS_Setup.exe", "UnityCrashHandler64.exe",
                     })
            {
                var path = Path.Combine(root, f);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, []);
            }
            var names = GameFinder.ScanExes(root);
            Check.Eq("palworld, palworld-win64-shipping", string.Join(", ", names), "only the game's programs, shallowest first");
            Check.Eq("palworld", string.Join(", ", GameFinder.ScanExes(root, maxDepth: 0)), "top level only");
            Check.Eq("The Sims 2 Legacy Collection", GameFinder.FolderName(@"D:\Games\The.Sims.2.Legacy.Collection.v2025.04.03"), "release folder name");
            Check.Eq("Crusader Kings III Online", GameFinder.FolderName(@"D:\Games\Crusader Kings III Online"), "plain folder name");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }


    private static string TempMacroFile() => Path.Combine(Path.GetTempPath(), $"kbstudio-test-{Guid.NewGuid():N}{MacroFile.Extension}");

    private static void MacroFileRoundTrip()
    {
        var path = TempMacroFile();
        try
        {
            var macros = new List<Macro>
            {
                new() { Name = "hello", Steps = Macro.TextSteps("Hello") },
                new() { Name = "click", Steps = [new(MacroAction.MouseDown, 1, 25), new(MacroAction.MouseUp, 1, 300)] },
            };
            new MacroFile { Macros = macros }.Write(path);
            var back = MacroFile.Read(path).Macros;
            Check.Eq(KeyboardSetup.MacrosFingerprint(macros), KeyboardSetup.MacrosFingerprint(back), "macros survive the round trip");
            Check.Bytes(MacroCodec.Encode(macros, out _), MacroCodec.Encode(back, out _), "same bytes for the keyboard");
        }
        finally { File.Delete(path); }
    }

    private static void MacroFileRejects()
    {
        var path = TempMacroFile();
        try
        {
            string Json(string steps) => $"{{\"Format\":\"{MacroFile.FormatName}\",\"Version\":1,\"Macros\":[{{\"Name\":\"x\",\"Steps\":[{steps}]}}]}}";
            File.WriteAllText(path, Json("{\"Action\":9,\"Code\":4,\"DelayMs\":10}"));
            Check.Throws<InvalidDataException>(() => MacroFile.Read(path), "unknown step type");
            File.WriteAllText(path, Json("{\"Action\":0,\"Code\":4,\"DelayMs\":5}"));
            Check.Throws<InvalidDataException>(() => MacroFile.Read(path), "pause shorter than 10 ms");
            File.WriteAllText(path, Json("{\"Action\":2,\"Code\":7,\"DelayMs\":10}"));
            Check.Throws<InvalidDataException>(() => MacroFile.Read(path), "mouse button 7");
            File.WriteAllText(path, "{\"Format\":\"keyboard-studio-setup\"}");
            Check.Throws<InvalidDataException>(() => MacroFile.Read(path), "a setup file instead of macros");
            File.WriteAllText(path, "nonsense");
            Check.Throws<InvalidDataException>(() => MacroFile.Read(path), "junk");
        }
        finally { File.Delete(path); }
    }

    private static void MacroFileFits()
    {
        var small = new List<Macro> { new() { Steps = Macro.TextSteps("hi") } };
        Check.True(MacroFile.WhyNotFits(small, small) is null, "two small macros fit");
        var many = Enumerable.Range(0, 99).Select(_ => new Macro()).ToList();
        Check.True(MacroFile.WhyNotFits(many, small.Concat(small).ToList()) is not null, "101 macros don't");
        var big = new List<Macro> { new() { Steps = Enumerable.Range(0, 300).Select(_ => new MacroStep(MacroAction.KeyDown, 4)).ToList() } };
        Check.True(MacroFile.WhyNotFits(big, big) is not null, "more steps than the keyboard's memory don't");
    }


    private static void BatteryEstimate()
    {
        var start = new DateTime(2026, 12, 1, 8, 0, 0);
        var steady = Enumerable.Range(0, 11).Select(h => (start.AddHours(h), 80 - h)).ToList(); // 1% an hour, now at 70%
        var left = BatteryHistory.Estimate(steady);
        Check.True(left is { } l && Math.Abs(l.TotalHours - 70) < 1, $"1%/h at 70% → about 70 h ({left})");
        Check.Eq("about 3 days", BatteryHistory.Describe(left!.Value), "described in days");

        var charged = steady.Concat([(start.AddHours(11), 100), (start.AddHours(11.5), 99)]).ToList();
        Check.True(BatteryHistory.Estimate(charged) is null, "after a charge, half an hour isn't enough to tell");
        Check.True(BatteryHistory.Estimate(steady.Take(1).ToList()) is null, "one reading");
        var flat = Enumerable.Range(0, 5).Select(h => (start.AddHours(h), 60)).ToList();
        Check.True(BatteryHistory.Estimate(flat) is null, "no drain (or charging)");
        Check.Eq("about 14 h", BatteryHistory.Describe(TimeSpan.FromHours(13.6)), "hours under two days");
    }

    private static void BatteryHistoryFile()
    {
        var file = Path.Combine(DeviceSettings.Folder, $"{KeyboardModel.Ak980.Id}-battery.csv");
        if (File.Exists(file)) File.Delete(file);
        var t = DateTime.Now.AddHours(-2);
        var h = new BatteryHistory(KeyboardModel.Ak980);
        h.Add(90, t);
        h.Add(90, t.AddMinutes(5));   // same level, too soon: skipped
        h.Add(89, t.AddMinutes(6));   // changed: kept
        h.Add(89, t.AddMinutes(17));  // same level, 11 min later: kept
        Check.Eq("90 89 89", string.Join(' ', h.Readings.Select(r => r.Percent)), "kept readings");
        var reloaded = new BatteryHistory(KeyboardModel.Ak980).Readings;
        Check.Eq(3, reloaded.Count, "read back from the file");
        Check.True(Math.Abs((reloaded[1].Time - t.AddMinutes(6)).TotalSeconds) < 1, "times survive the file");

        File.WriteAllLines(file, [$"{DateTime.Now.AddDays(-40):o},50", "garbage", $"{DateTime.Now.AddHours(-1):o},120", $"{DateTime.Now.AddHours(-1):o},70"]);
        var pruned = new BatteryHistory(KeyboardModel.Ak980);
        Check.Eq("50 70", string.Join(' ', pruned.Readings.Select(r => r.Percent)), "bad lines skipped when reading");
        pruned.Add(69);
        Check.Eq("70 69", string.Join(' ', new BatteryHistory(KeyboardModel.Ak980).Readings.Select(r => r.Percent)), "readings older than 30 days dropped");
    }


    private static int LitColumns(System.Drawing.Bitmap b)
    {
        int lit = 0;
        for (int x = 0; x < b.Width; x++)
            for (int y = 0; y < b.Height; y += 2)
                if (b.GetPixel(x, y).R > 128) { lit++; break; }
        return lit;
    }

    private static void BannerScroll()
    {
        var g = KeyboardModel.F108Pro.Lcd;
        using var shortText = ScreenTemplates.Banner(new BannerSpec("Hi", System.Drawing.Color.White, System.Drawing.Color.Black), g);
        Check.True(shortText.Frames.Count is > 10 and <= 141, $"short text: {shortText.Frames.Count} frames");
        Check.Eq(40, shortText.Frames[0].DelayMs, "25 frames a second at normal speed");
        Check.True(shortText.Note is null, "no warning for short text");
        Check.True(LitColumns(shortText.Frames[0].Image) > 20, "the first frame shows the text (thumbnail)");
        Check.True(shortText.Frames.All(f => f.Image.Width == 240 && f.Image.Height == 135), "frames are screen-sized");

        using var longText = ScreenTemplates.Banner(new BannerSpec(new string('W', 120), System.Drawing.Color.White, System.Drawing.Color.Black), g);
        Check.Eq(g.MaxFrames, longText.Frames.Count, "a long text is squeezed into the screen's frames");
        Check.True(longText.Frames.All(f => f.DelayMs is >= 20 and <= 510 && f.DelayMs % 2 == 0), "delays the keyboard can store (2 ms units, up to 510)");
        Check.True(longText.Note is not null, "and the user is told it jumps");

        using var slow = ScreenTemplates.Banner(new BannerSpec("Hi", System.Drawing.Color.White, System.Drawing.Color.Black, Speed: BannerSpeed.Slow), g);
        double pxPerSec(ScreenTemplates.Result r) => (240 + 1.0) / (r.Frames.Count * r.Frames[0].DelayMs / 1000.0);
        Check.True(pxPerSec(slow) < pxPerSec(shortText), "slow moves fewer pixels a second");
    }

    private static void BannerStill()
    {
        var g = KeyboardModel.Ak980.Lcd;
        using var r = ScreenTemplates.Banner(new BannerSpec("Back in 5 minutes, grabbing coffee", System.Drawing.Color.White, System.Drawing.Color.Black, Scroll: false), g);
        Check.Eq(1, r.Frames.Count, "one frame");
        var b = r.Frames[0].Image;
        Check.True(LitColumns(b) > 100, "text spread over the screen");
        bool edgeLit = Enumerable.Range(0, 135).Any(y => b.GetPixel(0, y).R > 128 || b.GetPixel(239, y).R > 128)
                       || Enumerable.Range(0, 240).Any(x => b.GetPixel(x, 0).R > 128 || b.GetPixel(x, 134).R > 128);
        Check.True(!edgeLit, "nothing cut off at the edges");
    }

    private static void Slideshow()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"kbstudio-slides-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var files = new List<string>();
            foreach (var (name, color, w, h) in new[] { ("a", System.Drawing.Color.Red, 400, 400), ("b", System.Drawing.Color.Lime, 1920, 1080), ("c", System.Drawing.Color.Blue, 100, 300) })
            {
                using var bmp = new System.Drawing.Bitmap(w, h);
                using (var gr = System.Drawing.Graphics.FromImage(bmp)) gr.Clear(color);
                var path = Path.Combine(dir, name + ".png");
                bmp.Save(path);
                files.Add(path);
            }
            var g = KeyboardModel.F108Pro.Lcd;
            using var r = ScreenTemplates.Slideshow(files, 3, fill: false, System.Drawing.Color.Black, g);
            Check.Eq(18, r.Frames.Count, "3 pictures × 3 s = 18 frames of 500 ms");
            Check.True(r.Frames.All(f => f.DelayMs == 500), "500 ms each");
            Check.Eq(System.Drawing.Color.Red.ToArgb(), r.Frames[0].Image.GetPixel(120, 67).ToArgb(), "first picture first");
            Check.Eq(System.Drawing.Color.Black.ToArgb(), r.Frames[0].Image.GetPixel(5, 67).ToArgb(), "a square picture gets side bars");
            Check.Eq(System.Drawing.Color.Lime.ToArgb(), r.Frames[6].Image.GetPixel(120, 67).ToArgb(), "second picture after 3 s");
            Check.Eq(System.Drawing.Color.Blue.ToArgb(), r.Frames[17].Image.GetPixel(120, 67).ToArgb(), "third picture last");

            using var filled = ScreenTemplates.Slideshow(files, 1, fill: true, System.Drawing.Color.Black, g);
            Check.Eq(System.Drawing.Color.Red.ToArgb(), filled.Frames[0].Image.GetPixel(2, 67).ToArgb(), "fill: no bars");

            using var single = ScreenTemplates.Slideshow(files.Take(1).ToList(), 5, fill: false, System.Drawing.Color.Black, g);
            Check.Eq(1, single.Frames.Count, "one picture is one frame (no repeats to upload)");

            using var tooLong = ScreenTemplates.Slideshow(files, 30, fill: false, System.Drawing.Color.Black, g);
            Check.Eq(2, tooLong.Frames.Count / 60, "only 2 pictures of 30 s fit into 141 frames");
            Check.True(tooLong.Note is not null && tooLong.Frames.Count <= g.MaxFrames, "and the user is told");
        }
        finally { Directory.Delete(dir, true); }
    }


    private static void CopyFlash()
    {
        // Sampled every 40 ms, like the live loop: C must go on and off twice, so it shows on any key color.
        var frames = Enumerable.Range(0, 30).Select(i => LiveEngine.CopyFlash(i * 0.04)).ToList();
        var blinking = frames.Take(15).ToList(); // the first 0.6 s
        int rises = blinking.Zip(blinking.Skip(1)).Count(p => p.First.Key < 0.5 && p.Second.Key >= 0.5);
        Check.Eq(1.0, frames[0].Key, "C lights up at once");
        Check.Eq(1, rises, "one more blink after the first one, while blinking");
        Check.True(frames.Take(15).All(f => f.Others < 0.5), "the rest of the keyboard is dimmed while C blinks");
        Check.True(LiveEngine.CopyFlash(0.95).Key < 0.2 && LiveEngine.CopyFlash(0.95).Others > 0.9, "almost back at the end");
        Check.Eq((0.0, 1.0), LiveEngine.CopyFlash(LiveEngine.CopyFlashLength), "over after the flash");
        Check.Eq((0.0, 1.0), LiveEngine.CopyFlash(-0.1), "nothing before the copy");
    }

    private static void CpuMeterFill()
    {
        var idle = new Rgb(1, 1, 1);
        var busy = new Rgb(0.35, 0, 1);
        int Lit(double load) => Enumerable.Range(0, 21).Count(i => LiveEngine.CpuMeterKey(idle, busy, load, i / 20.0) is var c && Math.Max(c.R, Math.Max(c.G, c.B)) > 0.5);
        Check.True(Lit(0) <= 1, $"idle: nothing lit ({Lit(0)} of 21)");
        Check.True(Lit(0.03) is >= 3 and <= 6, $"3% load is visible ({Lit(0.03)} of 21)");
        Check.True(Lit(0.10) > Lit(0.03) && Lit(0.25) > Lit(0.10) && Lit(1) > Lit(0.25), "more load, more keys");
        Check.Eq(21, Lit(1), "full load fills the keyboard");
        var dark = LiveEngine.CpuMeterKey(idle, busy, 0.1, 1.0);
        Check.True(dark.R is > 0 and < 0.15, "unlit keys stay dimly on");
        var rightEnd = LiveEngine.CpuMeterKey(idle, busy, 1, 1.0);
        Check.True(Math.Abs(rightEnd.R - busy.R) < 0.01 && Math.Abs(rightEnd.B - busy.B) < 0.01, "the far end shows the busy color");
    }


    private static void ShortcutGroups()
    {
        Check.Eq(ModifierGroup.Ctrl, Shortcuts.Group(ctrl: true, shift: false, alt: false, win: false), "Ctrl");
        Check.Eq(ModifierGroup.CtrlShift, Shortcuts.Group(ctrl: true, shift: true, alt: false, win: false), "Ctrl+Shift");
        Check.Eq(ModifierGroup.Win, Shortcuts.Group(ctrl: false, shift: false, alt: false, win: true), "Win");
        Check.Eq(ModifierGroup.WinShift, Shortcuts.Group(ctrl: false, shift: true, alt: false, win: true), "Win+Shift");
        Check.Eq(ModifierGroup.Alt, Shortcuts.Group(ctrl: false, shift: false, alt: true, win: false), "Alt");
        Check.Eq(ModifierGroup.None, Shortcuts.Group(ctrl: true, shift: false, alt: true, win: false), "Ctrl+Alt is AltGr");
        Check.Eq(ModifierGroup.None, Shortcuts.Group(ctrl: false, shift: true, alt: true, win: false), "Alt+Shift switches language");
        Check.Eq(ModifierGroup.None, Shortcuts.Group(ctrl: false, shift: true, alt: false, win: false), "Shift alone");
        Check.Eq(ModifierGroup.None, Shortcuts.Group(ctrl: false, shift: false, alt: false, win: false), "nothing held");

        // Every shortcut is a key on the F108 Pro (a full-size board; on smaller ones a missing key simply stays dark), once per group.
        foreach (var model in new[] { KeyboardModel.F108Pro })
        {
            var codes = KeyboardLayout.Load(model).Keys.Select(k => k.Code).ToHashSet();
            foreach (var (group, list) in Shortcuts.Groups)
            {
                foreach (var s in list) Check.True(codes.Contains(s.Code), $"{model.Name}: {Shortcuts.Title(group)} {s.Key} is on the keyboard");
                Check.Eq(list.Count, list.Select(s => s.Code).Distinct().Count(), $"{Shortcuts.Title(group)}: no key twice");
                foreach (var m in Shortcuts.ModifierKeys(group).Where(codes.Contains)) Check.True(list.All(s => s.Code != m), "shortcut keys aren't modifiers");
            }
        }
        Check.True(Shortcuts.Groups[ModifierGroup.Ctrl].Any(s => s is { Key: "C", Action: "Copy", Code: 0x06 }), "Ctrl+C is copy on the C key");
    }

    private static void LanguageKeys()
    {
        var winSpace = new[] { Shortcuts.LeftWin, Shortcuts.RightWin, 0x2C };
        Check.True(winSpace.All(SystemSignals.LanguageSwitchKeys(null).Contains), "Win+Space always");
        Check.True(SystemSignals.LanguageSwitchKeys(null).Contains(Shortcuts.LeftAlt) && SystemSignals.LanguageSwitchKeys("1").Contains(Shortcuts.LeftShift), "default and 1: Alt+Shift");
        Check.True(SystemSignals.LanguageSwitchKeys("2").Contains(Shortcuts.LeftCtrl) && !SystemSignals.LanguageSwitchKeys("2").Contains(Shortcuts.LeftAlt), "2: Ctrl+Shift");
        Check.Eq(3, SystemSignals.LanguageSwitchKeys("3").Count, "3: only Win+Space");
        Check.True(SystemSignals.LanguageSwitchKeys("4").Contains(0x35), "4: the ` key");
    }

    private static void VolumeLights()
    {
        var s = new LiveSettings { VolumeApps = new(StringComparer.OrdinalIgnoreCase) { ["spotify"] = new("#1DB954"), ["discord"] = new("#5865F2", "#FFFF00", "#FF00FF") } };
        Check.Eq(("#33FF66", "#FFFFFF", "#FF0000"), s.VolumeColorsFor(null), "Windows volume");
        Check.Eq(("#2659FF", "#FFFFFF", "#FF0000"), s.VolumeColorsFor("wow"), "an app without its own colors");
        Check.Eq(("#5865F2", "#FFFF00", "#FF00FF"), s.VolumeColorsFor("Discord"), "an app's own colors, any case");
        Check.Eq(("#1DB954", "#00FFFF", "#FF0000"), (s with { VolumeMaxColor = "#00FFFF" }).VolumeColorsFor("spotify"), "flash colors it doesn't set follow the common ones");
        var back = System.Text.Json.JsonSerializer.Deserialize<LiveSettings>(System.Text.Json.JsonSerializer.Serialize(s))!;
        Check.Eq(s.VolumeColorsFor("discord"), back.VolumeColorsFor("DISCORD"), "round trip");
        var game = new LiveSettings { VolumeApps = new(StringComparer.OrdinalIgnoreCase) { ["palworld|palworld-win64-shipping"] = new("#111111", Name: "Palworld"), ["palworld"] = new("#222222") } };
        Check.Eq("#111111", game.VolumeColorsFor("Palworld-Win64-Shipping").Level, "a game's other program");
        Check.Eq("#222222", game.VolumeColorsFor("palworld").Level, "a program's own row wins");
        Check.Eq("#2659FF", game.VolumeColorsFor("pal").Level, "part of a name is no match");
        Check.Eq("#2659FF", System.Text.Json.JsonSerializer.Deserialize<LiveSettings>("""{"VolumeAlert":true}""")!.VolumeColorsFor("discord").Level, "an older file gets the defaults");

        var look = s.VolumeColorsFor("discord");
        Rgb Key(float level, bool muted, int end, double left, int i) => LiveEngine.VolumeKeyColor(look, level, muted, end, left, i, 10);
        Check.Eq(Rgb.Parse("#5865F2"), Key(0.5f, false, 0, 0, 4), "50%: key 5 is lit");
        Check.Eq(new Rgb(0.05, 0.05, 0.05), Key(0.5f, false, 0, 0, 5), "50%: key 6 isn't");
        Check.Eq(Rgb.Parse("#FFFF00"), Key(1, false, 1, 0.55, 0), "past max: its max color");
        Check.Eq(Rgb.Parse("#5865F2"), Key(1, false, 1, 0.4, 0), "blinking: the level between flashes");
        Check.Eq(Rgb.Parse("#FF00FF"), Key(0, false, -1, 0.55, 0), "past min: its min color");
        Check.Eq(new Rgb(0.6, 0, 0), Key(1, true, 0, 0, 0), "muted: dark red");
    }

    private static void AlertSettings()
    {
        var s = new LiveSettings { AttentionColors = new(StringComparer.OrdinalIgnoreCase) { ["discord"] = "#5865F2" } };
        Check.Eq("#5865F2", AttentionWatcher.ColorFor(s, "Discord"), "an app's color, any case");
        Check.Eq<string?>(null, AttentionWatcher.ColorFor(s, "notepad"), "other apps: the default color");
        Check.Eq<string?>(null, AttentionWatcher.ColorFor(s, null), "unknown app");
        Check.True(!new LiveSettings().AnyAlert, "everything off by default");
        Check.True(new LiveSettings { LockedGlow = true }.AnyAlert && new LiveSettings { ShortcutHelper = true }.AnyAlert, "new alerts count as alerts");

        // A settings file from before these alerts: they're off, the app colors get the defaults.
        var old = System.Text.Json.JsonSerializer.Deserialize<LiveSettings>("""{"Speed":3,"CapsLockAlert":true}""")!;
        Check.True(old.CapsLockAlert && !old.ShortcutHelper && !old.LockedGlow && old.MainLanguage is null, "old file: new alerts off");
        Check.True(old.AttentionColors.ContainsKey("discord"), "old file: default app colors");
        var json = System.Text.Json.JsonSerializer.Serialize(s with { NumLockAlert = true, MainLanguage = "bg-BG" });
        Check.True(!json.Contains("AnyAlert"), "the computed flag isn't saved");
        var back = System.Text.Json.JsonSerializer.Deserialize<LiveSettings>(json)!;
        Check.True(back.NumLockAlert && back.MainLanguage == "bg-BG" && back.AttentionColors.Count == 1, "round trip");
        Check.Eq("#5865F2", AttentionWatcher.ColorFor(back, "DISCORD"), "loaded colors match any case");

        // Chosen shortcuts, language colors, old files get the defaults.
        var hidden = new List<string> { Shortcuts.Id(ModifierGroup.Ctrl, Shortcuts.Groups[ModifierGroup.Ctrl][0]) };
        Check.True(Shortcuts.Shown(ModifierGroup.Ctrl, hidden).All(sc => sc.Key != "C") && Shortcuts.Shown(ModifierGroup.Ctrl, hidden).Any(sc => sc.Key == "V"), "a hidden shortcut doesn't light up, the others do");
        Check.Eq(Shortcuts.Groups[ModifierGroup.Win].Count, Shortcuts.Shown(ModifierGroup.Win, hidden).Count(), "hiding Ctrl+C leaves Win alone");
        Check.Eq(0, Shortcuts.Shown(ModifierGroup.None, null).Count(), "nothing held, nothing shown");
        var langs = new LiveSettings { LanguageColors = new() { ["bg-BG"] = "#00FF00" }, LanguageColor = "#FF00FF" };
        Check.Eq("#00FF00", LiveEngine.LanguageColorFor(langs, "BG-bg"), "a language's own color");
        Check.Eq("#FF00FF", LiveEngine.LanguageColorFor(langs, "de-DE"), "other languages");
        Check.Eq("#FF00FF", LiveEngine.LanguageColorFor(langs, null), "unknown language");
        Check.True(old.HiddenShortcuts.Count == 0 && old.ShortcutDim == 8 && old.LockedLevel == 15 && old.NumLockColor == "#FF9E00", "old file: default colors and levels");
        Check.Eq("#00D9FF", old.RemapColor, "old file: remapped keys stay cyan");

        // Live-only lighting is the default, and switched on once for settings saved before that (it can be turned off again).
        Check.True(new DeviceSettings().LiveOnlyLighting, "live-only lighting by default");
        var file = Path.Combine(DeviceSettings.Folder, $"{KeyboardModel.Ak980.Id}.json");
        string? saved = File.Exists(file) ? File.ReadAllText(file) : null;
        try
        {
            Directory.CreateDirectory(DeviceSettings.Folder);
            File.WriteAllText(file, """{"LiveOnlyLighting":false,"StockKeysImported":true}""");
            Check.True(DeviceSettings.Load(KeyboardModel.Ak980).LiveOnlyLighting, "older settings: live-only switched on");
            File.WriteAllText(file, """{"LiveOnlyLighting":false,"LiveOnlyDefaulted":true,"StockKeysImported":true}""");
            Check.True(!DeviceSettings.Load(KeyboardModel.Ak980).LiveOnlyLighting, "turned off by the user: stays off");

            // Never written by the app: not "not sent" as loaded, but edits after that are (the bar offers to send them).
            File.WriteAllText(file, """{"StockKeysImported":true}""");
            var fresh = DeviceSettings.Load(KeyboardModel.Ak980);
            Check.True(!fresh.NotSent().Contains(SetupSection.Options), "unknown options: nothing to send yet");
            fresh.KeyboardOptions = fresh.KeyboardOptions with { DisableWinKey = !fresh.KeyboardOptions.DisableWinKey };
            Check.True(fresh.NotSent().Contains(SetupSection.Options), "changed options are offered by the bar");
        }
        finally
        {
            if (saved is null) File.Delete(file);
            else File.WriteAllText(file, saved);
        }
    }

    // ------------------------------------------------------------ music visualizer

    private static double[] Bars(Spectrum s) => Enumerable.Range(0, 24).Select(b => s.Band((b + 0.5) / 24)).ToArray();

    /// <summary>Feeds 40 frames (1.6 s) of a signal and returns the spectrum.</summary>
    private static Spectrum Play(Func<int, double> signal, double volume, Spectrum? s = null, int frames = 40)
    {
        s ??= new Spectrum();
        var audio = new LoopbackCapture();
        var block = new float[1920]; // 40 ms at 48 kHz
        for (int f = 0; f < frames; f++)
        {
            for (int i = 0; i < block.Length; i++) block[i] = (float)signal(f * block.Length + i);
            audio.Feed(block);
            s.Update(audio, 5, volume);
        }
        return s;
    }

    private static Func<int, double> Tone(double hz, double amp) => i => amp * Math.Sin(2 * Math.PI * hz * i / 48000);

    private static void SpectrumPitch()
    {
        int Loudest(double hz) { var b = Bars(Play(Tone(hz, 0.5), 1)); return Array.IndexOf(b, b.Max()); }
        int low = Loudest(80), mid = Loudest(1000), high = Loudest(8000);
        Check.True(low < 7 && mid is > 9 and < 17 && high > 18, $"loudest bars: 80 Hz → {low}, 1 kHz → {mid}, 8 kHz → {high} (of 24)");

        // Discord pitch bars: 4 columns over voices (80 Hz .. 5 kHz); a deep voice fills the left one, a sharp "s" the right one.
        int Column(double hz)
        {
            var s = Play(Tone(hz, 0.3), 1, new Spectrum(80, 5000));
            var cols = Enumerable.Range(0, 4).Select(c => s.Range(c / 4.0, (c + 1) / 4.0)).ToArray();
            return Array.IndexOf(cols, cols.Max());
        }
        int deep = Column(120), sharp = Column(4000);
        Check.True(deep == 0 && sharp == 3, $"voice columns: 120 Hz → {deep}, 4 kHz → {sharp} (of 4)");
    }

    private static void SpectrumSilence()
    {
        var rng = new Random(1);
        Check.True(Bars(Play(_ => 0, 1)).Max() == 0, "digital silence");
        var hiss = Play(_ => (rng.NextDouble() * 2 - 1) * 0.0017, 1);
        Check.True(!hiss.Sounding && Bars(hiss).Max() < 0.05, "faint hiss (−60 dB) is silence, not blown up into bars");
        var muted = Play(Tone(1000, 0.5), 0);
        Check.True(!muted.Sounding && Bars(muted).Max() < 0.05, "muted");
    }

    private static void SpectrumVolume()
    {
        double full = Bars(Play(Tone(1000, 0.5), 1)).Max(), quarter = Bars(Play(Tone(1000, 0.5), 0.25)).Max(), tenth = Bars(Play(Tone(1000, 0.5), 0.1)).Max();
        Check.True(full > 0.95 && quarter is > 0.6 and < 0.85 && tenth is > 0.2 and < 0.4, $"tallest bar at 100% / 25% / 10% volume: {full:0.00} / {quarter:0.00} / {tenth:0.00}");

        // The wave: loud, then quiet. A moment later the loud part has moved to the left (older), the right (now) is low.
        var wave = Play(Tone(1000, 0.5), 1, frames: 20);
        Play(_ => 0, 1, wave, frames: 20);
        Check.True(wave.LevelAgo(0.6) > 0.5 && wave.LevelAgo(0) < 0.2, $"wave: older {wave.LevelAgo(0.6):0.00}, now {wave.LevelAgo(0):0.00}");
    }

    private static void SpectrumLevel()
    {
        var s = Play(Tone(440, 0.5), 1);
        Check.True(s.Level > 0.9, $"loud part → loud color ({s.Level:0.00})");
        double before = s.Level;
        Play(Tone(440, 0.16), 1, s, frames: 1);
        Check.True(before - s.Level < 0.1, $"a sudden drop fades instead of jumping ({before:0.00} → {s.Level:0.00})");
        Play(Tone(440, 0.16), 1, s, frames: 25);
        Check.True(s.Level is > 0.35 and < 0.65, $"a part 10 dB quieter sits in between ({s.Level:0.00})");
        Play(_ => 0, 1, s, frames: 50);
        Check.True(s.Level < 0.03, $"silence → quiet color ({s.Level:0.00})");
    }

    private static void NewVersions()
    {
        Check.Eq(new Version(1, 4, 0), ReleaseCheck.LatestFrom("{\"tag_name\":\"v1.4\"}"), "v1.4");
        Check.Eq(ReleaseCheck.Parse("1.3.0"), ReleaseCheck.Parse("v1.3"), "v1.3 is 1.3.0");
        Check.True(ReleaseCheck.Parse("v1.10") > ReleaseCheck.Parse("v1.9.5"), "1.10 is newer than 1.9.5");
        foreach (var junk in new[] { "", "<html>", "[]", "{}", "{\"tag_name\":null}", "{\"tag_name\":\"nightly\"}" })
            Check.Eq(null, ReleaseCheck.LatestFrom(junk), $"junk: {junk}");
        var now = new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);
        Check.True(ReleaseCheck.IsDue(null, now), "never checked");
        Check.True(!ReleaseCheck.IsDue(now.AddHours(-23), now), "not yet a day");
        Check.True(ReleaseCheck.IsDue(now.AddHours(-24), now), "a day later");
        Check.True(ReleaseCheck.IsDue(now.AddDays(3), now), "clock set back");
    }

    private static void FnFixedKeys()
    {
        var model = KeyboardModel.F108Pro;
        var keys = Sonix.Keyboard.Layout.KeyboardLayout.Load(model).Keys;
        string Names(IReadOnlyDictionary<int, string> d) => string.Join(" ", keys.Where(k => d.ContainsKey(k.Code)).Select(k => k.Name));
        Check.Eq("Esc ~` !1 @2 #3 $4 Tab Q W E R |\\ Shift Z /? Shift ↑ Ctrl Alt Alt Ctrl ← ↓ →", Names(model.FnFixedKeys), "blocked, each once");
        Check.Eq("F6 F7 F8 F9 F10 F11 F12 Win", Names(model.FnMaybeUsed), "allowed with a note");
        Check.True(!model.FnFixedKeys.Keys.Intersect(model.FnMaybeUsed.Keys).Any(), "in one list only");
        Check.Eq(0, KeyboardModel.Ak980.FnFixedKeys.Count, "AK980: not known, nothing blocked");
    }
}
