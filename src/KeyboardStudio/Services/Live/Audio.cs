using System.Runtime.InteropServices;

namespace KeyboardStudio.Services.Live;

/// <summary>
/// Windows Core Audio through COM, with no extra packages: loopback capture of what the PC plays (for the music
/// visualizer) and the endpoint volume/mute of the speakers and microphone (for alerts). Nothing is recorded or
/// stored: samples only feed the spectrum, and the microphone is never captured, only its mute state is read.
/// All objects must be used on the thread that created them (the live-lighting thread, an MTA thread).
/// </summary>
internal static class CoreAudio
{
    public const int Render = 0;   // eRender
    public const int Capture = 1;  // eCapture
    public const int Console = 0;  // eConsole

    public static IMMDevice? DefaultEndpoint(int flow)
    {
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            return enumerator.GetDefaultAudioEndpoint(flow, Console, out var device) == 0 ? device : null;
        }
        catch (COMException)
        {
            return null;
        }
    }

    public static string? Id(IMMDevice device) => device.GetId(out var id) == 0 ? id : null;

    public static T? Activate<T>(IMMDevice device) where T : class
    {
        var iid = typeof(T).GUID;
        return device.Activate(ref iid, 0x17 /* CLSCTX_ALL */, IntPtr.Zero, out var obj) == 0 ? obj as T : null;
    }
}

/// <summary>Speaker volume and microphone mute, read on demand.</summary>
internal sealed class EndpointLevels
{
    private IAudioEndpointVolume? _speakers, _mic;
    private string? _speakersId, _micId;
    private DateTime _lastCheck = DateTime.MinValue;

    /// <summary>Follows the default devices (headphones plugged in...), at most every 3 s.</summary>
    private void Refresh()
    {
        if (DateTime.Now - _lastCheck < TimeSpan.FromSeconds(3)) return;
        _lastCheck = DateTime.Now;
        (_speakers, _speakersId) = Reopen(CoreAudio.Render, _speakers, _speakersId);
        (_mic, _micId) = Reopen(CoreAudio.Capture, _mic, _micId);
    }

    private static (IAudioEndpointVolume?, string?) Reopen(int flow, IAudioEndpointVolume? current, string? currentId)
    {
        var device = CoreAudio.DefaultEndpoint(flow);
        if (device is null) return (null, null);
        var id = CoreAudio.Id(device);
        if (id == currentId && current is not null) return (current, currentId);
        return (CoreAudio.Activate<IAudioEndpointVolume>(device), id);
    }

    /// <summary>Speaker volume 0..1 and mute, or null if there is no output device.</summary>
    public (float Level, bool Muted)? Speakers()
    {
        Refresh();
        try
        {
            if (_speakers is null || _speakers.GetMasterVolumeLevelScalar(out var level) != 0 || _speakers.GetMute(out var muted) != 0) return null;
            return (level, muted);
        }
        catch (COMException)
        {
            _speakers = null;
            return null;
        }
    }

    /// <summary>True when the default microphone is muted in Windows; null if there is none.</summary>
    public bool? MicMuted()
    {
        Refresh();
        try
        {
            if (_mic is null || _mic.GetMute(out var muted) != 0) return null;
            return muted;
        }
        catch (COMException)
        {
            _mic = null;
            return null;
        }
    }
}

/// <summary>Loopback capture of the default output device (or of one process, see <see cref="ProcessAudio"/>), mixed to mono floats.</summary>
internal sealed class LoopbackCapture : IDisposable
{
    /// <summary>Captures the default speakers.</summary>
    public LoopbackCapture() { }

    /// <summary>Captures only what process <paramref name="processId"/> and its children play.</summary>
    public LoopbackCapture(uint processId) => _pid = processId;

    private readonly uint _pid;
    private readonly AutoResetEvent _ready = new(false);
    private const int AUDCLNT_STREAMFLAGS_EVENTCALLBACK = 0x00040000;
    private const int AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM = unchecked((int)0x80000000);
    private const int AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY = 0x08000000;
    private const int AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
    private const int AUDCLNT_BUFFERFLAGS_SILENT = 0x2;
    private static readonly Guid FloatSubtype = new("00000003-0000-0010-8000-00aa00389b71");
    private static readonly Guid PcmSubtype = new("00000001-0000-0010-8000-00aa00389b71");

    private IAudioClient? _client;
    private IAudioCaptureClient? _capture;
    private string? _deviceId;
    private int _channels, _bits;
    private bool _float;
    private DateTime _lastDeviceCheck = DateTime.MinValue;
    private readonly System.Diagnostics.Stopwatch _sinceData = System.Diagnostics.Stopwatch.StartNew();

    public int SampleRate { get; private set; } = 48000;

    /// <summary>The newest mono samples, oldest first (a ring of <see cref="Window"/> samples).</summary>
    public float[] Window { get; } = new float[2048];
    private int _write;

