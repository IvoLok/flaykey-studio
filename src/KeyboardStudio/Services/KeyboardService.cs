using System.Windows.Threading;
using Sonix.Keyboard;
using Sonix.Keyboard.Lcd;

namespace KeyboardStudio.Services;

/// <summary>
/// Owns the keyboard connection: polls for plug/unplug, and runs every device operation on one
/// background worker so the UI never blocks and commands never interleave.
/// Nothing is sent on connect unless the user enabled it in settings.
/// </summary>
public sealed class KeyboardService : IDisposable
{
    private readonly AppSettings _app;
    private readonly DeviceSettings _settings;
    private readonly DispatcherTimer _poll;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile SonixKeyboard? _kb;
    private SonixDongle? _dongle;
    private DateTime _lastClockSync = DateTime.MinValue;
    private DateTime _lastBatteryPoll = DateTime.MinValue;
    private bool _batteryPolling;

    public event Action? StatusChanged;
    public event Action? BatteryChanged;

    public bool IsConnected => _kb is not null;
    public bool IsBusy { get; private set; }

    /// <summary>Counts settings writes (finished or failed), so the live lighting knows its reading of the key colors is out of date.</summary>
    public int Writes { get; private set; }

    /// <summary>When the last settings write ended. The keyboard needs a moment after it before its colors can be read back.</summary>
    public DateTime LastWriteAt { get; private set; } = DateTime.MinValue;
    public string Status { get; private set; } = "Looking for keyboard...";

    /// <summary>True while the keyboard answers over the dongle (2.4G mode).</summary>
    public bool IsWireless { get; private set; }

    /// <summary>The dongle is plugged in (and the keyboard isn't on USB), whether or not the keyboard answers.</summary>
    public bool DonglePresent { get; private set; }
    public int? BatteryPercent => _settings.LastBatteryPercent;
    public DateTime? BatteryTime => _settings.LastBatteryTime;

    public KeyboardModel Model { get; }

    public KeyboardService(KeyboardModel model, AppSettings app, DeviceSettings settings)
    {
        Model = model;
        _app = app;
        _settings = settings;
        Backups = new BackupStore(model);
        BatteryLog = new BatteryHistory(model);
        Status = $"Looking for the {model.ShortName}...";
        _poll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _poll.Tick += async (_, _) => await PollAsync();
        DeviceSettings.Saved += OnSettingsSaved;
    }

    public void Start()
    {
        _poll.Start();
        _ = PollAsync();
    }

    private async Task PollAsync()
    {
        if (IsBusy) return;
        // For UI checks of a test copy: never touch a keyboard (KEYBOARDSTUDIO_NO_DEVICE=1, only with KEYBOARDSTUDIO_HOME).
        if (AppSettings.IsSandboxed && Environment.GetEnvironmentVariable("KEYBOARDSTUDIO_NO_DEVICE") == "1") return;
        var (usb, dongle) = await Task.Run(() => SonixKeyboard.Detect(Model));
        if (_lost) await DropLostAsync();
        DonglePresent = dongle && !usb;

        if (usb && _kb is null)
        {
            try
            {
                var opened = await Task.Run(() => SonixKeyboard.Open(Model));
                if (_kb is not null)
                {
                    opened?.Dispose(); // another check was faster
                    return;
                }
                _kb = opened;
            }
            catch (Exception ex)
            {
                SetStatus($"Keyboard found but could not be opened: {ex.Message}");
                return;
            }
            if (_kb is not null)
            {
                _kb.CommandDelayMs = _app.CommandDelayMs;
                SetWireless(false);
                SetStatus($"Connected: {_kb.Product} (USB)");
                await OnConnectedAsync();
            }
        }
        else if (!usb && _kb is not null)
        {
            _kb.Dispose();
            _kb = null;
            // Switching the keyboard to 2.4G drops the USB device; check the battery right away.
            _lastBatteryPoll = DateTime.MinValue;
        }
        else if (_kb is not null && _settings.SyncClockHourly && DateTime.Now - _lastClockSync > TimeSpan.FromHours(1))
        {
            await RunAsync(kb => SyncClock(kb), "Clock synced");
        }

        if (usb) return;
        if (!dongle)
        {
            _dongle?.Dispose();
            _dongle = null;
            SetWireless(false);
            SetStatus($"Looking for the {Model.ShortName}...");
            return;
        }
        if (DateTime.Now - _lastBatteryPoll >= TimeSpan.FromSeconds(Math.Max(5, _app.BatteryPollSeconds)))
            await PollBatteryAsync();
        SetStatus(IsWireless
            ? "Connected over 2.4G. Switch the keyboard to wired (USB) mode to change settings."
            : "2.4G dongle found, but the keyboard isn't answering (asleep, off, or in Bluetooth mode).");
    }

