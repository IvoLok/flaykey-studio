using System.Text.Json;
using KeyboardStudio.Services;
using KeyboardStudio.Services.Layers;
using Sonix.Keyboard;

namespace KeyboardStudio.Tests;

/// <summary>The software layers' state machine (no hook, no SendInput).</summary>
internal static class LayerTests
{
    public static IEnumerable<(string, Action)> All() =>
    [
        ("Layers: holding the layer key gives its layer; release undoes the output", HoldLayerKey),
        ("Layers: Fn + 1–5 (F13–F17) switch and toggle, only when chosen", FnNumbers),
        ("Layers: tap/hold key: tap, hold by time, hold by another key", TapHold),
        ("Layers: fast typing over a typed hold key types every letter in order", FastTyping),
        ("Layers: a key's release follows its press across layer changes", ReleaseFollowsPress),
        ("Layers: AltGr's fake Ctrl is kept away while Right Alt is a hold key", FakeCtrl),
        ("Layers: keys a layer doesn't change fall back to the normal layer", Fallback),
        ("Layers: held remapped keys repeat; ReleaseAll lets go", RepeatAndReleaseAll),
        ("Layers: locking or sleeping doesn't leave a key held", LockLosesReleases),
        ("Knob: rewind / fast-forward stays inside the song", Seeking),
        ("Knob: setting the timer", KnobTimer),
        ("Layers: settings survive settings.json", SettingsRoundTrip),
        ("Layers: hold keys and the double tap", HoldKeysOnly),
        ("Layers: Menu and Win as hold keys open nothing on a double tap", MenuDoubleTap),
        ("Layers: an older stay-on key becomes a hold key", OldStayOnKey),
        ("Layers: typing keys can't hold a layer", TypingKeys),
        ("Layers: a macro key starts on press and gets its release (for while-held macros)", MacroKey),
    ];

    private const int Menu = 0x65, CapsLock = 0x39, A = 0x04, C = 0x06, J = 0x0D, Esc = 0x29;
    private static readonly KeyAction Left = new() { Kind = KeyActionKind.Key, Code = 0x50 };
    private static readonly KeyAction EscKey = new() { Kind = KeyActionKind.Key, Code = Esc };
    private static readonly KeyAction Ctrl = new() { Kind = KeyActionKind.Key, Code = 0xE0 };

    private static uint _t;

    private static LayerKeyEvent Ev(int code, bool down, int vk = 0, int scan = 0) => new(vk == 0 ? code : vk, scan, false, down, code, _t += 10);

    private static LayerSettings Cfg(Action<LayerSettings>? change = null)
    {
        var s = new LayerSettings { Enabled = true };
        s.Normalize();
        s.Layers[0].Keys[Menu] = new SoftKey { HoldLayer = 1 };
        s.Layers[1].Keys[J] = new SoftKey { Tap = Left };
        change?.Invoke(s);
        return s;
    }

    private static void Swallowed(LayerDecision d, string what) => Check.True(d.Swallow, what + " is kept from Windows");
    private static void Passed(LayerDecision d, string what)
    {
        Check.True(!d.Swallow, what + " goes through");
        Check.Eq(0, d.Outputs.Count, what + " sends nothing extra");
    }

    private static void Outputs(LayerDecision d, string what, params LayerOutput[] expected) => Outputs(d.Outputs, what, expected);

    private static void Outputs(IReadOnlyList<LayerOutput> actual, string what, params LayerOutput[] expected)
    {
        Check.Eq(string.Join(", ", expected.Select(Show)), string.Join(", ", actual.Select(Show)), what);
    }

    private static string Show(LayerOutput o) => o switch
    {
        ActionKey a => $"{a.Action.Describe()} {(a.Down ? "down" : "up")}",
        RawKey r => $"raw {r.Vk:X2} {(r.Down ? "down" : "up")}",
        AppActionKey a => $"{a.Spec} {(a.Down ? "down" : "up")}",
        FlareKey f => $"flare {f.Id}",
        _ => "?",
    };