    /// <summary>Appends what arrived since the last call to <see cref="Window"/>. Returns false while no device is available.</summary>
    public bool Pull()
    {
        if (DateTime.Now - _lastDeviceCheck > TimeSpan.FromSeconds(3))
        {
            _lastDeviceCheck = DateTime.Now;
            if (_pid != 0)
            {
                if (_client is null) OpenProcess();
            }
            else
            {
            var device = CoreAudio.DefaultEndpoint(CoreAudio.Render);
            var id = device is null ? null : CoreAudio.Id(device);
            if (id != _deviceId || _client is null)
            {
                Close();
                if (device is not null) Open(device, id);
            }
            }
        }
        if (_capture is null) return false;
        try
        {
            bool received = false;
            while (_capture.GetNextPacketSize(out uint frames) == 0 && frames > 0)
            {
                if (_capture.GetBuffer(out var data, out frames, out uint flags, out _, out _) != 0) break;
                Append(data, (int)frames, (flags & AUDCLNT_BUFFERFLAGS_SILENT) != 0);
                _capture.ReleaseBuffer(frames);
                received = true;
            }
            // While no app plays anything, Windows delivers no loopback packets at all (not silent ones). Without this
            // the window would keep the last sound heard, and the visualizer would freeze on it.
            if (received) _sinceData.Restart();
            else if (_sinceData.ElapsedMilliseconds > 60)
            {
                Append(IntPtr.Zero, (int)Math.Min(Window.Length, _sinceData.ElapsedMilliseconds * SampleRate / 1000), silent: true);
                _sinceData.Restart();
            }
            return true;
        }
        catch (COMException)
        {
            Close(); // the device went away; reopened on the next check
            return false;
        }
    }

    /// <summary>For the tests: appends mono samples as if they had been captured.</summary>
    internal void Feed(ReadOnlySpan<float> mono)
    {
        foreach (var s in mono)
        {
            Window[_write % Window.Length] = s;
            _write = (_write + 1) % (Window.Length * 1024);
        }
    }

    /// <summary>Copies <see cref="Window"/> in time order into <paramref name="dest"/> (its length, newest last).</summary>
    public void Latest(float[] dest)
    {
        int n = dest.Length, start = _write - n;
        for (int i = 0; i < n; i++) dest[i] = Window[((start + i) % Window.Length + Window.Length) % Window.Length];
    }

    private void Append(IntPtr data, int frames, bool silent)
    {
        int stride = _channels * _bits / 8;
        for (int f = 0; f < frames; f++)
        {
            float sum = 0;
            if (!silent)
            {
                for (int c = 0; c < _channels; c++)
                {
                    int offset = f * stride + c * _bits / 8;
                    sum += _float ? BitConverter.Int32BitsToSingle(Marshal.ReadInt32(data, offset))
                        : _bits == 16 ? Marshal.ReadInt16(data, offset) / 32768f
                        : _bits == 32 ? Marshal.ReadInt32(data, offset) / 2147483648f
                        : 0;
                }
            }
            Window[_write % Window.Length] = sum / Math.Max(1, _channels);
            _write = (_write + 1) % (Window.Length * 1024);
        }
    }

    private void Open(IMMDevice device, string? id)
    {
        try
        {
            var client = CoreAudio.Activate<IAudioClient>(device);
            if (client is null || client.GetMixFormat(out var format) != 0) return;
            try
            {
                // WAVEFORMATEX: tag, channels, rate, avg bytes, block align, bits, cbSize [, WAVEFORMATEXTENSIBLE tail].
                int tag = Marshal.ReadInt16(format, 0);
                _channels = Marshal.ReadInt16(format, 2);
                SampleRate = Marshal.ReadInt32(format, 4);
                _bits = Marshal.ReadInt16(format, 14);
                _float = tag == 3;
                if (tag == unchecked((short)0xFFFE))
                {
                    var sub = Marshal.PtrToStructure<Guid>(format + 24);
                    _float = sub == FloatSubtype;
                    if (!_float && sub != PcmSubtype) return;
                }
                if (_channels <= 0 || (_float && _bits != 32) || (!_float && _bits is not (16 or 32))) return;
                // 100 ms buffer in shared loopback mode.
                if (client.Initialize(0, AUDCLNT_STREAMFLAGS_LOOPBACK, 1_000_000, 0, format, IntPtr.Zero) != 0) return;
            }
            finally
            {
                Marshal.FreeCoTaskMem(format);
            }
            var iid = typeof(IAudioCaptureClient).GUID;
            if (client.GetService(ref iid, out var svc) != 0 || svc is not IAudioCaptureClient capture) return;
            if (client.Start() != 0) return;
            _client = client;
            _capture = capture;
            _deviceId = id;
        }
        catch (COMException)
        {
            Close();
        }
    }