    /// <summary>
    /// The open connection stopped working. The keyboard can drop off USB and be back within one poll, so "still plugged
    /// in" doesn't mean the connection is alive: it has to be opened again.
    /// </summary>
    private volatile bool _lost;

    private async Task DropLostAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (!_lost) return;
            _kb?.Dispose();
            _kb = null;
            _lost = false;
            Live.LiveLog.Write("connection lost: opening the keyboard again");
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Asks the keyboard for its charge over the dongle, like the stock app does every 15 s in 2.4G mode.</summary>
    private async Task PollBatteryAsync()
    {
        if (_batteryPolling || AppSettings.IsSandboxed && Environment.GetEnvironmentVariable("KEYBOARDSTUDIO_NO_DEVICE") == "1") return;
        _batteryPolling = true;
        _lastBatteryPoll = DateTime.Now;
        try
        {
            int? level = await Task.Run(() =>
            {
                _dongle ??= SonixDongle.Open(Model);
                return _dongle?.ReadBattery();
            });
            SetWireless(level is not null);
            if (level is int pct)
            {
                bool changed = _settings.LastBatteryPercent != pct;
                _settings.LastBatteryPercent = pct;
                _settings.LastBatteryTime = DateTime.Now;
                BatteryLog.Add(pct);
                if (changed) _settings.Save(); // keep the last reading even if the app is killed
                BatteryChanged?.Invoke();
            }
        }
        catch (Exception)
        {
            // The dongle was unplugged mid-request; reopen on the next poll.
            _dongle?.Dispose();
            _dongle = null;
            SetWireless(false);
        }
        finally
        {
            _batteryPolling = false;
        }
    }

    private void SetWireless(bool wireless)
    {
        if (IsWireless == wireless) return;
        IsWireless = wireless;
        BatteryChanged?.Invoke();
    }

    private async Task OnConnectedAsync()
    {
        if (_settings.RestoreLightingOnConnect)
        {
            // Restores whichever the user picked last: the effect or the per-key colors.
            var lighting = _settings.CurrentSetup();
            if (lighting.Has(SetupSection.Lighting))
                await WriteAsync(new KeyboardSetup
                {
                    Lighting = lighting.Lighting, Light = lighting.Light, PerKeyColors = lighting.PerKeyColors, PerKeyBrightness = lighting.PerKeyBrightness,
                }, null, "Lighting restored on connect");
        }
        if (_settings.SyncClockOnConnect)
            await RunAsync(kb => SyncClock(kb), null);
    }

    private void SyncClock(SonixKeyboard kb)
    {
        kb.SyncClock(DateTime.Now, _settings.LcdSlot);
        _lastClockSync = DateTime.Now;
    }

    /// <summary>Runs <paramref name="op"/> on the worker. Returns false (and reports why) if it failed.</summary>
    public async Task<bool> RunAsync(Action<SonixKeyboard> op, string? doneMessage)
    {
        if (_lost)
        {
            await DropLostAsync();
            await PollAsync();
        }
        var kb = _kb;
        if (kb is null)
        {
            SetStatus(IsWireless
                ? "The keyboard is in 2.4G mode. Switch it to wired (USB) mode to change settings."
                : "Keyboard not connected (USB cable required)");
            return false;
        }
        await _gate.WaitAsync();
        IsBusy = true;
        StatusChanged?.Invoke();
        try
        {
            kb.CommandDelayMs = _app.CommandDelayMs;
            await Task.Run(() => op(kb));
            if (doneMessage is not null) SetStatus(doneMessage);
            return true;
        }
        catch (Exception ex)
        {
            SetStatus(ex is System.ComponentModel.Win32Exception { NativeErrorCode: 433 or 1167 or 31 }
                ? "Not saved: the keyboard disconnected during the save. Wait a moment and send again."
                : $"Error: {ex.Message}");
            Live.LiveLog.Write($"command failed: {ex.Message} ({(ex as System.ComponentModel.Win32Exception)?.NativeErrorCode})");
            // A failed transfer usually means the device went away; force a reconnect on the next poll.
            _kb?.Dispose();
            _kb = null;
            return false;
        }
        finally
        {
            IsBusy = false;
            _gate.Release();
            StatusChanged?.Invoke();
        }
    }