    private static void MenuDoubleTap()
    {
        const int LeftWin = 0xE3, RightWin = 0xE7, Shift = 0xE1;
        foreach (int key in new[] { Menu, LeftWin, RightWin })
        {
            LayerCore New() => new(Cfg(s => { s.Layers[0].Keys.Clear(); s.Layers[0].Keys[key] = new SoftKey { HoldLayer = 1 }; }));
            LayerOutput Raw(int code, bool down) => new RawKey(code, 0, false, down);
            void Tap(LayerCore c, string what) { Outputs(c.OnKey(Ev(key, true)), what + ": press"); Outputs(c.OnKey(Ev(key, false)), what + ": release"); }

            var core = New();
            Tap(core, "first tap");
            Tap(core, "second tap");
            Check.Eq(1, core.LockedLayer, "locked without opening anything");
            Outputs(core.OnTimer(_t + 1000), "nothing comes later either");
            Tap(core, "one tap goes back");
            Check.Eq(0, core.LockedLayer, "normal again");
            Outputs(core.OnTimer(_t + 1000), "going back opens nothing");

            core = New();
            Tap(core, "single tap");
            uint due = _t + LayerCore.DoubleTapMs;
            Check.Eq(due, core.TimerDue ?? 0, "waits for a second tap");
            Outputs(core.OnTimer(due - 1), "not yet");
            Outputs(core.OnTimer(due), "then it opens", Raw(key, true), Raw(key, false));
            Outputs(core.OnTimer(due + 1000), "once");
            _t = due + 1000;

            core = New();
            Tap(core, "tap, then a letter");
            Outputs(core.OnKey(Ev(A, true)), "the tap goes first", Raw(key, true), Raw(key, false), Raw(A, true));
            core.OnKey(Ev(A, false));
            Tap(core, "a tap after that");
            Check.Eq(0, core.LockedLayer, "is a first one again");

            core = New();
            Tap(core, "tap, then hold");
            core.OnKey(Ev(key, true));
            Outputs(core.OnTimer(_t + 1000), "holding opens nothing");
            Check.Eq(1, core.ActiveLayer, "the layer is on while held");
            _t += 1000;
            core.OnKey(Ev(key, false));
            Check.Eq(0, core.ActiveLayer, "and off after");

            core = New();
            Tap(core, "a late second tap");
            _t += LayerCore.DoubleTapMs + 50; // the timer was late too
            Outputs(core.OnKey(Ev(key, true)), "the first one opens", Raw(key, true), Raw(key, false));
            core.OnKey(Ev(key, false));
            Check.Eq(0, core.LockedLayer, "two slow taps don't lock");

            core = New();
            Passed(core.OnKey(Ev(Shift, true)), "Shift");
            core.OnKey(Ev(key, true));
            Outputs(core.OnKey(Ev(key, false)), "with Shift held: at once", Raw(key, true), Raw(key, false));
        }
    }

    private static void HoldLayerKey()
    {
        var core = new LayerCore(Cfg());
        Swallowed(core.OnKey(Ev(Menu, true)), "Menu");
        var d = core.OnKey(Ev(J, true));
        Check.Eq(1, core.ActiveLayer, "layer while Menu is held");
        Swallowed(d, "J on layer 1");
        Outputs(d, "J on layer 1", new ActionKey(Left, true));
        Outputs(core.OnKey(Ev(J, false)), "J released", new ActionKey(Left, false));
        Swallowed(core.OnKey(Ev(Menu, false)), "Menu release");
        Check.Eq(0, core.ActiveLayer, "back to normal after letting go");
        Passed(core.OnKey(Ev(J, true)), "J on normal");
        Passed(core.OnKey(Ev(J, false)), "J release on normal");
    }

    private static void MacroKey()
    {
        var macro = new KeyAction { Kind = KeyActionKind.Macro, MacroIndex = 2, MacroMode = MacroPlayMode.Hold };
        var core = new LayerCore(Cfg(s => s.Layers[1].Keys[C] = new SoftKey { Tap = macro }));
        core.OnKey(Ev(Menu, true));
        var d = core.OnKey(Ev(C, true));
        Swallowed(d, "C on layer 1");
        Outputs(d, "macro key down", new ActionKey(macro, true));
        Outputs(core.OnKey(Ev(C, true)), "held: no repeats", []);
        Outputs(core.OnKey(Ev(C, false)), "macro key up", new ActionKey(macro, false));
        core.OnKey(Ev(Menu, false));
    }

    /// <summary>Keys as physical events ("N+" down, "N-" up, 10 ms apart); what Windows ends up seeing, in order.</summary>
    private static string Type(LayerCore core, string events)
    {
        var seen = new List<string>();
        void Add(IReadOnlyList<LayerOutput> outs)
        {
            foreach (var o in outs)
                seen.Add(o switch
                {
                    RawKey r => $"{Name(r.Vk)}{(r.Down ? "+" : "-")}",
                    ActionKey a => $"[{a.Action.Describe()}{(a.Down ? "+" : "-")}]",
                    _ => "?",
                });
        }
        foreach (var part in events.Split(' '))
        {
            if (part.StartsWith("wait")) { _t += uint.Parse(part[4..]); Add(core.OnTimer(_t)); continue; }
            var e = Ev(part[0] == '^' ? 0xE1 : part[0] - 'a' + 4, part[1] == '+');
            var d = core.OnKey(e);
            if (d.Swallow) Add(d.Outputs); else Add([new RawKey(e.Vk, e.Scan, e.Extended, e.Down)]);
        }
        return string.Join(" ", seen);
        static string Name(int vk) => vk == 0xE1 ? "^" : ((char)('a' + vk - 4)).ToString();
    }