    /// <summary>Process loopback has no mix format to ask for: 48 kHz 16-bit stereo, converted by Windows.</summary>
    private void OpenProcess()
    {
        var client = ProcessAudio.Open(_pid);
        if (client is null) return;
        IntPtr format = Marshal.AllocHGlobal(18);
        try
        {
            // WAVEFORMATEX: PCM, stereo, 48 kHz, 4 bytes a frame, 16 bits.
            Marshal.WriteInt16(format, 0, 1);
            Marshal.WriteInt16(format, 2, 2);
            Marshal.WriteInt32(format, 4, 48000);
            Marshal.WriteInt32(format, 8, 48000 * 4);
            Marshal.WriteInt16(format, 12, 4);
            Marshal.WriteInt16(format, 14, 16);
            Marshal.WriteInt16(format, 16, 0);
            int flags = AUDCLNT_STREAMFLAGS_LOOPBACK | AUDCLNT_STREAMFLAGS_EVENTCALLBACK | AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM | AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY;
            if (client.Initialize(0, flags, 2_000_000, 0, format, IntPtr.Zero) != 0) return;
            // Required with the event flag; packets are still read by polling.
            if (client.SetEventHandle(_ready.SafeWaitHandle.DangerousGetHandle()) != 0) return;
            var iid = typeof(IAudioCaptureClient).GUID;
            if (client.GetService(ref iid, out var svc) != 0 || svc is not IAudioCaptureClient capture) return;
            if (client.Start() != 0) return;
            (_channels, _bits, _float, SampleRate) = (2, 16, false, 48000);
            _client = client;
            _capture = capture;
        }
        catch (COMException)
        {
            Close();
        }
        finally
        {
            Marshal.FreeHGlobal(format);
        }
    }

    private void Close()
    {
        try { _client?.Stop(); } catch (COMException) { }
        _client = null;
        _capture = null;
        _deviceId = null;
    }

    public void Dispose() => Close();
}

// ------------------------------------------------------------------ COM interfaces (only the methods used, in vtable order)

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
internal class MMDeviceEnumeratorCom;

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
    [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDevice
{
    [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    [PreserveSig] int OpenPropertyStore(int access, out IntPtr properties);
    [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
}

[ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioClient
{
    [PreserveSig] int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
    [PreserveSig] int GetBufferSize(out uint frames);
    [PreserveSig] int GetStreamLatency(out long latency);
    [PreserveSig] int GetCurrentPadding(out uint padding);
    [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
    [PreserveSig] int GetMixFormat(out IntPtr format);
    [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
    [PreserveSig] int Start();
    [PreserveSig] int Stop();
    [PreserveSig] int Reset();
    [PreserveSig] int SetEventHandle(IntPtr handle);
    [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
}

[ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioCaptureClient
{
    [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
    [PreserveSig] int ReleaseBuffer(uint frames);
    [PreserveSig] int GetNextPacketSize(out uint frames);
}

[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioEndpointVolume
{
    [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
    [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
    [PreserveSig] int GetChannelCount(out uint count);
    [PreserveSig] int SetMasterVolumeLevel(float levelDb, ref Guid context);
    [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
    [PreserveSig] int GetMasterVolumeLevel(out float levelDb);
    [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
    [PreserveSig] int SetChannelVolumeLevel(uint channel, float levelDb, ref Guid context);
    [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
    [PreserveSig] int GetChannelVolumeLevel(uint channel, out float levelDb);
    [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
    [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
    [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
}

[ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionManager2
{
    [PreserveSig] int GetAudioSessionControl(IntPtr sessionGuid, int flags, out IntPtr control);
    [PreserveSig] int GetSimpleAudioVolume(IntPtr sessionGuid, int flags, out IntPtr volume);
    [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
}

[ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionEnumerator
{
    [PreserveSig] int GetCount(out int count);
    [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
}

[ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionControl2
{
    [PreserveSig] int GetState(out int state);
    [PreserveSig] int GetDisplayName(out IntPtr name);
    [PreserveSig] int SetDisplayName(IntPtr name, IntPtr context);
    [PreserveSig] int GetIconPath(out IntPtr path);
    [PreserveSig] int SetIconPath(IntPtr path, IntPtr context);
    [PreserveSig] int GetGroupingParam(out Guid group);
    [PreserveSig] int SetGroupingParam(IntPtr group, IntPtr context);
    [PreserveSig] int RegisterAudioSessionNotification(IntPtr client);
    [PreserveSig] int UnregisterAudioSessionNotification(IntPtr client);
    [PreserveSig] int GetSessionIdentifier(out IntPtr id);
    [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
    [PreserveSig] int GetProcessId(out uint pid);
}

[ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioMeterInformation
{
    [PreserveSig] int GetPeakValue(out float peak);
}
