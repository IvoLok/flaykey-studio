using System.ComponentModel;
using System.Diagnostics;
using Sonix.Keyboard.Hid;
using Sonix.Keyboard.Lcd;

namespace Sonix.Keyboard;

public enum ConnectionKind
{
    Usb,
    Dongle24G,
}

/// <summary>
/// The SONiX keyboard protocol shared by every <see cref="KeyboardModel"/>, reverse engineered from the stock
/// DeviceDriver.exe (AJAZZ AK980 V2 build; the AULA F108 Pro ships an older build with byte-identical command code).
/// Addresses in comments are the AK980 build; AGENTS.md maps them to the F108 build.
///
/// Wired transport:
///   MI_03 (usage page 0xFF13): 65-byte feature reports = report ID 0x00 + 64-byte command.
///   MI_02 (usage page 0xFF68): 4097-byte output reports = report ID 0x00 + 4096-byte LCD page.
/// Every transaction is: 04 18 (begin) -> 04 CMD ... COUNT -> COUNT data packets -> 04 02 (commit).
/// </summary>
public sealed class SonixKeyboard : IDisposable
{
    private const byte CmdPrefix = 0x04;
    private const byte OpBegin = 0x18;
    private const byte OpCommit = 0x02;
    private const byte OpLightConfig = 0x13;
    private const byte OpApply = 0xF0;
    private const byte OpCustomColors = 0x23;
    private const byte OpReadCustom = 0xF5;
    private const byte OpOptions = 0x17;
    private const byte CustomLightMode = 0x80;
    public const int CustomTablePackets = 9; // 576 bytes = [index, R, G, B] x 144, last two bytes AA 55
    private const byte OpKeyMapTop = 0x11;
    private const byte OpKeyMapFn = 0x27;
    private const byte OpMacroBegin = 0x19;
    private const byte OpMacroData = 0x15;
    private const byte OpLcdConfig = 0x28;
    private const byte OpLcdUpload = 0x72;

    private readonly IHidDevice _command;
    private readonly IHidDevice? _lcd;
    private readonly object _io = new();

    /// <summary>Pause before each command, from layouts/rgb-keyboard.xml &lt;cmd_delaytime value="35"/&gt;.</summary>
    public int CommandDelayMs { get; set; } = 35;

    public KeyboardModel Model { get; }
    public ConnectionKind Connection { get; }
    public string Product => _command.Info.Product;
    public LcdGeometry Lcd => Model.Lcd;

    /// <summary>Internal so the tests can wrap fake interfaces; everything else goes through <see cref="Open"/>.</summary>
    internal SonixKeyboard(KeyboardModel model, ConnectionKind kind, IHidDevice command, IHidDevice? lcd)
    {
        Model = model;
        Connection = kind;
        _command = command;
        _lcd = lcd;
    }

    /// <summary>Opens <paramref name="model"/> over USB (the only connection that accepts configuration commands), or returns null.</summary>
    public static SonixKeyboard? Open(KeyboardModel model)
    {
        var all = HidDevice.Enumerate(model.VendorId).Where(d => d.ProductId == model.ProductId).ToList();
        var usbCmd = all.FirstOrDefault(d => d.UsagePage == 0xFF13 && d.FeatureLength >= 65);
        if (usbCmd is null) return null;
        var usbLcd = all.FirstOrDefault(d => d.UsagePage == 0xFF68 && d.OutputLength >= 4097);
        var cmd = HidDevice.Open(usbCmd);
        try
        {
            return new SonixKeyboard(model, ConnectionKind.Usb, cmd, usbLcd is null ? null : HidDevice.Open(usbLcd));
        }
        catch
        {
            cmd.Dispose();
            throw;
        }
    }

    /// <summary>
    /// What is plugged in. The keyboard only enumerates over USB in wired mode; in 2.4G mode the cable just charges
    /// and the dongle is the only way to reach it.
    /// </summary>
    public static (bool Usb, bool Dongle) Detect(KeyboardModel model) =>
        (HidDevice.IsPresent(model.VendorId, model.ProductId),
         HidDevice.IsPresent(model.DongleVendorId, model.DongleProductId));

    /// <summary>Models currently plugged in, by cable or dongle.</summary>
    public static List<KeyboardModel> DetectAll() =>
        KeyboardModel.All.Where(m => Detect(m) is (true, _) or (_, true)).ToList();