    private static void FastTyping()
    {
        const int N = 0x11;
        LayerCore New() => new(Cfg(s => { s.Layers[0].Keys[N] = new SoftKey { HoldLayer = 1 }; s.Layers[0].Keys[A] = new SoftKey { Hold = Ctrl }; }));
        var core = New();
        Check.Eq("n+ n- o+ o-", Type(core, "n+ o+ n- o-"), "n, then o before n is up");
        Check.Eq("i+ n+ n- i- g+ g-", Type(core, "i+ n+ i- g+ n- g-"), "ing, all overlapping");
        Check.Eq("^+ n+ n- ^- o+ o-", Type(core, "^+ n+ ^- o+ n- o-"), "capital N: Shift let go early still counts");
        Check.Eq("n+ n- a+ a- n+ n-", Type(core, "n+ a+ n- n+ a- n-"), "nan, two tap/hold keys overlapping");
        Check.Eq(0, core.LockedLayer, "typing nan is no double tap");
        Check.Eq("[Left+] [Left-]", Type(core, "n+ j+ j- n-"), "j pressed and let go while n is down: the layer's job");
        Check.Eq("[Left+] [Left-]", Type(core, "n+ j+ wait200 n- j-"), "n held for the hold time: the layer's job");
        Check.Eq("n+ n- j+ j-", Type(core, "n+ j+ n- j-"), "n let go first: typed");
        Check.Eq("[LCtrl+] c+ c- [LCtrl-]".Replace("LCtrl", Ctrl.Describe()), Type(core, "a+ c+ c- a-"), "a held as Ctrl");
        // Auto-repeat of a waiting key adds nothing; layers turned off meanwhile lose nothing.
        Check.Eq("n+ n- o+ o-", Type(core, "n+ o+ o+ n- o-"), "o repeating while it waits");
        Type(core, "i+ n+ i- o+");
        Outputs(core.ReleaseAll(), "turned off while keys wait", new RawKey(0x0C, 0, false, false), new RawKey(0x12, 0, false, true));

        // Random fast typing: every press reaches Windows once, in the order pressed, and nothing stays down.
        var rnd = new Random(7);
        for (int round = 0; round < 3000; round++)
        {
            core = New();
            var down = new List<char>();
            var typed = new List<char>();
            var ev = new List<string>();
            for (int i = 0; i < 12; i++)
            {
                var free = "nabeot".Where(c => !down.Contains(c)).ToList();
                char c = free[rnd.Next(free.Count)];
                ev.Add(c + "+"); down.Add(c); typed.Add(c);
                // Fast typists let go in the order they pressed, with one or two keys overlapping.
                while (down.Count > rnd.Next(1, 3)) { ev.Add(down[0] + "-"); down.RemoveAt(0); }
            }
            ev.AddRange(down.Select(c => c + "-"));
            var got = Type(core, string.Join(" ", ev)).Split(' ');
            Check.Eq(string.Concat(typed), string.Concat(got.Where(g => g.EndsWith('+')).Select(g => g[0])), "typed " + string.Join(" ", ev));
            Check.Eq(typed.Count, got.Count(g => g.EndsWith('-')), "every key let go");
        }
    }

    private static void OldStayOnKey()
    {
        LayerSettings Old(LayerSwitch sw, bool on) => new() { Enabled = on, Switch = sw, LayerKey = Menu, HoldLayer = 2 };
        var s = Old(LayerSwitch.LayerKey, true);
        s.Normalize();
        Check.Eq(new SoftKey { HoldLayer = 2 }, s.Layers[0].Keys[Menu], "holds the layer it gave");
        Check.Eq(LayerSwitch.None, s.Switch, "no stay-on key left");
        s.Layers[0].Keys.Remove(Menu);
        s.Normalize();
        Check.Eq(0, s.Layers[0].Keys.Count, "converted once: removing it later sticks");
        s = Old(LayerSwitch.Both, true);
        s.Normalize();
        Check.Eq(LayerSwitch.FnNumbers, s.Switch, "Fn + 1–5 stays");
        Check.Eq(2, s.Layers[0].Keys[Menu].HoldLayer ?? 0, "and the key is converted");
        s = Old(LayerSwitch.LayerKey, false);
        s.Normalize();
        Check.Eq(0, s.Layers[0].Keys.Count, "layers never used: Menu stays an ordinary key");
        s = Old(LayerSwitch.None, true);
        s.Normalize();
        Check.Eq(0, s.Layers[0].Keys.Count, "stay-on key not chosen: nothing added");
    }

    private static void TypingKeys()
    {
        foreach (int no in new[] { 0x04, 0x11, 0x1D, 0x1E, 0x27, 0x28, 0x2A, 0x2C, 0x36, 0x37 }) Check.True(LayerSettings.IsTypingKey(no), $"blocked {no:X2}");
        foreach (int ok in new[] { 0x39, 0xE6, 0x65, 0xE4, 0x35, 0x2B, 0x49, 0x48, 0x3A, 0x45 }) Check.True(!LayerSettings.IsTypingKey(ok), $"allowed {ok:X2}");
    }

