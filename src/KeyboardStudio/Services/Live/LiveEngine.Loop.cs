using System.Diagnostics;
using Sonix.Keyboard;
using Sonix.Keyboard.Layout;

namespace KeyboardStudio.Services.Live;

// The frame loop: draws the effect, then every flare on top, and sends the frame.
public sealed partial class LiveEngine
{
    // ------------------------------------------------------------------ loop

    private void Loop()
    {
        LoopbackCapture? audio = null;
        var levels = new EndpointLevels();
        var spectrum = new Spectrum();
        var clock = Stopwatch.StartNew();
        float? lastVolume = null;
        bool? lastSpeakerMute = null;
        DateTime volumeShownUntil = DateTime.MinValue;
        DateTime lastSound = DateTime.MinValue;
        string lastState = "";
        DateTime handoverUntil = DateTime.MinValue;
        bool? lastCaps = null;
        var heldGroup = ModifierGroup.None;
        var heldSince = DateTime.MinValue;
        DateTime langNext = DateTime.MinValue, switchKeysNext = DateTime.MinValue;
        IReadOnlyList<int> switchKeys = [];
        string? defaultLanguage = null;
        bool otherLanguage = false;
        string? currentLanguage = null;
        var heartbeat = Stopwatch.StartNew();
        var colors = new Dictionary<int, Rgb>();
        bool leftOwnColors = false;

        while (_running)
        {
            long frameStart = clock.ElapsedMilliseconds;
            long audioMs = 0, sendMs = 0;
            Sonix.Keyboard.SonixKeyboard.StreamTiming timing = default;
            var cfg = _cfg;
            string status = "";
            try
            {
                colors.Clear();
                double t = clock.Elapsed.TotalSeconds;
                bool music = _effectOn && cfg.Effect == LiveEffect.Music;
                bool waitingForMusic = false;
                if (music)
                {
                    long a0 = clock.ElapsedMilliseconds;
                    audio ??= new LoopbackCapture();
                    var speakers = levels.Speakers();
                    double volume = speakers is var (vol, mute) ? (mute ? 0 : vol) : 1;
                    if (audio.Pull()) spectrum.Update(audio, cfg.Sensitivity, volume);
                    else spectrum.Silence();
                    audioMs = clock.ElapsedMilliseconds - a0;
                    if (spectrum.Sounding) lastSound = DateTime.Now;
                    // Only while something plays: after a short silence, stop sending so the keyboard shows its own lighting.
                    waitingForMusic = cfg.OnlyWhenPlaying && DateTime.Now - lastSound > MusicHold;
                }
                else if (audio is not null)
                {
                    audio.Dispose();
                    audio = null;
                    lastSound = DateTime.MinValue;
                }

                // While you're away the effect rests (the dimmed keyboard replaces everything).
                bool away = IsAway(cfg, _locked, _displayOff, cfg.LockedGlow ? SystemSignals.IdleSeconds() : 0, (DateTime.Now - _awaySignal).TotalSeconds);
                if (away != _wasAway)
                {
                    LiveLog.Write(away ? "away: dimming" : "back: lights up");
                    _wasAway = away;
                }
                bool effect = _effectOn && cfg.Effect != LiveEffect.Off && !waitingForMusic && !away;
                if (effect) RenderEffect(cfg, t, colors, spectrum);

                // ---- alerts on top
                bool alert = false;
                bool wow = false;
                if (cfg.WowKeybinds && !away && WowInFront() is { } binds)
                {
                    wow = true;
                    _covers = DateTime.Now;
                    // Holding Win shows the Windows shortcuts instead (the game has no Win bindings).
                    if (!SystemSignals.WinHeld())
                    {
                        // Under the keybinds: WoW's own lighting profile right away, without waiting for the switcher.
                        if (!WowProfileBase(colors)) EnsureBase(colors);
                        DrawWowKeys(cfg, colors, binds, SystemSignals.HeldWowMods());
                        alert = true;
                    }
                }
                // A software layer is on: the whole keyboard shows its colors, instead of the effect, the remapped keys and the
                // Caps Lock, Num Lock and language colors. What comes after this draws over it, but the layer's own keys only
                // give way to short flashes (see below).
                var layer = cfg.LayerHighlight ? LayerNow() : null;
                bool flashing = false;
                if (layer is { } on1)
                {
                    foreach (var k in _keys) colors[k.Led] = LayerKeyColor(cfg, on1.Layer, on1.Keys.Contains(k.Code));
                    alert = true;
                }
                if (cfg.DiscordVoice && VoiceHistory(DiscordPings.VoiceLevel, DiscordPings.MyLevel))
                {
                    // Someone talks: the number pad becomes a scrolling level meter (alerts after this draw over it).
                    EnsureBase(colors);
                    var (bottom, top) = VoiceMeterColors(cfg);
                    DrawVoicePad(colors, bottom, top, cfg.DiscordVoiceStyle == VoiceStyle.Pitch, ColorOr(cfg.DiscordVoiceMyColor, new Rgb(0x23 / 255.0, 0xA5 / 255.0, 0x5A / 255.0)));
                    alert = true;
                }
                if (_timerEnd is { } end && DateTime.Now >= end)
                {
                    _timerEnd = null;
                    Flash(cfg.TimerFlashColor);
                    if (!_device.Service.IsConnected) // 2.4G: the keys can't flash, so the screen says it
                        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => Controls.LayerToast.Show("⏱ Timer done", seconds: 8));
                }

                // ---- progress bars on F1–F12: timer and Steam download
                double? timerFill = cfg.TimerBar && _timerEnd is { } tEnd && _timerLength > TimeSpan.Zero
                    ? Math.Clamp((tEnd - DateTime.Now) / _timerLength, 0, 1) : null;
                double? steamFill = null;
                if (_steamTestStart is { } testStart)
                {
                    double p = (DateTime.Now - testStart) / SteamTestLength;
                    if (p < 1) steamFill = p;
                    else
                    {
                        _steamTestStart = null;
                        RowFlash(cfg.SteamDoneColor);
                    }
                }
                else if (cfg.SteamDownloadBar)
                {
                    if (_steam.Poll() is { } finished)
                    {
                        LiveLog.Write($"Steam download finished: {finished}");
                        RowFlash(cfg.SteamDoneColor);
                    }
                    _steamNow = _steam.Current;
                    if (_steam.Current is { } dl) steamFill = dl.Progress;
                }
                else _steamNow = null;
                if (timerFill is not null || steamFill is not null)
                {
                    EnsureBase(colors);
                    // Both: take turns.
                    bool showTimer = timerFill is not null && (steamFill is null || (int)(t / BarSwitchSeconds) % 2 == 0);
                    DrawFRowBar(colors, showTimer ? timerFill!.Value : steamFill!.Value, ColorOr(showTimer ? cfg.TimerColor : cfg.SteamColor, Amber));
                    alert = true;
                }
                if (_rowFlashUntil is { } rowUntil)
                {
                    if (DateTime.Now < rowUntil)
                    {
                        EnsureBase(colors);
                        flashing = true;
                        // Three flashes of the F row over 1.8 s.
                        bool on = (rowUntil - DateTime.Now).TotalSeconds % 0.6 > 0.3;
                        foreach (var k in FRow()) colors[k.Led] = on ? _rowFlashColor : _rowFlashColor * 0.08;
                        alert = true;
                    }
                    else _rowFlashUntil = null;
                }

                if (_flashUntil is { } until)
                {
                    if (DateTime.Now < until)
                    {
                        EnsureBase(colors);
                        flashing = true;
                        // Three flashes.
                        double phase = (until - DateTime.Now).TotalSeconds % 0.6;
                        var flashColor = ColorOr(_flashHex, Rgb.White);
                        if (phase > 0.3) foreach (var k in _keys) colors[k.Led] = flashColor;
                        alert = true;
                    }
                    else _flashUntil = null;
                }
                if (cfg.VolumeAlert && levels.Speakers() is var (level, muted))
                {
                    // A volume key at the end of the scale: Windows leaves the level as it is, so show it here.
                    int key = Interlocked.Exchange(ref _volumeKey, 0);
                    if (key == 1 && !muted && level >= 0.995 || key == -1 && level <= 0.005)
                    {
                        volumeShownUntil = DateTime.Now.AddSeconds(1.5);
                        _appVolume = null; // the newest change shows
                        if (key == 1) _volumeMaxUntil = DateTime.Now.AddSeconds(0.6);
                        else _volumeMinUntil = DateTime.Now.AddSeconds(0.6);
                    }
                    if (lastVolume is { } lv && (Math.Abs(lv - level) > 0.005 || lastSpeakerMute != muted))
                    {
                        volumeShownUntil = DateTime.Now.AddSeconds(1.5);
                        _appVolume = null; // the newest change shows
                        // Turned all the way up: the number row flashes twice in the color for the top.
                        if (!muted && level >= 0.995) _volumeMaxUntil = DateTime.Now.AddSeconds(0.6);
                        // Turned all the way down: the same in the color for the bottom.
                        if (!muted && level <= 0.005) _volumeMinUntil = DateTime.Now.AddSeconds(0.6);
                    }
                    lastVolume = level;
                    lastSpeakerMute = muted;
                    if (DateTime.Now < volumeShownUntil)
                    {
                        EnsureBase(colors);
                        flashing = true;
                        var now = DateTime.Now;
                        int flash = now < _volumeMinUntil && _volumeMinUntil > _volumeMaxUntil ? -1 : now < _volumeMaxUntil ? 1 : 0;
                        DrawVolume(colors, cfg.VolumeColorsFor(null), level, muted, flash, ((flash < 0 ? _volumeMinUntil : _volumeMaxUntil) - now).TotalSeconds);
                        alert = true;
                    }
                }
                if (cfg.VolumeAlert && _appVolume is { } av && (DateTime.Now - av.At).TotalSeconds is < 1.5 and var shown)
                {
                    EnsureBase(colors);
                    flashing = true;
                    DrawVolume(colors, cfg.VolumeColorsFor(av.App), av.Level, av.Muted, av.End, 0.6 - shown);
                    alert = true;
                }
                if (cfg.MicMuteAlert && levels.MicMuted() == true)
                {
                    EnsureBase(colors);
                    double pulse = 0.55 + 0.45 * Math.Sin(t * Math.PI * 1.2);
                    foreach (var k in _keys.Where(k => k.Code is >= 0x3A and <= 0x45)) // F1..F12
                        colors[k.Led] = new Rgb(1, 0, 0) * pulse;
                    alert = true;
                }
                if (cfg.RemapHighlight && layer is null && RemappedLeds() is { Count: > 0 } remapped)
                {
                    EnsureBase(colors);
                    var remapColor = ColorOr(cfg.RemapColor, Remapped);
                    foreach (var led in remapped) colors[led] = remapColor;
                    alert = true;
                }
                if (cfg.NumLockAlert && layer is null && !SystemSignals.NumLockOn())
                {
                    EnsureBase(colors);
                    foreach (var k in _keys.Where(k => k.Code is >= 0x53 and <= 0x63)) // Num Lock and the number pad
                        colors[k.Led] = ColorOr(cfg.NumLockColor, Amber);
                    alert = true;
                }
                if (cfg.StatsPad && SystemSignals.ScrollLockOn())
                {
                    EnsureBase(colors);
                    DrawStatsPad(cfg, colors);
                    alert = true;
                }
                if (cfg.LanguageAlert)
                {
                    if (DateTime.Now >= langNext)
                    {
                        langNext = DateTime.Now.AddMilliseconds(300);
                        if (DateTime.Now >= switchKeysNext)
                        {
                            switchKeys = SystemSignals.LanguageSwitchKeys();
                            defaultLanguage = SystemSignals.DefaultLanguage();
                            switchKeysNext = DateTime.Now.AddSeconds(30);
                        }
                        string? main = cfg.MainLanguage ?? defaultLanguage;
                        string? now = SystemSignals.CurrentLanguage();
                        // Unknown (no window in front, locked screen): keep what was shown.
                        if (now is not null && main is not null)
                        {
                            otherLanguage = !string.Equals(now, main, StringComparison.OrdinalIgnoreCase);
                            currentLanguage = now;
                        }
                    }
                    if (otherLanguage && layer is null)
                    {
                        EnsureBase(colors);
                        var langColor = ColorOr(LanguageColorFor(cfg, currentLanguage), LanguagePink);
                        foreach (var k in _keys.Where(k => switchKeys.Contains(k.Code))) colors[k.Led] = langColor;
                        alert = true;
                    }
                }
                // Diagnostics for "the Caps Lock highlight sometimes doesn't show": every change the engine sees, and
                // a sign of life every 5 minutes (a gap in the log then means the thread was stuck).
                bool caps = CapsLockOn();
                if (caps != lastCaps)
                {
                    if (lastCaps is not null) LiveLog.Write($"Caps Lock {(caps ? "on" : "off")} (highlight {(cfg.CapsLockAlert ? "on" : "off")})");
                    lastCaps = caps;
                }
                if (heartbeat.Elapsed > TimeSpan.FromMinutes(5))
                {
                    LiveLog.Write($"running (state: {lastState})");
                    heartbeat.Restart();
                }
                if (cfg.CapsLockAlert && caps && layer is null)
                {
                    EnsureBase(colors);
                    foreach (var k in _keys.Where(k => k.Code is >= 0x04 and <= 0x1D or 0x39)) // A..Z, Caps Lock
                        colors[k.Led] = ColorOr(cfg.CapsLockColor, Amber);
                    alert = true;
                }
                // The layer's keys stay visible under bars and meters that stay on for long.
                if (layer is { } on2 && !flashing)
                    foreach (var k in _keys.Where(k => on2.Keys.Contains(k.Code))) colors[k.Led] = LayerKeyColor(cfg, on2.Layer, hasJob: true);
                // In WoW, Ctrl, Shift and Alt show the game's bindings instead.
                if (cfg.ShortcutHelper && !(wow && !SystemSignals.WinHeld()))
                {
                    var group = SystemSignals.HeldModifiers();
                    // Going from one held group to another (Ctrl, then Ctrl+Shift) keeps showing: no new wait.
                    if (group != heldGroup)
                    {
                        if (heldGroup == ModifierGroup.None || group == ModifierGroup.None) heldSince = DateTime.Now;
                        heldGroup = group;
                    }
                    if (group != ModifierGroup.None && DateTime.Now - heldSince >= ShortcutHold)
                    {
                        // The shortcut keys bright on a dimmed keyboard, the held modifiers white.
                        EnsureBase(colors);
                        double dim = Math.Clamp(cfg.ShortcutDim, 0, 60) / 100.0;
                        foreach (var k in _keys) colors[k.Led] = colors[k.Led] * dim;
                        var keys = Shortcuts.Shown(group, cfg.HiddenShortcuts).Select(s => s.Code).ToHashSet();
                        Rgb keyColor = ColorOr(cfg.ShortcutColor, ShortcutGreen), heldColor = ColorOr(cfg.HeldKeyColor, Rgb.White);
                        var mods = Shortcuts.ModifierKeys(group);
                        foreach (var k in _keys)
                        {
                            if (keys.Contains(k.Code)) colors[k.Led] = keyColor;
                            else if (mods.Contains(k.Code)) colors[k.Led] = heldColor;
                        }
                        alert = true;
                    }
                }
                long copiedTicks = Interlocked.Read(ref _copiedTicks);
                if (copiedTicks != 0)
                {
                    double since = (DateTime.Now - new DateTime(copiedTicks)).TotalSeconds;
                    if (cfg.ClipboardAlert && since < CopyFlashLength)
                    {
                        // C blinks in the copy color on a dimmed keyboard, so it shows whatever color C already has
                        // (and also while the shortcut helper paints C in its own color).
                        EnsureBase(colors);
                        var (key, others) = CopyFlash(since);
                        foreach (var k in _keys) colors[k.Led] = colors[k.Led] * others;
                        var copyColor = ColorOr(cfg.ClipboardColor, ClipboardGreen);
                        foreach (var k in _keys.Where(k => k.Code == 0x06)) colors[k.Led] = Rgb.Lerp(colors[k.Led], copyColor, key); // C
                        alert = true;
                    }
                    else Interlocked.CompareExchange(ref _copiedTicks, 0, copiedTicks); // unless a new copy came in
                }
                if (cfg.CpuSensorAlert)
                {
                    HwInfoMonitor.Want();
                    if (DateTime.Now >= _sensorNext)
                    {
                        _sensorNext = DateTime.Now.AddSeconds(1);
                        var s = HwInfoMonitor.Latest;
                        bool wasOn = _tempWatch.Active || _voltWatch.Active;
                        // Off again a little under the limit: 3 °C, 0.02 V.
                        bool hot = _tempWatch.Feed(s?.Temperature?.Value, cfg.TempLimit, 3);
                        bool high = _voltWatch.Feed(s?.Voltage?.Value, cfg.VoltLimit, 0.02);
                        if (hot || high)
                            LiveLog.Write(hot ? $"warning: CPU at {s!.Value.Temperature!.Value.Value:0} °C ({s.Value.Temperature.Value.Label}), limit {cfg.TempLimit} °C"
                                              : $"warning: CPU at {s!.Value.Voltage!.Value.Value:0.000} V ({s.Value.Voltage.Value.Label}), limit {cfg.VoltLimit:0.00} V");
                        if (wasOn && !_tempWatch.Active && !_voltWatch.Active) LiveLog.Write("warning over: CPU back under the limit");
                    }
                    if (_tempWatch.Active || _voltWatch.Active || DateTime.Now < _sensorWarnUntil)
                    {
                        // Hard red on/off blinking, 2.5 times a second, for as long as it stays over: meant to be noticed.
                        bool on = DateTime.Now.TimeOfDay.TotalMilliseconds % 400 < 200;
                        foreach (var k in _keys) colors[k.Led] = on ? new Rgb(1, 0, 0) : new Rgb(0, 0, 0);
                        alert = true;
                    }
                }
                if (_attentionUntil is { } att)
                {
                    if ((cfg.AttentionAlert || cfg.DiscordSoundAlert) && DateTime.Now < att)
                    {
                        EnsureBase(colors);
                        // Two soft pulses over 1.6 s in the app's color, on top of everything.
                        string? hex = _attentionHex ?? cfg.AttentionColor;
                        var pulseColor = hex is not null && KeyboardSetup.TryParseColor(hex, out _) ? Rgb.Parse(hex) : AttentionBlue;
                        double remaining = (att - DateTime.Now).TotalSeconds;
                        double pulse = Math.Pow(Math.Sin(remaining / 1.6 * Math.PI * 2), 2);
                        foreach (var k in _keys) colors[k.Led] = Rgb.Lerp(colors[k.Led], pulseColor, pulse);
                        alert = true;
                    }
                    else _attentionUntil = null;
                }
                // An app's lighting profile, drawn live (alerts above already drew on top of it).
                bool appLit = false;
                bool preview = !AppLighting && PreviewWanted();
                if ((AppLighting || preview) && !effect && !alert && !away && _device.Settings.ActiveLighting == LightingKind.PerKey)
                {
                    EnsureBase(colors);
                    alert = appLit = true;
                }
                string? dimmed = null;
                // A CPU warning is never dimmed away: it has to be seen.
                bool alarm = cfg.CpuSensorAlert && (_tempWatch.Active || _voltWatch.Active || DateTime.Now < _sensorWarnUntil);
                if (away && !alarm)
                {
                    // Away: only the keyboard's own colors, dimmed (or all dark at 0%).
                    colors.Clear();
                    double glow = Math.Clamp(cfg.LockedLevel, 0, 60) / 100.0;
                    if (glow > 0) EnsureBase(colors);
                    foreach (var k in _keys) colors[k.Led] = glow > 0 ? colors[k.Led] * glow : new Rgb(0, 0, 0);
                    alert = true;
                    dimmed = glow > 0 ? "Dimmed while you're away" : "Lights off while you're away";
                }
                else if (cfg.NightDim && !alarm && SystemSignals.InHours(DateTime.Now, cfg.NightStart, cfg.NightEnd))
                {
                    double night = Math.Clamp(cfg.NightLevel, 5, 80) / 100.0;
                    // Without an effect or alert the keyboard's own colors are dimmed, once they're known: otherwise
                    // nothing is sent for a moment so they can be read (right after a profile switch).
                    if (!effect && !alert && BaseKnown)
                    {
                        EnsureBase(colors);
                        alert = true;
                        dimmed = "Dimmed for the night";
                    }
                    if (effect || alert)
                        foreach (var k in _keys)
                            if (colors.TryGetValue(k.Led, out var c)) colors[k.Led] = c * night;
                }

                // Brightness set by a key (lights off at 0), and dark from "lock the PC" until Windows is unlocked.
                double keyLevel = _keyBrightness;
                if (DarkUntilUnlock)
                {
                    if (_locked) _sawLock = true;
                    else if (_sawLock) DarkUntilUnlock = _sawLock = false;
                    if (DarkUntilUnlock) keyLevel = 0;
                }
                if (keyLevel < 1 && !alarm)
                {
                    if (!effect && !alert && (BaseKnown || keyLevel == 0))
                    {
                        if (keyLevel > 0) EnsureBase(colors);
                        alert = true;
                        dimmed = keyLevel == 0 ? "Lights off (press the key again to turn them on)" : "Dimmed with a key";
                    }
                    if (effect || alert)
                        foreach (var k in _keys)
                            colors[k.Led] = keyLevel == 0 ? new Rgb(0, 0, 0) : colors.TryGetValue(k.Led, out var c) ? c * keyLevel : new Rgb(0, 0, 0);
                }

                // Just after an alert or effect: the keyboard's own colors, see Handover. Without a reading or saved
                // per-key colors there's nothing to match, so the keyboard switches back by itself.
                bool handover = !effect && !alert && DateTime.Now < handoverUntil
                                && (OwnColorsValid || _device.Settings.ActiveLighting == LightingKind.PerKey);
                if (handover) EnsureBase(colors, onKeyboard: true);

                if (!effect && !alert && !handover)
                {
                    status = waitingForMusic ? "Waiting for music. The keyboard shows its own lighting until something plays."
                        : _effectOn ? "Effect is off" : "Stopped. The keyboard shows its own lighting.";
                    Frame?.Invoke(null, status);
                    ReadOwnColorsWhenIdle(cfg);
                }
                else
                {
                    var bytes = colors.ToDictionary(kv => kv.Key, kv => kv.Value.ToBytes());
                    // The effect's brightness slider; alerts alone sit on colors read from the keyboard, which are
                    // already at its own brightness.
                    byte factor = effect ? (byte)Math.Clamp(cfg.Brightness * 255 / 100, 0, 255) : (byte)255;
                    var service = _device.Service;
                    if (!service.LiveHeld) leftOwnColors = false;
                    if (!service.IsConnected) status = service.IsWireless ? "Live lighting needs the USB cable (the keyboard is in 2.4G mode)." : "Keyboard not connected by USB.";
                    else if (service.IsBusy) status = "Paused while the keyboard is busy.";
                    else if (service.LiveHeld)
                    {
                        status = "Paused while Remap keys is open.";
                        // The keyboard keeps showing the last frame for about 5 s: make that its own colors, so the lights
                        // seem to stop at once. Once is enough; a frame it didn't take is tried again.
                        if (!leftOwnColors)
                            leftOwnColors = StoredColors() is not { } stored
                                || service.SendLiveFrame(RealtimeFrame.Encode(stored.OrderBy(kv => kv.Key), 255), out timing, out _, last: true);
                    }
                    else if (service.LivePaused) status = "Paused while keys or macros are saved.";
                    else
                    {
                        long s0 = clock.ElapsedMilliseconds;
                        bool sent = service.SendLiveFrame(RealtimeFrame.Encode(bytes.OrderBy(kv => kv.Key), factor), out timing, out var error);
                        sendMs = clock.ElapsedMilliseconds - s0;
                        _lastStreamed = DateTime.Now;
                        status = sent ? effect ? $"Playing: {Describe(cfg)}" : dimmed ?? (wow ? "Showing your WoW keybinds" : appLit ? (preview ? "Showing your per-key colors (not written to the keyboard yet)" : "Showing the app's lighting profile") : alert ? "Showing an alert" : "Back to your own colors")
                            : "The keyboard didn't take the last frame; retrying.";
                        if (effect || alert) handoverUntil = DateTime.Now + Handover;
                        if (error is not null) LiveLog.Write($"send failed: {error}");
                    }
                    Frame?.Invoke(bytes, status);
                }
            }
            catch (Exception ex)
            {
                // Never let a bad frame kill the thread (audio devices come and go).
                status = "Live lighting error: " + ex.Message;
                LiveLog.Write(ex.ToString());
                Frame?.Invoke(null, status);
                Thread.Sleep(500);
            }
            long frameMs = clock.ElapsedMilliseconds - frameStart;
            // A frame normally takes about 30 ms; log anything slow enough to see, and every change of state.
            if (frameMs > 150 || timing.Stalled is not null)
                LiveLog.Write($"slow frame: {frameMs} ms (audio {audioMs}, send {sendMs}: {timing})");
            string state = status.StartsWith("Playing") ? "playing" : status;
            if (state != lastState)
            {
                LiveLog.Write($"state: {status}");
                lastState = state;
            }
            long left = FrameMs - frameMs;
            if (left > 0) Thread.Sleep((int)left);
        }
        audio?.Dispose();
    }
}