    public static List<HidDeviceInfo> ListInterfaces(KeyboardModel model) =>
    [
        .. HidDevice.Enumerate(model.VendorId).Where(d => d.ProductId == model.ProductId),
        .. HidDevice.Enumerate(model.DongleVendorId).Where(d => d.ProductId == model.DongleProductId),
    ];

    // ---------------------------------------------------------------- transport

    /// <summary>Sends one 64-byte command packet (report ID 0 is prepended) and reads the device's echo/ack.</summary>
    public byte[] SendPacket(ReadOnlySpan<byte> packet64)
    {
        var report = new byte[65];
        packet64[..Math.Min(64, packet64.Length)].CopyTo(report.AsSpan(1));
        lock (_io)
        {
            Thread.Sleep(CommandDelayMs);
            _command.SetFeature(report);
            Thread.Sleep(CommandDelayMs);
            return _command.GetFeature(0);
        }
    }

    private byte[] SendCommand(byte op, byte arg = 0, int count = 0, params (int Index, byte Value)[] extra)
    {
        var p = new byte[64];
        p[0] = CmdPrefix;
        p[1] = op;
        p[2] = arg;
        p[8] = (byte)count;
        p[9] = (byte)(count >> 8);
        foreach (var (i, v) in extra) p[i] = v;
        return SendPacket(p);
    }

    private void Begin() => SendCommand(OpBegin);

    private byte[] Commit() => SendCommand(OpCommit);

    /// <summary>Sends packets without the GetFeature read-back (the stock app does this for data and 0xF0 apply packets).</summary>
    private void SendNoAck(ReadOnlySpan<byte> packet64)
    {
        var report = new byte[65];
        packet64[..Math.Min(64, packet64.Length)].CopyTo(report.AsSpan(1));
        lock (_io)
        {
            Thread.Sleep(CommandDelayMs);
            _command.SetFeature(report);
        }
    }

    private void Apply()
    {
        var p = new byte[64];
        p[0] = CmdPrefix;
        p[1] = OpApply;
        SendNoAck(p);
    }

    // ---------------------------------------------------------------- read-back

    /// <summary>
    /// Reads the per-key table back without changing anything (stock 0x42af70 with the read transport 0x44f840): send 04 F5,
    /// read the echo (report byte 4 == 1 means data follows); the first read after it repeats the echo, then the table comes
    /// 64 bytes per HidD_GetFeature, at most 9 packets; finish with 04 02. The table is [index R G B] x 144 with the LEDs'
    /// live colors (two reads during an animated effect differ). Returns the bytes received (a multiple of 64).
    /// </summary>
    public byte[] ReadCustomTable(int maxPackets = CustomTablePackets)
    {
        lock (_io)
        {
            Thread.Sleep(10);
            var cmd = new byte[65];
            cmd[1] = CmdPrefix;
            cmd[2] = OpReadCustom;
            Thread.Sleep(3);
            _command.SetFeature(cmd);
            Thread.Sleep(5);

            byte[]? echo = null;
            for (int i = 0; i < 10 && echo is null; i++)
            {
                try { echo = _command.GetFeature(0); }
                catch (Win32Exception) { Thread.Sleep(5); }
            }
            LastEcho = echo;

            var table = new byte[maxPackets * 64];
            int got = 0;
            if (echo is not null && echo[4] == 1)
            {
                for (int reads = 0; got < maxPackets && reads < maxPackets + 2; reads++)
                {
                    Thread.Sleep(3);
                    var sw = Stopwatch.StartNew();
                    byte[] r;
                    try { r = _command.GetFeature(0); }
                    catch (Win32Exception) { break; }
                    if (sw.ElapsedMilliseconds > 360) break;
                    if (r[1] == CmdPrefix && r[2] == OpReadCustom) continue;
                    r.AsSpan(1, 64).CopyTo(table.AsSpan(got * 64));
                    got++;
                }
            }
            Commit();
            return table[..(got * 64)];
        }
    }

    /// <summary>The last echo report read by <see cref="ReadCustomTable"/> (for diagnostics).</summary>
    public byte[]? LastEcho { get; private set; }

    // ---------------------------------------------------------------- real-time lighting