    private static void HoldKeysOnly()
    {
        const int Tilde = 0x35;
        var core = new LayerCore(Cfg(s => { s.Layers[0].Keys.Remove(Menu); s.Layers[0].Keys[Tilde] = new SoftKey { HoldLayer = 1 }; }));
        Passed(core.OnKey(Ev(Menu, true)), "Menu with no job");
        Passed(core.OnKey(Ev(Menu, false)), "its release");
        Passed(core.OnKey(Ev(0x68, true)), "F13 with Fn + 1–5 off");
        Passed(core.OnKey(Ev(0x68, false)), "its release");
        Swallowed(core.OnKey(Ev(Tilde, true)), "~ down");
        _t += 200;
        Outputs(core.OnTimer(_t), "~ held long enough");
        Outputs(core.OnKey(Ev(J, true)), "~ held + J", new ActionKey(Left, true));
        Check.Eq(1, core.ActiveLayer, "layer 1 while ~ is held");
        Outputs(core.OnKey(Ev(J, false)), "J up", new ActionKey(Left, false));
        core.OnKey(Ev(Tilde, false));
        Check.Eq(0, core.ActiveLayer, "normal after letting go of ~");
        Swallowed(core.OnKey(Ev(Tilde, true)), "~ down again");
        Outputs(core.OnKey(Ev(Tilde, false)), "~ tapped types ~", new RawKey(Tilde, 0, false, true), new RawKey(Tilde, 0, false, false));
        // Double tap a hold-only key: it types itself twice (toggles end as they were) and its layer stays on.
        core.OnKey(Ev(Tilde, true));
        Outputs(core.OnKey(Ev(Tilde, false)), "second quick tap types ~ again", new RawKey(Tilde, 0, false, true), new RawKey(Tilde, 0, false, false));
        Check.Eq(1, core.LockedLayer, "double tap: layer 1 stays on");
        Outputs(core.OnKey(Ev(J, true)), "J on the locked layer", new ActionKey(Left, true));
        core.OnKey(Ev(J, false));
        core.OnKey(Ev(Tilde, true));
        Outputs(core.OnKey(Ev(Tilde, false)), "one tap while locked types nothing");
        Check.Eq(0, core.LockedLayer, "and goes back to normal");
        core.OnKey(Ev(Tilde, true));
        core.OnKey(Ev(Tilde, false));
        _t += LayerCore.DoubleTapMs + 100;
        core.OnKey(Ev(Tilde, true));
        core.OnKey(Ev(Tilde, false));
        Check.Eq(0, core.LockedLayer, "two slow taps don't lock");
        _t += 1000;
    }

    private static void FnNumbers()
    {
        var core = new LayerCore(Cfg());
        Passed(core.OnKey(Ev(0x69, true)), "F14 when Fn isn't chosen");
        core.OnKey(Ev(0x69, false));
        core.Settings = Cfg(s => s.Switch = LayerSwitch.FnNumbers);
        Swallowed(core.OnKey(Ev(0x69, true)), "F14 (Fn + 2)");
        Swallowed(core.OnKey(Ev(0x69, false)), "its release");
        Check.Eq(2, core.LockedLayer, "Fn + 2 = layer 2");
        core.OnKey(Ev(0x6C, true)); core.OnKey(Ev(0x6C, false));
        Check.Eq(5, core.LockedLayer, "Fn + 5 = layer 5");
        core.OnKey(Ev(0x6C, true)); core.OnKey(Ev(0x6C, false));
        Check.Eq(0, core.LockedLayer, "Fn + 5 again = normal");
        Passed(core.OnKey(Ev(0x6D, true)), "F18 isn't a layer");
    }