    public Task<bool> SyncClockAsync() => RunAsync(SyncClock, $"Clock synced ({DateTime.Now:HH:mm})");

    // ------------------------------------------------------------ configuration writes
    //
    // Everything that replaces stored configuration goes through WriteAsync: after a successful write it records what
    // the keyboard now holds (DeviceSettings.OnKeyboard) and keeps a backup of what was there before.

    public BackupStore Backups { get; }

    /// <summary>Battery readings over time (2.4G mode only), for the graph and the time-left estimate.</summary>
    public BatteryHistory BatteryLog { get; }

    public Task<bool> SetLightingAsync(LightSettings s) =>
        WriteAsync(new KeyboardSetup { Lighting = LightingKind.Effect, Light = s }, "Lighting applied", "Lighting");

    public Task<bool> SetPerKeyColorsAsync(Dictionary<int, string> colors, int brightness) =>
        WriteAsync(new KeyboardSetup { Lighting = LightingKind.PerKey, PerKeyColors = colors, PerKeyBrightness = brightness }, "Per-key colors applied", "Per-key colors");

    public Task<bool> SetOptionsAsync(KeyboardOptions o) =>
        WriteAsync(new KeyboardSetup { Options = o }, "Keyboard settings saved", "Keyboard options");

    /// <summary>Writes both key layers, like the stock app's full sync.</summary>
    public Task<bool> SetKeyMapsAsync(Dictionary<int, KeyAction> top, Dictionary<int, KeyAction> fn) =>
        WriteAsync(new KeyboardSetup { KeyMapTop = top, KeyMapFn = fn }, "Key remaps saved", "Key remaps");

    public Task<bool> SetMacrosAsync(List<Macro> macros) =>
        WriteAsync(new KeyboardSetup { Macros = macros }, "Macros saved", "Macros");

    /// <summary>The sections of <paramref name="target"/> that differ from what the keyboard holds (or that aren't known).</summary>
    public List<SetupSection> SectionsToSend(KeyboardSetup target) =>
        KeyboardSetup.SendOrder.Where(s => target.Has(s) && (!_settings.OnKeyboard.Has(s) || _settings.OnKeyboard.Fingerprint(s) != target.Fingerprint(s))
            && !(s == SetupSection.Macros && target.PlayedMacrosOn(_settings.OnKeyboard))).ToList();

    /// <summary>Writes the sections of <paramref name="target"/> that differ from the keyboard, as one backed-up change.</summary>
    public Task<bool> SendSetupAsync(KeyboardSetup target, string reason) => WriteAsync(target, null, reason, onlyChanged: true);

