using Sonix.Keyboard.Hid;

namespace KeyboardStudio.Tests;

/// <summary>
/// Stands in for the keyboard's command interface: records every report and answers reads with an echo of the last
/// packet, report byte 4 set to a status (01, or FF for 04 02 like the real F108 Pro in the stream).
/// </summary>
internal sealed class FakeHid : IHidDevice
{
    private byte[] _last = new byte[65];

    /// <summary>Every call: "set"/"get"/"write"/"read" with the 64-byte packet (report ID removed).</summary>
    public List<(string Op, byte[] Packet)> Log { get; } = new();

    /// <summary>Leave the Nth time-limited SetFeature / GetFeature call (1-based) unanswered, like the keyboard sometimes does.</summary>
    public int StallSetCall { get; set; }
    public int StallGetCall { get; set; }
    private int _trySets, _tryGets;

    public HidDeviceInfo Info { get; } = new("fake", 0x0C45, 0x800A, 3, 0xFF13, 1, 65, 65, 65, "Fake keyboard");
    public string? LastTimeout { get; private set; }

    public void SetFeature(ReadOnlySpan<byte> report)
    {
        _last = report.ToArray();
        Log.Add(("set", _last[1..65]));
    }

    public byte[] GetFeature(byte reportId = 0)
    {
        var reply = (byte[])_last.Clone();
        reply[4] = (byte)(_last[1] == 0x04 && _last[2] == 0x02 ? 0xFF : 0x01);
        Log.Add(("get", reply[1..65]));
        return reply;
    }

    public bool TrySetFeature(ReadOnlySpan<byte> report, int timeoutMs)
    {
        if (++_trySets == StallSetCall) { LastTimeout = "fake stall"; return false; }
        SetFeature(report);
        return true;
    }

    public byte[]? TryGetFeature(byte reportId, int timeoutMs)
    {
        if (++_tryGets == StallGetCall) { LastTimeout = "fake stall"; return null; }
        return GetFeature(reportId);
    }

    public void Write(ReadOnlySpan<byte> report, int timeoutMs = 2000) => Log.Add(("write", report.ToArray()));
    public byte[]? Read(int timeoutMs = 1000) { Log.Add(("read", [])); return new byte[65]; }
    public void Dispose() { }

    /// <summary>The sequence as short strings: "set 04 18", "get", "set 04 13 00 00 00 00 00 00 01" …</summary>
    public List<string> Sequence() => Log.Select(e => e.Op == "set" ? "set " + Hex.Of(e.Packet) : e.Op).ToList();

    /// <summary>The packets sent with SetFeature, in order.</summary>
    public List<byte[]> Sent() => Log.Where(e => e.Op == "set").Select(e => e.Packet).ToList();
}