    private static void TapHold()
    {
        var core = new LayerCore(Cfg(s => s.Layers[0].Keys[CapsLock] = new SoftKey { Tap = EscKey, Hold = Ctrl }));
        // Tap.
        Swallowed(core.OnKey(Ev(CapsLock, true)), "Caps Lock down");
        Outputs(core.OnKey(Ev(CapsLock, false)), "Caps Lock tapped", new ActionKey(EscKey, true), new ActionKey(EscKey, false));
        // Hold by time.
        core.OnKey(Ev(CapsLock, true));
        Check.Eq(_t + 200, core.TimerDue ?? 0, "hold timer");
        Outputs(core.OnTimer(_t + 150), "before the hold time");
        Outputs(core.OnTimer(_t + 200), "held long enough", new ActionKey(Ctrl, true));
        Passed(core.OnKey(Ev(C, true)), "C while Ctrl is held");
        core.OnKey(Ev(C, false));
        Outputs(core.OnKey(Ev(CapsLock, false)), "Caps Lock released", new ActionKey(Ctrl, false));
        // Hold by another key: Ctrl first, then C, in that order.
        core.OnKey(Ev(CapsLock, true));
        var d = core.OnKey(Ev(C, true));
        Swallowed(d, "C (sent again after Ctrl)");
        Outputs(d, "Caps Lock + C", new ActionKey(Ctrl, true), new RawKey(C, 0, false, true));
        Passed(core.OnKey(Ev(C, false)), "C release");
        Outputs(core.OnKey(Ev(CapsLock, false)), "Caps Lock release", new ActionKey(Ctrl, false));
        // A tap/hold key without a tap job sends the key itself.
        core.Settings = Cfg(s => s.Layers[0].Keys[A] = new SoftKey { HoldLayer = 3 });
        core.OnKey(Ev(A, true));
        Outputs(core.OnKey(Ev(A, false)), "A tapped", new RawKey(A, 0, false, true), new RawKey(A, 0, false, false));
        core.OnKey(Ev(A, true));
        core.OnTimer(_t + 500);
        Check.Eq(3, core.ActiveLayer, "A held = layer 3");
        core.OnKey(Ev(A, false));
        Check.Eq(0, core.ActiveLayer, "A released");
        // A flare key: once per press (nothing on release), also as the tap part of a tap/hold key.
        core.Settings = Cfg(s => { s.Layers[0].Keys[A] = new SoftKey { TapFlare = "night" }; s.Layers[0].Keys[C] = new SoftKey { TapFlare = "cpu", Hold = Ctrl }; });
        Outputs(core.OnKey(Ev(A, true)), "flare key down", new FlareKey("night"));
        Outputs(core.OnKey(Ev(A, true)), "flare key repeat");
        Outputs(core.OnKey(Ev(A, false)), "flare key up");
        core.OnKey(Ev(C, true));
        Outputs(core.OnKey(Ev(C, false)), "flare tapped", new FlareKey("cpu"));
        // The Layers page keeps a key only while it has a job: a flare alone counts (it was dropped before).
        Check.True(!new SoftKey { TapFlare = "night" }.HasNoJob && new SoftKey().HasNoJob, "a flare-only key is kept");
        // One key, several flares: added and removed one at a time; old single-id settings read the same.
        var multi = new SoftKey { TapFlare = "night" }.WithFlare("caps", true).WithFlare("night", true);
        Check.True(multi.FlareIds.SequenceEqual(new[] { "caps", "night" }) || multi.FlareIds.SequenceEqual(new[] { "night", "caps" }), "two flares on one key, no duplicates");
        Check.True(multi.WithFlare("caps", false).TapFlare == "night" && multi.WithFlare("caps", false).WithFlare("night", false).HasNoJob, "removing the last flare leaves no job");
        core.Settings = Cfg(s => s.Layers[0].Keys[A] = new SoftKey { TapFlare = "night,caps" });
        Outputs(core.OnKey(Ev(A, true)), "a several-flare key sends them together", new FlareKey("night,caps"));
        core.OnKey(Ev(A, false));
        Check.Eq("Night dimming + Caps Lock alert", KeyboardStudio.Services.Live.FlareToggles.Names("night,caps"), "names of a key's flares");
        // App actions: on press, and on release too (push-to-talk); a tap of a tap/hold key does both at once.
        core.Settings = Cfg(s => { s.Layers[0].Keys[A] = new SoftKey { TapAction = "ptt" }; s.Layers[0].Keys[C] = new SoftKey { TapAction = "volup:discord", Hold = Ctrl }; });
        Outputs(core.OnKey(Ev(A, true)), "action key down", new AppActionKey("ptt", true));
        Outputs(core.OnKey(Ev(A, true)), "action key repeat: nothing");
        Outputs(core.OnKey(Ev(A, false)), "action key up", new AppActionKey("ptt", false));
        core.OnKey(Ev(C, true));
        Outputs(core.OnKey(Ev(C, false)), "action tapped", new AppActionKey("volup:discord", true), new AppActionKey("volup:discord", false));
        Check.True(!new SoftKey { TapAction = "mic" }.HasNoJob, "an action-only key is kept");
        Check.Eq(("open", "C:\\Games\\wow.exe"), KeyboardStudio.Services.AppActions.Parse("open:C:\\Games\\wow.exe"), "only the first colon splits");
        Check.Eq("App volume up: discord", KeyboardStudio.Services.AppActions.Describe("volup:discord"), "described");
        Check.True(KeyboardStudio.Services.AppActions.All.Select(a => a.Id).Distinct().Count() == KeyboardStudio.Services.AppActions.All.Count && KeyboardStudio.Services.AppActions.All.All(a => !a.Id.Contains(':')), "action ids are unique, without colons");
        // The knob: a layer's job, else the normal layer's, else the volume as usual.
        var knobCore = new LayerCore(Cfg(s => { s.Layers[0].Knob = null; s.Layers[1].Knob = "app:discord"; s.Layers[0].Keys[Menu] = new SoftKey { HoldLayer = 1 }; s.Layers[0].Keys[CapsLock] = new SoftKey { HoldLayer = 2 }; }));
        Check.True(knobCore.KnobJob is null, "normal: the knob is the volume");
        knobCore.OnKey(Ev(Menu, true)); knobCore.OnTimer(_t + 500);
        Check.Eq("app:discord", knobCore.KnobJob, "layer 1 held: its knob job");
        knobCore.OnKey(Ev(Menu, false));
        Outputs(Knob.Move("app:discord", -1), "turn left = Discord quieter", new AppActionKey("knobdown:discord", true), new AppActionKey("knobdown:discord", false));
        Outputs(Knob.Move("app:discord", 0), "press = mute Discord", new AppActionKey("muteapp:discord", true), new AppActionKey("muteapp:discord", false));
        Outputs(Knob.Move("front", 1), "turn right = the app in front louder", new AppActionKey("knobup:@front", true), new AppActionKey("knobup:@front", false));
        Outputs(Knob.Move("front", 0), "press = mute the app in front", new AppActionKey("knobmute", true), new AppActionKey("knobmute", false));
        Outputs(Knob.Move("seek", -1), "seek: back", new AppActionKey("rewind", true), new AppActionKey("rewind", false));
        Check.True(Knob.Move("seek", 0) is [ActionKey { Action: { Kind: KeyActionKind.Media, Usage: 0xCD } }, ActionKey], "seek press = play/pause");
        foreach (var job in Knob.Jobs)
            foreach (int move in new[] { -1, 0, 1 })
                foreach (var o in Knob.Move(job.NeedsApp ? job.Id + ":discord" : job.Id, move).OfType<AppActionKey>())
                    Check.True(KeyboardStudio.Services.AppActions.Find(KeyboardStudio.Services.AppActions.Parse(o.Spec).Id) is not null, $"{job.Id} {move}: its action exists");
        Outputs(Knob.Move("effects", 1), "effects: next", new AppActionKey("nexteffect", true), new AppActionKey("nexteffect", false));
        Check.Eq(0, Knob.Move("undo", 0).Count, "undo has no press job");
        Check.True(Knob.Move("zoom", 1) is [ActionKey { Action: { Modifiers: KeyModifiers.Ctrl, Code: 0x2E } }, ActionKey], "zoom in = Ctrl +");
        Check.Eq(-1, Knob.MoveOf(0xAE) ?? 9, "volume down = turn left");
        Check.True(Knob.MoveOf(0x41) is null, "other keys aren't the knob");
        Check.True(Knob.Jobs.Select(j => j.Id).Distinct().Count() == Knob.Jobs.Count, "knob job ids are unique");
        Check.True(KeyboardStudio.Services.AppActions.Find("muteapp") is not null && KeyboardStudio.Services.AppActions.Find("preveffect") is not null && KeyboardStudio.Services.AppActions.Find("prevprofile") is not null, "the knob's actions exist");
        // Your own voice: scaled to how loud you usually talk, so a quiet microphone still fills the pad like the others do.
        var meter = new KeyboardStudio.Services.Live.VoiceMeterForMic();
        double talk = 0;
        for (int i = 0; i < 50; i++) talk = meter.Feed(0.06f);
        Check.True(talk > 0.5, $"a quiet mic talking fills the pad ({talk:0.00})");
        double hiss = 0;
        for (int i = 0; i < 50; i++) hiss = meter.Feed(0.01f);
        Check.Eq(0.0, hiss, "the mic's hiss alone stays dark");
        Check.True(KeyboardStudio.Services.Live.FlareToggles.Find("night") is not null && KeyboardStudio.Services.Live.FlareToggles.All.Select(f => f.Id).Distinct().Count() == KeyboardStudio.Services.Live.FlareToggles.All.Count, "flare ids are known and unique");
        // A fresh install: every flare is off and nothing lights the keyboard until the user turns something on.
        var fresh = new KeyboardStudio.Services.Live.LiveSettings();
        Check.True(!fresh.AnyAlert && !fresh.StartWithApp && KeyboardStudio.Services.Live.FlareToggles.All.All(f => !f.Get(fresh)), "all flares are off by default");
        // The live engine may read the layers first, on its own thread: no timer may be made there (it would never tick).
        var early = new Thread(() => _ = SoftLayers.Running);
        early.Start();
        early.Join();
        Check.True(typeof(SoftLayers).GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
            .All(f => f.GetValue(null) is not System.Windows.Threading.DispatcherTimer), "reading the layers early makes no timer");
        // The "Layer keys" flare: the keys with a job on the layer that is on.
        var lit = new LayerSettings();
        lit.Layers[0].Keys[0x39] = new SoftKey { HoldLayer = 1 };
        lit.Layers[1].Keys[0x04] = new SoftKey { TapFlare = "night" };
        lit.Layers[1].Keys[0x05] = new SoftKey();
        lit.Layers[2].Keys[0x06] = new SoftKey { TapAction = "mic" };
        string? Glow(int layer) => KeyboardStudio.Services.Live.LiveEngine.KeysOnLayer(lit, layer) is { } codes ? string.Join(",", codes) : null;
        Check.True(Glow(0) is null, "the normal layer: no layer glow");
        Check.Eq("4", Glow(1), "only that layer's keys, not one without a job");
        Check.Eq("6", Glow(2), "another layer's own keys");
        Check.Eq("", Glow(3), "an empty layer lights nothing");
        Check.True(Glow(9) is null, "an unknown layer: no layer glow");
        var look = new KeyboardStudio.Services.Live.LiveSettings { LayerColor = "#00FF00", LayerDim = 50, LayerLooks = [new("#FF0000"), new("#FF0000", "#0000FF")] };
        look = System.Text.Json.JsonSerializer.Deserialize<KeyboardStudio.Services.Live.LiveSettings>(System.Text.Json.JsonSerializer.Serialize(look))!;
        (byte, byte, byte) Shows(int layer, bool job) => KeyboardStudio.Services.Live.LiveEngine.LayerKeyColor(look, layer, job).ToBytes();
        Check.Eq(((byte)255, (byte)0, (byte)0), Shows(1, true), "a key with a job: the layer's color, bright");
        Check.True(Shows(1, false) is ( > 0 and < 255, 0, 0), "the others: the same color, dimmer");
        Check.True(Shows(2, false) is (0, 0, > 0 and < 255), "the others in a color of their own");
        Check.Eq(((byte)0, (byte)255, (byte)0), Shows(3, true), "a layer without colors: the shared one");
        look = look with { LayerDim = 0 };
        Check.Eq(((byte)0, (byte)0, (byte)0), Shows(2, false), "0%: the others are off");
        Check.Eq(((byte)255, (byte)0, (byte)0), Shows(2, true), "0%: its keys stay bright");
        Check.True(new KeyboardStudio.Services.Live.LiveSettings { LayerHighlight = true }.AnyAlert, "the flare alone keeps the keyboard's colors read");
    }