    private async Task<bool> WriteAsync(KeyboardSetup target, string? doneMessage, string reason, bool onlyChanged = false)
    {
        target = target.Clone();
        target.Live = null; // the live effect is drawn by the app: never on the keyboard, in its backups or what it holds
        var sections = onlyChanged ? SectionsToSend(target) : KeyboardSetup.SendOrder.Where(target.Has).ToList();
        if (sections.Count == 0)
        {
            SetStatus("The keyboard already has these settings");
            return true;
        }
        // Keys that play macros go out together with the macros, like the stock app's full sync: the app can't read the
        // macros back, so "already on the keyboard" is only an assumption, and a lost upload would never be repeated.
        sections = target.WithMacrosForKeys(sections, _settings.OnKeyboard);
        // Never send anything the app couldn't have produced itself (imported files, hand-edited settings).
        var errors = target.Validate(Model);
        if (errors.Count > 0)
        {
            SetStatus("Not sent: " + string.Join("; ", errors.Distinct().Take(3)));
            return false;
        }

        if (target.MacroKeyProblem(sections, _settings.OnKeyboard, Sonix.Keyboard.Layout.KeyboardLayout.Load(Model)) is { } problem)
        {
            Refused = "Not sent. " + problem;
            SetStatus(Refused);
            return false;
        }

        var before = _settings.OnKeyboard.Clone();
        Writes++;
        bool keysOrMacros = sections.Contains(SetupSection.Keys) || sections.Contains(SetupSection.Macros);
        bool ok = await RunAsync(kb =>
        {
            if (keysOrMacros) Thread.Sleep(LiveEndLeft());
            foreach (var s in sections) Write(kb, target, s);
            if (keysOrMacros) PauseLive(StoreMs); // set before the gate opens; the save itself is done
            if (sections.Contains(SetupSection.Keys)) Live.LiveLog.Write("key layers sent");
            if (sections.Contains(SetupSection.Macros)) Live.LiveLog.Write($"macros sent: {kb.LastMacroReplies}");
        }, doneMessage ?? $"{reason}: {string.Join(", ", sections.Select(KeyboardSetup.Name))} sent");
        Writes++;
        LastWriteAt = DateTime.Now;
        if (!ok) return false;

        Backups.Record(before, target, sections, reason);
        foreach (var s in sections) _settings.OnKeyboard.CopySection(target, s);
        if (sections.Contains(SetupSection.Keys)) _settings.KeysAppliedHash = target.Fingerprint(SetupSection.Keys);
        if (sections.Contains(SetupSection.Macros)) _settings.MacrosAppliedHash = target.Fingerprint(SetupSection.Macros);
        _settings.Save();
        return true;
    }

    /// <summary>
    /// Quiet time between the last live frame and storing keys or macros. Sooner, the keyboard acknowledges every command
    /// but doesn't use what was sent (F108 Pro, 2026-12-25: lost up to 4 s after the last frame, stored 3 out of 3 times
    /// after 5 s; the rest is margin).
    /// </summary>
    private const int LiveEndMs = 5500;
    /// <summary>Quiet time after storing them, before live frames start again. A precaution, not measured.</summary>
    private const int StoreMs = 2000;
    private long _lastFrameTick = long.MinValue / 2;
    private long _livePausedUntil = long.MinValue / 2;

    private volatile object? _liveHolder;

    /// <summary>Live frames are held back: for a save (about to start, or just finished) or while the Remap keys page is open.</summary>
    public bool LivePaused => LiveHeld || SavePaused;

    private bool SavePaused => Environment.TickCount64 < Interlocked.Read(ref _livePausedUntil);

    /// <summary>The Remap keys page is open, see <see cref="HoldLive"/>.</summary>
    public bool LiveHeld => _liveHolder is not null;

    /// <summary>Holds live frames back for <paramref name="ms"/> from now (0: lets them go on). The latest call wins.</summary>
    public void PauseLive(int ms) => Interlocked.Exchange(ref _livePausedUntil, Environment.TickCount64 + ms);

    /// <summary>
    /// No live frames while <paramref name="holder"/> (the Remap keys page) is open, so the wait before storing keys is over
    /// by the time they're sent.
    /// </summary>
    public void HoldLive(object holder) => _liveHolder = holder;

    /// <summary>The page was left: the lights go on, unless a save or a newer page holds them.</summary>
    public void ReleaseLive(object holder)
    {
        if (ReferenceEquals(_liveHolder, holder)) _liveHolder = null;
    }

    /// <summary>How much of <see cref="LiveEndMs"/> is left, in ms. Final only while the gate is held (no new frames).</summary>
    private int LiveEndLeft() =>
        (int)Math.Clamp(LiveEndMs - (Environment.TickCount64 - Interlocked.Read(ref _lastFrameTick)), 0, LiveEndMs);

    private static void Write(SonixKeyboard kb, KeyboardSetup t, SetupSection s)
    {
        switch (s)
        {
            case SetupSection.Lighting when t.Lighting == LightingKind.Effect:
                kb.SetLighting(t.Light!);
                break;
            case SetupSection.Lighting:
                var colors = new Dictionary<int, (byte, byte, byte)>();
                foreach (var (led, hex) in t.PerKeyColors!)
                    if (KeyboardSetup.TryParseColor(hex, out var rgb)) colors[led] = rgb;
                kb.SetCustomColors(colors, t.PerKeyBrightness ?? LightSettings.MaxLevel);
                break;
            case SetupSection.Keys:
                kb.SetKeyMap(KeyMapLayer.Top, t.KeyMapTop!);
                kb.SetKeyMap(KeyMapLayer.Fn, t.KeyMapFn!);
                break;
            case SetupSection.Macros:
                kb.SetMacros(t.Macros!);
                break;
            case SetupSection.Options:
                kb.SetOptions(t.Options!);
                break;
        }
    }

