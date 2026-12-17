namespace Sonix.Keyboard;

/// <summary>
/// The real-time lighting stream (opcode 0x20), as the stock app uses it for its music visualizer and custom-light
/// preview (AULA F108 Pro build: 0x432920 / 0x427fe0, sent by the transport at 0x44efb0, driven by a worker thread
/// every 30 ms at most). It sets the LEDs' live colors only: no begin (04 18) and no apply (04 F0), unlike the
/// commands that store settings.
///
/// One frame: 04 20 with [8] = 8, read back; 8 × 64 data bytes, one HidD_SetFeature each with 2 ms between and no
/// read-back (the stock transport gives up after 100 ms); 04 02, read back. The data is up to 128 entries of
/// [LED index, R, G, B] (the same LED indexes as the per-key table), each channel scaled by the stock code's
/// brightness factor as value × factor / 256, zero-filled.
/// </summary>
public static class RealtimeFrame
{
    public const byte Opcode = 0x20;
    /// <summary>Data packets per frame on the full-size layouts (the stock app's other branch, 3 packets of one byte per key, isn't used by any supported keyboard).</summary>
    public const int Packets = 8;
    public const int DataBytes = Packets * 64;
    public const int MaxEntries = DataBytes / 4;
    /// <summary>The stock worker thread's period (0x1e ms at 0x416a40); never stream faster.</summary>
    public const int MinFrameMs = 30;

    public static byte[] Header()
    {
        var p = new byte[64];
        p[0] = 0x04;
        p[1] = Opcode;
        p[8] = Packets;
        return p;
    }

    public static byte[] Commit()
    {
        var p = new byte[64];
        p[0] = 0x04;
        p[1] = 0x02;
        return p;
    }

    /// <summary>
    /// Builds the 512 data bytes. <paramref name="factor"/> is the stock brightness factor (0..255): every channel is
    /// sent as value × factor / 256, exactly like the stock code, so 255 gives at most 254.
    /// LED indexes outside 0..255 are skipped; more than <see cref="MaxEntries"/> entries throw.
    /// </summary>
    public static byte[] Encode(IEnumerable<KeyValuePair<int, (byte R, byte G, byte B)>> colors, byte factor = 255)
    {
        var data = new byte[DataBytes];
        int n = 0;
        foreach (var (led, (r, g, b)) in colors)
        {
            if (led is < 0 or > 255) continue;
            if (n == MaxEntries) throw new ArgumentException($"At most {MaxEntries} LEDs fit in one frame");
            int o = n * 4;
            data[o] = (byte)led;
            data[o + 1] = (byte)(r * factor >> 8);
            data[o + 2] = (byte)(g * factor >> 8);
            data[o + 3] = (byte)(b * factor >> 8);
            n++;
        }
        return data;
    }
}