    private static void ReleaseFollowsPress()
    {
        var core = new LayerCore(Cfg());
        core.OnKey(Ev(Menu, true));
        Outputs(core.OnKey(Ev(J, true)), "J on layer 1", new ActionKey(Left, true));
        core.OnKey(Ev(Menu, false));
        Check.Eq(0, core.ActiveLayer, "Menu let go first");
        Outputs(core.OnKey(Ev(J, false)), "J let go on normal", new ActionKey(Left, false));
        // And the other way: J pressed on normal, released on layer 1.
        Passed(core.OnKey(Ev(J, true)), "J on normal");
        core.OnKey(Ev(Menu, true));
        Passed(core.OnKey(Ev(J, false)), "J let go on layer 1");
    }

    private static void FakeCtrl()
    {
        var core = new LayerCore(Cfg(s => s.Layers[0].Keys[0xE6] = new SoftKey { HoldLayer = 1 }));
        Swallowed(core.OnKey(Ev(0xE0, true, vk: 0xA2, scan: 0x21D)), "fake Ctrl");
        Swallowed(core.OnKey(Ev(0xE6, true, vk: 0xA5)), "Right Alt");
        Outputs(core.OnKey(Ev(J, true)), "J on layer 1 (no Ctrl)", new ActionKey(Left, true));
        core.OnKey(Ev(J, false));
        Swallowed(core.OnKey(Ev(0xE0, false, vk: 0xA2, scan: 0x21D)), "fake Ctrl release");
        core.OnKey(Ev(0xE6, false, vk: 0xA5));
        var menu = new LayerCore(Cfg());
        Passed(menu.OnKey(Ev(0xE0, true, vk: 0xA2, scan: 0x21D)), "fake Ctrl when Menu is the hold key");
    }