    /// <summary>
    /// Shows one frame of live LED colors (see <see cref="RealtimeFrame"/>), with the stock transport's timing (0x44efb0):
    /// header and commit wait 5 ms, are sent, wait 5 ms and are read back (sent once more if the status byte is FF);
    /// data packets go out 2 ms apart without read-back, stopping if the burst takes more than 100 ms.
    /// Only for models with <see cref="KeyboardModel.RealtimeLighting"/>. Returns false if the burst was cut short.
    /// </summary>
    public bool SendRealtimeFrame(byte[] data512)
    {
        if (!Model.RealtimeLighting) throw new NotSupportedException($"Real-time lighting hasn't been verified on the {Model.Name}");
        if (data512.Length != RealtimeFrame.DataBytes) throw new ArgumentException($"A frame is {RealtimeFrame.DataBytes} bytes");
        var total = Stopwatch.StartNew();
        lock (_io)
        {
            long lockWait = total.ElapsedMilliseconds;
            long headerMs = 0, dataMs = 0, commitMs = 0;
            string? stalled = null;
            byte[]? header = null, commit = null;
            bool complete = false;
            // The stock app raises the timer resolution around each frame (timeBeginPeriod(1) at 0x434230); without it
            // Sleep(2) lasts a whole 15.6 ms tick and the burst runs past the 100 ms limit.
            Native.KeepTimerResolution();
            Native.timeBeginPeriod(1);
            try
            {
                header = StreamCommand(RealtimeFrame.Header(), "header", ref stalled);
                headerMs = total.ElapsedMilliseconds - lockWait;
                if (header is null) return false; // the keyboard didn't answer: skip this frame, the next one starts over

                var report = new byte[65];
                var sw = Stopwatch.StartNew();
                complete = true;
                for (int i = 0; i < RealtimeFrame.Packets; i++)
                {
                    data512.AsSpan(i * 64, 64).CopyTo(report.AsSpan(1));
                    if (!_command.TrySetFeature(report, StreamTimeoutMs))
                    {
                        stalled = $"data packet {i + 1}: {_command.LastTimeout}";
                        complete = false;
                        break;
                    }
                    Thread.Sleep(2);
                    if (sw.ElapsedMilliseconds > 100 && i < RealtimeFrame.Packets - 1)
                    {
                        complete = false;
                        break;
                    }
                }
                LastStreamMs = dataMs = sw.ElapsedMilliseconds;
                // The stock caller only sends the commit when the transport reports success.
                long beforeCommit = total.ElapsedMilliseconds;
                if (complete)
                {
                    commit = StreamCommand(RealtimeFrame.Commit(), "commit", ref stalled);
                    complete = commit is not null;
                }
                commitMs = total.ElapsedMilliseconds - beforeCommit;
                return complete;
            }
            finally
            {
                Native.timeEndPeriod(1);
                LastStreamReplies = (header ?? [], commit);
                LastStreamTiming = new StreamTiming(lockWait, headerMs, dataMs, commitMs, stalled);
            }
        }
    }

    /// <summary>
    /// How long one live-frame request may take before it is given up (cancelled on the PC side; nothing else is sent).
    /// Normally a request takes a few ms; now and then the keyboard doesn't answer at all, and Windows would wait 5 s,
    /// freezing the lights (the stock app waits too). The frame is skipped and the next one starts with a new header,
    /// like a frame cut short by the stock 100 ms limit.
    /// </summary>
    public const int StreamTimeoutMs = 150;

    /// <summary>The replies to the last frame's header and commit (commit null if the frame was cut short), for diagnostics.</summary>
    public (byte[] Header, byte[]? Commit) LastStreamReplies { get; private set; }

    /// <summary>How long the last frame's data burst took.</summary>
    public long LastStreamMs { get; private set; }

    /// <summary>Where the last frame's time went, in ms, and which request the keyboard didn't answer, if any.</summary>
    public StreamTiming LastStreamTiming { get; private set; }

    public readonly record struct StreamTiming(long LockWait, long Header, long Data, long Commit, string? Stalled = null)
    {
        public long Total => LockWait + Header + Data + Commit;
        public override string ToString() =>
            $"wait {LockWait} + header {Header} + data {Data} + commit {Commit} = {Total} ms{(Stalled is null ? "" : $", no answer to the {Stalled}")}";
    }

