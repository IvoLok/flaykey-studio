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
        ("alerts: the copy flash blinks twice on a dimmed keyboard, then fades back", CopyFlash),
        ("alerts: held modifiers pick the right shortcuts", ShortcutGroups),
        ("alerts: language switch keys follow the Windows setting", LanguageKeys),
        ("alerts: app colors and old settings files", AlertSettings),
        ("profiles: app names are normalized", AppNames),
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
}