    private static void Fallback()
    {
        var core = new LayerCore(Cfg(s => s.Layers[0].Keys[CapsLock] = new SoftKey { Tap = EscKey }));
        core.OnKey(Ev(Menu, true));
        Outputs(core.OnKey(Ev(CapsLock, true)), "Caps Lock on layer 1 = its normal-layer job", new ActionKey(EscKey, true));
        core.OnKey(Ev(CapsLock, false));
        Passed(core.OnKey(Ev(A, true)), "A, changed nowhere");
    }

    private static void RepeatAndReleaseAll()
    {
        var core = new LayerCore(Cfg());
        core.OnKey(Ev(Menu, true));
        core.OnKey(Ev(J, true));
        Outputs(core.OnKey(Ev(J, true)), "J auto-repeat", new ActionKey(Left, true));
        Swallowed(core.OnKey(Ev(Menu, true)), "Menu auto-repeat");
        Check.Eq(1, core.ActiveLayer, "still layer 1");
        Outputs(core.ReleaseAll(), "turned off with J held", new ActionKey(Left, false));
        Check.Eq(0, core.ActiveLayer, "nothing held");
        Passed(core.OnKey(Ev(J, false)), "J's release after that");
    }

    private static void LockLosesReleases()
    {
        // The key that locks the PC (or puts it to sleep): Windows never reports its release.
        var core = new LayerCore(Cfg(s => { s.Layers[0].Keys[A] = new SoftKey { TapAction = "lock" }; s.Layers[0].Keys[C] = new SoftKey { TapAction = "ptt" }; }));
        Outputs(core.OnKey(Ev(A, true)), "first press", new AppActionKey("lock", true));
        Outputs(core.ReleaseAll(), "locked", new AppActionKey("lock", false));
        Outputs(core.OnKey(Ev(A, true)), "the next press works at once", new AppActionKey("lock", true));
        core.OnKey(Ev(A, false));
        core.OnKey(Ev(C, true));
        Outputs(core.ReleaseAll(), "locked while talking: the mic closes", new AppActionKey("ptt", false));
        core.OnKey(Ev(Menu, true)); core.OnTimer(_t + 500);
        Check.Eq(1, core.ActiveLayer, "layer held");
        core.ReleaseAll();
        Check.Eq(0, core.ActiveLayer, "locked while holding a layer: back to normal");
        core.SetLocked(2);
        core.ReleaseAll();
        Check.Eq(2, core.ActiveLayer, "a layer that stays on is kept");
    }

