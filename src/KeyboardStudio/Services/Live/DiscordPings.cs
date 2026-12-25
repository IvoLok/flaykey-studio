using System.Diagnostics;
using System.Runtime.InteropServices;

namespace KeyboardStudio.Services.Live;

/// <summary>
/// Tells a short sound (a notification ping) from longer sound in one audio stream's level meter. A ping is a burst
/// of <see cref="MinMs"/>..<see cref="MaxMs"/> followed by <see cref="QuietMs"/> of quiet. Pure logic, for the tests.
/// </summary>
public sealed class PingDetector
{
    public const float Loud = 0.02f, Quiet = 0.01f;
    public const int MinMs = 100, MaxMs = 700, QuietMs = 200;

    private long? _start;
    private long _lastLoud;

    /// <summary>Feeds one meter reading at <paramref name="ms"/>; true when a ping just ended.</summary>
    public bool Feed(float peak, long ms)
    {
        if (peak >= Loud || (_start is not null && peak >= Quiet))
        {
            _start ??= ms;
            _lastLoud = ms;
            return false;
        }
        if (_start is not { } start || ms - _lastLoud < QuietMs) return false;
        long length = _lastLoud - start;
        _start = null;
        return length is >= MinMs and <= MaxMs;
    }
}

/// <summary>
/// Voice-chat loudness as a glow level: rises at once when someone talks, fades over about half a second after they
/// stop, and ignores hiss below <see cref="Floor"/>. Feed it a peak reading every 25 ms. Pure logic, for the tests.
/// </summary>
public sealed class VoiceMeter
{
    public const float Floor = 0.008f, Full = 0.12f;
    private double _level;

    public double Feed(float peak)
    {
        double target = Math.Clamp((peak - Floor) / (Full - Floor), 0, 1);
        // Speech has gaps between syllables: rise fast, fall slowly so the glow doesn't flicker.
        _level = target > _level ? _level + (target - _level) * 0.6 : _level * 0.88;
        if (_level < 0.02) _level = 0;
        return _level;
    }
}

/// <summary>
/// Discord doesn't blink its taskbar button while you're in a game, but it still plays its message sound. Discord plays
/// UI sounds (message pings) through its audio helper process (Chromium's audio service) and voice chat through the
/// main window's process, so pings come only from the helper's stream (voice never triggers a pulse) and the voice-chat
/// indicator only from the other Discord streams. Only levels are read, never the sound itself.
/// </summary>
public static class DiscordPings
{
    private static Thread? _thread;