    /// <summary>
    /// Sends one live-lighting frame from the caller's thread (the live engine's), bypassing the status and busy
    /// handling of <see cref="RunAsync"/>: frames come 25 times a second and store nothing. SonixKeyboard locks per
    /// transaction, so a frame never lands inside another command. Returns false if the keyboard isn't there.
    /// </summary>
    public bool SendLiveFrame(byte[] data512) => SendLiveFrame(data512, out _, out _);

    /// <inheritdoc cref="SendLiveFrame(byte[])"/>
    /// <param name="timing">Where the frame's time went (for the live-lighting log).</param>
    /// <param name="error">Why it failed, if it threw.</param>
    /// <param name="last">The one that leaves the keyboard's own colors when the Remap keys page opens: goes out although the page holds frames back, but never around a save.</param>
    public bool SendLiveFrame(byte[] data512, out SonixKeyboard.StreamTiming timing, out string? error, bool last = false)
    {
        timing = default;
        error = null;
        var kb = _kb;
        // Never alongside a settings write: interleaved transfers can make the keyboard drop what was written.
        if (kb is null || _lost || IsBusy || (last ? SavePaused : LivePaused) || !_gate.Wait(0)) return false;
        try
        {
            bool ok = kb.SendRealtimeFrame(data512);
            timing = kb.LastStreamTiming;
            return ok;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            if (ReferenceEquals(kb, _kb)) _lost = true; // the 2-second poll opens it again
            return false;
        }
        finally
        {
            Interlocked.Exchange(ref _lastFrameTick, Environment.TickCount64);
            _gate.Release();
        }
    }

    /// <summary>
    /// What the keys show right now (the F5 read-back, read-only), by LED index, or null if the keyboard didn't
    /// answer. Right after live frames these are still the streamed colors, so callers read only when idle.
    /// </summary>
    public Dictionary<int, (byte R, byte G, byte B)>? ReadLiveColors(out string? error)
    {
        error = null;
        var kb = _kb;
        if (kb is null || IsBusy || !_gate.Wait(0)) return null;
        try
        {
            var table = kb.ReadCustomTable();
            if (table.Length < SonixKeyboard.CustomTablePackets * 64) return null;
            var colors = new Dictionary<int, (byte, byte, byte)>();
            for (int i = 0; i + 4 <= table.Length; i += 4)
                colors[table[i]] = (table[i + 1], table[i + 2], table[i + 3]);
            return colors;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<bool> UploadAsync(LcdAnimation anim, IProgress<double> progress) =>
        RunAsync(kb => kb.UploadLcd(anim, _settings.LcdSlot, progress), "Upload complete");

    /// <summary>The message of a send that was refused because of a key's macro, until that is fixed.</summary>
    public string? Refused { get; private set; }

    /// <summary>The refused send's problem is still there in <paramref name="current"/>.</summary>
    public static bool StillRefused(string refused, KeyboardSetup current, KeyboardSetup onKeyboard, KeyboardModel model) =>
        current.MacroKeyProblem([SetupSection.Keys, SetupSection.Macros], onKeyboard, Sonix.Keyboard.Layout.KeyboardLayout.Load(model)) is { } problem
        && refused.EndsWith(problem);

    /// <summary>The settings changed: a refusal that no longer applies goes away.</summary>
    private void OnSettingsSaved(DeviceSettings s)
    {
        if (s != _settings || Refused is not { } refused || StillRefused(refused, s.CurrentSetup(), s.OnKeyboard, Model)) return;
        Refused = null;
        if (Status == refused) SetStatus(_kb is { } kb ? $"Connected: {kb.Product} (USB)" : "Changed. Ready to send.");
    }

    private void SetStatus(string s)
    {
        if (Status == s) return;
        Status = s;
        StatusChanged?.Invoke();
    }

    public void Dispose()
    {
        DeviceSettings.Saved -= OnSettingsSaved;
        _poll.Stop();
        _kb?.Dispose();
        _dongle?.Dispose();
    }
}