    private static void KnobTimer()
    {
        static int Next(int m, int turn, bool fast) => KeyboardStudio.Services.AppActions.NextMinutes(m, turn, fast);
        Check.Eq(26, Next(25, 1, false), "one more");
        Check.Eq(30, Next(26, 1, true), "fast: up to the next five");
        Check.Eq(25, Next(26, -1, true), "fast: down to the five below");
        Check.Eq(20, Next(25, -1, true), "fast from a five");
        Check.Eq(1, Next(3, -1, true), "at least a minute");
        Check.Eq(1, Next(1, -1, false), "not below a minute");
        Check.Eq(5, Next(1, 1, true), "fast from the bottom");
        Check.Eq(180, Next(180, 1, true), "three hours at most");
        Outputs(Knob.Move("timer", 0), "press = start/stop", new AppActionKey("knobtimer", true), new AppActionKey("knobtimer", false));
    }

    private static void Seeking()
    {
        TimeSpan S(double s) => TimeSpan.FromSeconds(s);
        Check.Eq(S(70), MediaSeek.Target(S(60), 2, S(0), S(200)), "two clicks forward");
        Check.Eq(S(0), MediaSeek.Target(S(3), -1, S(0), S(200)), "not before the start");
        Check.Eq(S(199), MediaSeek.Target(S(198), 3, S(0), S(200)), "not past the end");
        var at = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        Check.Eq(S(20), MediaSeek.Now(S(10), at, at.AddSeconds(5), true, 2), "playing at double speed");
        Check.Eq(S(10), MediaSeek.Now(S(10), at, at.AddSeconds(5), false, 1), "paused");
        Check.Eq(S(10), MediaSeek.Now(S(10), default, at, true, 1), "a player that never says when");
    }

    private static void SettingsRoundTrip()
    {
        var s = new AppSettings();
        s.Layers.Enabled = true;
        s.Layers.Switch = LayerSwitch.FnNumbers;
        s.Layers.Layers[0].Keys[CapsLock] = new SoftKey { Tap = EscKey, Hold = Ctrl };
        s.Layers.Layers[3].Name = "Gaming";
        s.Layers.Layers[3].Keys[A] = new SoftKey { TapLayer = 0 };
        var back = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(s, AppSettings.Json), AppSettings.Json)!;
        back.Layers.Normalize();
        Check.Eq(LayerSwitch.FnNumbers, back.Layers.Switch, "switch");
        Check.Eq(new SoftKey { Tap = EscKey, Hold = Ctrl }, back.Layers.Layers[0].Keys[CapsLock], "tap/hold key");
        Check.Eq("Gaming", back.Layers.LayerName(3), "layer name");
        Check.Eq(0, back.Layers.Layers[3].Keys[A].TapLayer ?? -1, "switch-to-normal key");
        Check.Eq(LayerSettings.Count + 1, back.Layers.Layers.Count, "layer count");
        // An old settings file without layers gets the defaults.
        var old = JsonSerializer.Deserialize<AppSettings>("{\"Theme\":\"Dark\"}", AppSettings.Json)!;
        old.Layers.Normalize();
        Check.True(!old.Layers.Enabled, "off by default");
        Check.Eq(LayerSettings.Count + 1, old.Layers.Layers.Count, "default layers");
    }
}