    public static void Start()
    {
        if (_thread is not null) return;
        _thread = new Thread(Run) { IsBackground = true, Name = "Discord pings" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    private static bool PingsWanted() => App.Devices.Any(d => d.Live is not null && d.Settings.Live.DiscordSoundAlert);
    private static bool VoiceWanted() => App.Devices.Any(d => d.Live is not null && d.Settings.Live.DiscordVoice);

    /// <summary>Whose voice the meter shows (the first keyboard with the meter on decides).</summary>
    private static VoiceSource Source() =>
        App.Devices.FirstOrDefault(d => d.Live is not null && d.Settings.Live.DiscordVoice)?.Settings.Live.DiscordVoiceSource ?? VoiceSource.Others;

    /// <summary>How loud your own voice is right now, 0..1 (0 unless the meter shows you: Me or Both). Read by the engines.</summary>
    public static double MyLevel => Volatile.Read(ref _myLevel);

    private static double _myLevel;

    /// <summary>How loud voice chat is right now, 0..1 (0 when nobody talks or the indicator is off). Read by the engines.</summary>
    public static double VoiceLevel => Volatile.Read(ref _voiceLevel);

    private static double _voiceLevel;

    /// <summary>The pitch bars: one per number-pad column, low voices first.</summary>
    public const int VoiceBands = 4;

    /// <summary>How loud each pitch range of the voices is now, 0..1 (all 0 without the Discord-only capture). Read by the engines.</summary>
    public static double[] VoicePitch => Volatile.Read(ref _bands);

    private static double[] _bands = new double[VoiceBands];

    /// <summary>Whether Discord's voice is captured on its own right now (so the pitch bars work).</summary>
    public static bool PitchWorks => Volatile.Read(ref _pitchWorks);

    private static bool _pitchWorks;

    /// <summary>What a process's audio is: Discord's message sounds (the audio helper), Discord voice chat (its other processes), or another app's sound.</summary>
    private enum Kind { None, Pings, Voice, Other }

    private static void Run()
    {
        var kinds = new Dictionary<uint, Kind>();
        var streams = new List<(uint Pid, Kind Kind, IAudioMeterInformation Meter, PingDetector Detector)>();
        var voice = new VoiceMeter();
        LoopbackCapture? capture = null;
        uint capturePid = 0;
        var pitch = new Spectrum(80, 5000); // voices: from a deep voice to the sharp "s"
        var samples = new float[1024];
        var bands = new double[VoiceBands];
        var mic = new MicLevel();
        var myVoice = new VoiceMeterForMic();
        var clock = Stopwatch.StartNew();
        long nextScan = 0;
        while (true)
        {
            try
            {
                bool pings = PingsWanted(), talk = VoiceWanted();
                if (!pings && !talk)
                {
                    streams.Clear();
                    capture?.Dispose();
                    capture = null;
                    capturePid = 0;
                    Volatile.Write(ref _voiceLevel, 0);
                    Thread.Sleep(1000);
                    continue;
                }
                long now = clock.ElapsedMilliseconds;
                if (now >= nextScan)
                {
                    Scan(streams, kinds);
                    nextScan = now + 3000;
                }
                bool ping = false, pingSounding = false;
                float loudest = 0, others = 0;
                foreach (var (_, kind, meter, detector) in streams)
                {
                    if (meter.GetPeakValue(out float peak) != 0) continue;
                    if (kind == Kind.Pings)
                    {
                        pingSounding |= peak > 0.01f;
                        if (detector.Feed(peak, now)) ping = true;
                    }
                    else if (kind == Kind.Voice) loudest = Math.Max(loudest, peak);
                    else if (kind == Kind.Other) others += peak;
                }
                if (ping && pings) Pulse();
                float voicePeak = VoicePeak(loudest, others);
                // Best: hear only what Discord's voice process plays (see ProcessAudio). The levels above stay as the
                // fallback where Windows can't capture one app.
                uint voicePid = talk ? streams.FirstOrDefault(s => s.Kind == Kind.Voice).Pid : 0;
                if (voicePid != capturePid)
                {
                    capture?.Dispose();
                    capture = voicePid == 0 ? null : new LoopbackCapture(voicePid);
                    capturePid = voicePid;
                }
                bool captured = capture?.Pull() == true;
                if (captured && capture is not null)
                {
                    capture.Latest(samples);
                    voicePeak = pingSounding ? 0 : samples.Max(Math.Abs); // a message sound isn't someone talking
                    pitch.Update(capture, 5, pingSounding ? 0 : 1);
                    for (int c = 0; c < VoiceBands; c++) bands[c] = pitch.Range((double)c / VoiceBands, (c + 1.0) / VoiceBands);
                }
                else Array.Clear(bands);
                // Your own voice (opt-in): the microphone's level only, never its sound.
                var source = talk ? Source() : VoiceSource.Others;
                float mine = source == VoiceSource.Others ? 0 : mic.Peak();
                // Each kept apart, so the pad can color them apart (Both).
                Volatile.Write(ref _pitchWorks, captured);
                Volatile.Write(ref _bands, (double[])bands.Clone());
                Volatile.Write(ref _voiceLevel, talk && source != VoiceSource.Mine ? voice.Feed(voicePeak) : 0);
                Volatile.Write(ref _myLevel, source == VoiceSource.Others ? 0 : myVoice.Feed(mine));
                Thread.Sleep(streams.Count == 0 && source == VoiceSource.Others ? 500 : 25);
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidComObjectException)
            {
                // The speakers changed or a stream went away: look again.
                streams.Clear();
                Volatile.Write(ref _voiceLevel, 0);
                nextScan = 0;
                Thread.Sleep(1000);
            }
        }
    }

    /// <summary>Finds the audio streams on the default speakers that belong to Discord.</summary>
    private static void Scan(List<(uint Pid, Kind Kind, IAudioMeterInformation Meter, PingDetector Detector)> streams, Dictionary<uint, Kind> kinds)
    {
        var device = CoreAudio.DefaultEndpoint(CoreAudio.Render);
        var manager = device is null ? null : CoreAudio.Activate<IAudioSessionManager2>(device);
        var found = new List<(uint, Kind, IAudioMeterInformation, PingDetector)>();
        if (manager is not null && manager.GetSessionEnumerator(out var sessions) == 0 && sessions.GetCount(out int count) == 0)
        {
            for (int i = 0; i < count; i++)
            {
                if (sessions.GetSession(i, out var session) != 0 || session is not IAudioSessionControl2 control) continue;
                if (control.GetProcessId(out uint pid) != 0 || pid == 0) continue;
                if (!kinds.TryGetValue(pid, out var kind)) kinds[pid] = kind = KindOf(pid);
                if (kind == Kind.None || session is not IAudioMeterInformation meter) continue;
                // Keep the detector of a stream already watched, so a ping isn't cut in half by the rescan.
                var old = streams.FirstOrDefault(s => s.Pid == pid);
                found.Add((pid, kind, meter, old.Detector ?? new PingDetector()));
            }
        }
        streams.Clear();
        streams.AddRange(found);
    }

    /// <summary>
    /// How loud Discord voices are. Discord also listens to everything the PC plays (for its echo cancellation), and
    /// Windows reports that as Discord's own level, so music would look like talking. The other apps' levels are taken
    /// off: a mix is never louder than its parts added up, so sound Discord only listens to cancels out, and real
    /// voices still show (alone fully, over music a little less).
    /// </summary>
    internal static float VoicePeak(float discord, float others) => Math.Max(0, discord - others);

    private static Kind KindOf(uint pid)
    {
        try
        {
            using var p = Process.GetProcessById((int)pid);
            if (pid == Environment.ProcessId) return Kind.None; // our own music visualizer listens to everything too
            if (!IsDiscordName(p.ProcessName)) return Kind.Other;
            return CommandLine(p) is { } cl && IsAudioHelperCommandLine(cl) ? Kind.Pings : Kind.Voice;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return Kind.None;
        }
    }

    private static bool IsDiscordName(string name) =>
        name.Equals("Discord", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("DiscordPTB", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("DiscordCanary", StringComparison.OrdinalIgnoreCase);

    private static void Pulse()
    {
        foreach (var d in App.Devices)
            if (d.Live is { } live && d.Settings.Live.DiscordSoundAlert)
                live.Attention(AttentionWatcher.ColorFor(d.Settings.Live, "discord"));
        AttentionWatcher.Remind("discord", discord: true);
    }

    internal static bool IsDiscordAudioHelper(uint pid) => KindOf(pid) == Kind.Pings;

    internal static bool IsAudioHelperCommandLine(string commandLine) =>
        commandLine.Contains("--utility-sub-type=audio.mojom.AudioService", StringComparison.OrdinalIgnoreCase);

    /// <summary>Another process's command line (Windows 8.1 and later; works for processes of the same user).</summary>
    private static string? CommandLine(Process p)
    {
        IntPtr handle = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, p.Id);
        if (handle == IntPtr.Zero) return null;
        try
        {
            int size = 4096;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                var buffer = Marshal.AllocHGlobal(size);
                try
                {
                    int status = NtQueryInformationProcess(handle, 60 /* ProcessCommandLineInformation */, buffer, size, out int needed);
                    if (status == 0)
                    {
                        // A UNICODE_STRING: length in bytes, then a pointer to the text (inside the same buffer).
                        int length = Marshal.ReadInt16(buffer) & 0xFFFF;
                        var text = Marshal.ReadIntPtr(buffer, IntPtr.Size);
                        return Marshal.PtrToStringUni(text, length / 2);
                    }
                    if (needed <= size) return null;
                    size = needed;
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            return null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(IntPtr process, int infoClass, IntPtr info, int size, out int returned);
}

/// <summary>The default microphone's level (0 while it's muted in Windows). Only the level is read, never the sound.</summary>
internal sealed class MicLevel
{
    private IAudioMeterInformation? _meter;
    private IAudioEndpointVolume? _volume;
    private DateTime _lastOpen = DateTime.MinValue;

    public float Peak()
    {
        if (DateTime.Now - _lastOpen > TimeSpan.FromSeconds(3))
        {
            _lastOpen = DateTime.Now; // follows a change of the default microphone
            var device = CoreAudio.DefaultEndpoint(CoreAudio.Capture);
            _meter = device is null ? null : CoreAudio.Activate<IAudioMeterInformation>(device);
            _volume = device is null ? null : CoreAudio.Activate<IAudioEndpointVolume>(device);
        }
        try
        {
            if (_volume is not null && _volume.GetMute(out bool muted) == 0 && muted) return 0;
            return _meter is not null && _meter.GetPeakValue(out float peak) == 0 ? peak : 0;
        }
        catch (COMException)
        {
            _meter = null;
            _volume = null;
            return 0;
        }
    }
}

/// <summary>
/// Your own voice as 0..1: like <see cref="VoiceMeter"/>, but scaled to how loud you usually talk (microphones differ
/// far more than what Discord plays), so a normal sentence fills about the same as someone else's.
/// </summary>
internal sealed class VoiceMeterForMic
{
    private readonly VoiceMeter _shape = new();
    private float _loud = 0.1f;

    public double Feed(float peak)
    {
        if (peak < 0.015f) peak = 0; // the microphone's own hiss and the room
        // Your loudest lately, forgotten over about half a minute; never so low that breathing fills the pad.
        _loud = Math.Max(Math.Max(peak, _loud * 0.9985f), 0.05f);
        float scaled = peak / _loud * VoiceMeter.Full;
        return _shape.Feed(scaled);
    }
}