    /// <summary>
    /// The stock streaming transport's short-packet path: 5 ms, SetFeature, 5 ms, GetFeature, once more if report byte 4
    /// is FF. Returns the reply, or null (with <paramref name="stalled"/> set) if the keyboard didn't answer in time.
    /// </summary>
    private byte[]? StreamCommand(byte[] packet64, string name, ref string? stalled)
    {
        var report = new byte[65];
        packet64.CopyTo(report.AsSpan(1));
        byte[]? reply = null;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            Thread.Sleep(5);
            if (!_command.TrySetFeature(report, StreamTimeoutMs))
            {
                stalled = $"{name} (send): {_command.LastTimeout}";
                return null;
            }
            Thread.Sleep(5);
            reply = _command.TryGetFeature(0, StreamTimeoutMs);
            if (reply is null)
            {
                stalled = $"{name} (reply): {_command.LastTimeout}";
                return null;
            }
            if (reply.Length <= 4 || reply[4] != 0xFF) break;
        }
        return reply;
    }

    // ---------------------------------------------------------------- lighting

    /// <summary>Sets the backlight effect (stock DeviceDriver.exe 0x42b190).</summary>
    public void SetLighting(LightSettings s)
    {
        lock (_io)
        {
            Begin();
            SendCommand(OpLightConfig, count: 1);
            SendNoAck(s.ToPacket());
            Commit();
            Apply();
        }
    }

    /// <summary>Win/Alt+Tab/Alt+F4 locks, Fn swap, sleep timer and key response level (stock 0x414060).</summary>
    public void SetOptions(KeyboardOptions o)
    {
        lock (_io)
        {
            Begin();
            SendCommand(OpOptions, 1, count: 1);
            SendNoAck(o.ToPacket());
            Commit();
        }
    }

    /// <summary>
    /// Switches to per-key custom lighting and writes one color per LED index (stock 0x44bda0 + 0x44beb0).
    /// LEDs missing from <paramref name="colors"/> are black.
    /// </summary>
    public void SetCustomColors(IReadOnlyDictionary<int, (byte R, byte G, byte B)> colors, int brightness = LightSettings.MaxLevel)
    {
        var mode = new byte[64];
        mode[0] = CustomLightMode;
        mode[9] = (byte)Math.Clamp(brightness, 0, LightSettings.MaxLevel);
        mode[14] = 0xAA;
        mode[15] = 0x55;

        var table = new byte[CustomTablePackets * 64];
        foreach (var (index, (r, g, b)) in colors)
        {
            if (index < 0 || index * 4 + 3 >= table.Length - 2) continue;
            table[index * 4] = (byte)index;
            table[index * 4 + 1] = r;
            table[index * 4 + 2] = g;
            table[index * 4 + 3] = b;
        }
        table[^2] = 0xAA;
        table[^1] = 0x55;

        lock (_io)
        {
            Begin();
            SendCommand(OpLightConfig, count: 1);
            SendNoAck(mode);
            Commit();
            Apply();

            Begin();
            SendCommand(OpCustomColors, count: CustomTablePackets);
            for (int i = 0; i < CustomTablePackets; i++)
                SendNoAck(table.AsSpan(i * 64, 64));
            Commit();
            Apply();
        }
    }

    /// <summary>
    /// The stock app's hidden "side light" command (stock 0x434300). Sent to both supported keyboards without a visible
    /// effect; kept for the CLI only.
    /// </summary>
    public void SetSideLight(SideLightMode mode)
    {
        var p = new byte[64];
        p[0] = (byte)mode;
        p[14] = 0xAA;
        p[15] = 0x55;
        lock (_io)
        {
            Begin();
            SendCommand(OpLightConfig, count: 1);
            SendNoAck(p);
            Commit();
            Apply();
        }
    }

    // ---------------------------------------------------------------- key remap and macros

    /// <summary>
    /// Writes one layer's key table (stock DeviceDriver.exe 0x4183e0): 04 18, then 04 11 (top layer) or 04 27 (Fn layer)
    /// with COUNT = 9, nine 64-byte packets of <see cref="KeyMap.EncodeLayer"/>, 04 02 and 04 F0 (both acknowledged).
    /// The whole layer is replaced: keys missing from <paramref name="actions"/> go back to their firmware default.
    /// </summary>
    public void SetKeyMap(KeyMapLayer layer, IReadOnlyDictionary<int, KeyAction> actions)
    {
        var table = KeyMap.EncodeLayer(actions);
        lock (_io)
        {
            Begin();
            SendCommand(layer == KeyMapLayer.Fn ? OpKeyMapFn : OpKeyMapTop, count: KeyMap.Packets);
            for (int i = 0; i < KeyMap.Packets; i++)
                SendNoAck(table.AsSpan(i * 64, 64));
            Commit();
            var apply = new byte[64];
            apply[0] = CmdPrefix;
            apply[1] = OpApply;
            SendPacket(apply);
        }
    }

    /// <summary>
    /// Stores the macro list (stock DeviceDriver.exe 0x42d820): 04 19, then 04 15 with COUNT = pages, 30 ms, the pages,
    /// 30 ms, 04 02. Slot numbers are the list positions; keys reference them with <see cref="KeyActionKind.Macro"/>.
    /// An empty list clears every macro.
    /// </summary>
    public void SetMacros(IReadOnlyList<Macro> macros)
    {
        var data = MacroCodec.Encode(macros, out int pages);
        lock (_io)
        {
            var begin = SendCommand(OpMacroBegin);
            var announce = SendCommand(OpMacroData, count: pages);
            Thread.Sleep(30);
            for (int i = 0; i < pages; i++)
                SendNoAck(data.AsSpan(i * 64, 64));
            Thread.Sleep(30);
            var commit = Commit();
            LastMacroReplies = $"{macros.Count} macros, {pages} packets; 19: {Status(begin)}, 15: {Status(announce)}, 02: {Status(commit)}";
        }

        static string Status(byte[] reply) => reply.Length > 4 ? reply[4].ToString("X2") : "none";
    }

    /// <summary>The keyboard's status bytes for the last <see cref="SetMacros"/> (the byte the stock transport checks for 01), for the log.</summary>
    public string? LastMacroReplies { get; private set; }

    // ---------------------------------------------------------------- LCD

    /// <summary>
    /// Sets the LCD clock (stock 0x423920). <paramref name="slot"/> is the screen page the stock app sends with the clock
    /// ("currently selected list item + 1"); it also switches which page the screen shows.
    /// </summary>
    public void SyncClock(DateTime now, byte slot = 1)
    {
        lock (_io)
        {
            Begin();
            SendCommand(OpLcdConfig, extra: (8, 1));
            var p = new byte[64];
            p[0] = 0x00;
            p[1] = slot;
            p[2] = 0x5A;
            p[3] = (byte)(now.Year % 2000);
            p[4] = (byte)now.Month;
            p[5] = (byte)now.Day;
            p[6] = (byte)now.Hour;
            p[7] = (byte)now.Minute;
            p[8] = (byte)now.Second;
            p[10] = (byte)now.DayOfWeek; // SYSTEMTIME.wDayOfWeek: Sunday = 0
            p[62] = 0xAA;
            p[63] = 0x55;
            SendPacket(p);
            Commit();
        }
    }

    /// <summary>Uploads an animation to the LCD (stock 0x422960). <paramref name="progress"/> receives 0..1.</summary>
    public void UploadLcd(LcdAnimation animation, byte slot = 1, IProgress<double>? progress = null)
    {
        if (_lcd is null) throw new InvalidOperationException("LCD interface not found (USB cable required for uploads)");
        var blob = animation.Encode();
        int pages = blob.Length / LcdGeometry.PageSize;
        lock (_io)
        {
            Begin();
            SendCommand(OpLcdUpload, slot, pages);
            var report = new byte[LcdGeometry.PageSize + 1];
            for (int i = 0; i < pages; i++)
            {
                Buffer.BlockCopy(blob, i * LcdGeometry.PageSize, report, 1, LcdGeometry.PageSize);
                _lcd.Write(report, timeoutMs: 3000);
                _lcd.Read(300); // device acks each page; the stock app waits up to 300 ms
                progress?.Report((i + 1) / (double)pages);
            }
            Commit();
        }
    }

    public void Dispose()
    {
        _command.Dispose();
        _lcd?.Dispose();
    }
}
