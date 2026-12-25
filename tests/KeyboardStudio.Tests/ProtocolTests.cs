using Sonix.Keyboard;
using Sonix.Keyboard.Lcd;

namespace KeyboardStudio.Tests;

/// <summary>
/// The bytes that go to the keyboard, checked against the protocol tables in docs/PROTOCOL.md (which come from the stock
/// driver). A change that alters any of them fails here before it can reach a keyboard.
/// </summary>
internal static class ProtocolTests
{
    public static IEnumerable<(string Name, Action Run)> All() =>
    [
        ("key entries match the protocol table", KeyEntries),
        ("a key layer is 576 bytes with AA 55 at 574", KeyLayer),
        ("lighting packet layout", LightingPacket),
        ("options packet layout", OptionsPacket),
        ("macro image: directory, events, pages", MacroImage),
        ("macro image: empty macro, delay limits, page rounding", MacroEdges),
        ("macro image: refuses more than fits", MacroBudget),
        ("live frame data: [LED R G B] scaled by the factor", RealtimeData),
        ("screen blob: header, RGB565 little-endian, FF padding", LcdBlob),
        ("set lighting: packet sequence", SetLightingSequence),
        ("set options: packet sequence", SetOptionsSequence),
        ("set key layers: packet sequence (normal 11, Fn 27)", SetKeyMapSequence),
        ("set macros: packet sequence (no begin)", SetMacrosSequence),
        ("set per-key colors: mode 80, then 9 table packets", SetCustomColorsSequence),
        ("live frame: header, 8 packets, commit resent once on FF", RealtimeSequence),
        ("live frame: unanswered header skips the frame", RealtimeStallHeader),
        ("live frame: unanswered data packet sends no commit", RealtimeStallData),
        ("live frame: refused on keyboards it wasn't verified on", RealtimeOnlyVerified),
    ];

    private static void Entry(KeyAction a, string hex, string what) => Check.Bytes(Hex.Bytes(hex), a.ToEntry(), what);

    private static void KeyEntries()
    {
        Entry(KeyAction.Default, "00 00 00 00", "default");
        Entry(new KeyAction { Kind = KeyActionKind.Disabled }, "05 03 00 00", "disabled");
        Entry(new KeyAction { Kind = KeyActionKind.Key, Modifiers = KeyModifiers.Ctrl, Code = 0x06 }, "02 01 06 00", "Ctrl+C");
        Entry(new KeyAction { Kind = KeyActionKind.Key, Modifiers = KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Win, Code = 0x04 }, "02 0D 04 00", "Ctrl+Alt+Win+A");
        Entry(new KeyAction { Kind = KeyActionKind.Key, Code = 0xE1 }, "02 02 00 00", "bare Left Shift as its modifier bit");
        Entry(new KeyAction { Kind = KeyActionKind.Mouse, Mouse = MouseFunction.LeftClick }, "01 01 01 00", "left click");
        Entry(new KeyAction { Kind = KeyActionKind.Mouse, Mouse = MouseFunction.RightClick }, "01 01 02 00", "right click");
        Entry(new KeyAction { Kind = KeyActionKind.Mouse, Mouse = MouseFunction.MiddleClick }, "01 01 04 00", "middle click");
        Entry(new KeyAction { Kind = KeyActionKind.Mouse, Mouse = MouseFunction.DoubleClick }, "01 01 03 00", "double click");
        Entry(new KeyAction { Kind = KeyActionKind.Mouse, Mouse = MouseFunction.Button4 }, "01 01 10 00", "button 4");
        Entry(new KeyAction { Kind = KeyActionKind.Mouse, Mouse = MouseFunction.Button5 }, "01 01 08 00", "button 5");
        Entry(new KeyAction { Kind = KeyActionKind.Mouse, Mouse = MouseFunction.WheelUp }, "01 03 01 00", "wheel up");
        Entry(new KeyAction { Kind = KeyActionKind.Mouse, Mouse = MouseFunction.WheelDown }, "01 03 FF 00", "wheel down");
        Entry(new KeyAction { Kind = KeyActionKind.Media, Usage = 0xE9 }, "03 E9 00 00", "volume up");
        Entry(new KeyAction { Kind = KeyActionKind.Media, Usage = 0x0192 }, "03 92 01 00", "calculator (16-bit usage, low byte first)");
        Entry(new KeyAction { Kind = KeyActionKind.Macro, MacroIndex = 2, MacroMode = MacroPlayMode.Repeat, MacroCount = 5 }, "06 02 01 05", "macro 2 five times");
        Entry(new KeyAction { Kind = KeyActionKind.Macro, MacroIndex = 2, MacroMode = MacroPlayMode.Toggle, MacroCount = 5 }, "06 02 02 00", "macro 2 until pressed again (no count)");
        Entry(new KeyAction { Kind = KeyActionKind.MultiKey, Keys = [0x04, 0x05, 0x06] }, "07 04 05 06", "three keys together");
    }

    private static void KeyLayer()
    {
        var t = KeyMap.EncodeLayer(new Dictionary<int, KeyAction>
        {
            [0] = new() { Kind = KeyActionKind.Disabled },   // index 0 isn't a key: ignored
            [1] = new() { Kind = KeyActionKind.Disabled },
            [142] = new() { Kind = KeyActionKind.Key, Code = 0x04 },
            [143] = new() { Kind = KeyActionKind.Disabled }, // would overwrite the terminator: ignored
        });
        Check.Eq(576, t.Length, "length");
        Check.Bytes(Hex.Bytes("00 00 00 00 05 03 00 00"), t.AsSpan(0, 8), "entries 0 and 1");
        Check.Bytes(Hex.Bytes("02 00 04 00 00 00 AA 55"), t.AsSpan(568, 8), "entry 142 and the terminator");
        Check.Eq(2 + 2 + 2, t.Count(b => b != 0), "nothing else set (05 03, 02 04, AA 55)");
    }

    private static void LightingPacket()
    {
        var p = new LightSettings { Mode = 7, R = 1, G = 2, B = 3, Rainbow = true, Brightness = 4, Speed = 2, Direction = 1 }.ToPacket();
        Check.Bytes(Hex.Bytes("07 01 02 03 00 00 00 00 01 04 02 01 00 00 AA 55", 64), p, "MODE R G B 0 0 0 0 RAINBOW BRIGHT SPEED DIR 0 0 AA 55");
        Check.Bytes(Hex.Bytes("00 00 00 00 00 00 00 00 00 00 00 00 00 00 AA 55", 64), new LightSettings { Mode = 0 }.ToPacket(), "mode 0 (off) carries nothing else");
        var clamped = new LightSettings { Mode = 1, Brightness = 9, Speed = -1 }.ToPacket();
        Check.Eq((byte)5, clamped[9], "brightness clamped to 5");
        Check.Eq((byte)0, clamped[10], "speed clamped to 0");
    }

    private static void OptionsPacket()
    {
        var p = new KeyboardOptions { DisableAltTab = true, DisableWinKey = true, SleepTime = 3, KeyResponse = 1 }.ToPacket();
        var expected = Hex.Bytes("00 01 01 00 01 00 03 00 01", 64);
        expected[62] = 0xAA;
        expected[63] = 0x55;
        Check.Bytes(expected, p, "00 01 ALTTAB ALTF4 WIN FNSWAP SLEEP 00 RESPONSE … AA 55");
    }

    private static Macro TapA(int delay = 10) => new() { Steps = [new(MacroAction.KeyDown, 0x04, delay), new(MacroAction.KeyUp, 0x04, delay)] };

    private static void MacroImage()
    {
        var data = MacroCodec.Encode([TapA()], out int pages);
        // Record ends at 400 + 8 + 2 steps × 8 = 424: 6 whole packets + a partial one → 6 + 2 = 8 pages.
        Check.Eq(8, pages, "pages");
        Check.Eq(pages * 64, data.Length, "size");
        Check.Bytes(Hex.Bytes("90 01 00 00"), data.AsSpan(0, 4), "directory: offset 400 = 0x190");
        Check.Bytes(Hex.Bytes("00 00 00 00"), data.AsSpan(4, 4), "unused directory slot");
        Check.Bytes(Hex.Bytes("04 00 00 00 00 00 00 00"), data.AsSpan(400, 8), "record header: 4 events");
        Check.Bytes(Hex.Bytes("00 00 04 B0 0A 00 00 50 00 00 04 30 0A 00 00 50"), data.AsSpan(408, 16), "key down, 10 ms, key up, 10 ms");
        Check.Bytes(Hex.Bytes("AA 55"), data.AsSpan(data.Length - 2), "terminator");
    }

    private static void MacroEdges()
    {
        var data = MacroCodec.Encode([TapA(), new Macro()], out _);
        Check.Bytes(Hex.Bytes("FF FF FF FF"), data.AsSpan(4, 4), "empty macro in the directory");

        var limits = MacroCodec.Encode([new Macro { Steps = [new(MacroAction.MouseDown, 1, 3), new(MacroAction.MouseUp, 1, 70000)] }], out _);
        Check.Bytes(Hex.Bytes("00 00 01 90 0A 00 00 50 00 00 01 10 FF FF 00 50"), limits.AsSpan(408, 16), "mouse events; delay 3 → 10 ms, 70000 → 65535");

        // 5 steps end the record at 400 + 8 + 40 = 448, a multiple of 64: one extra page, not two.
        var five = new Macro { Steps = Enumerable.Range(0, 5).Select(_ => new MacroStep(MacroAction.KeyDown, 0x04)).ToList() };
        MacroCodec.Encode([five], out int pages);
        Check.Eq(448 / 64 + 1, pages, "pages when the size is a multiple of 64");
    }

    private static void MacroBudget()
    {
        var big = new Macro { Steps = Enumerable.Range(0, MacroCodec.BudgetBytes / 8).Select(_ => new MacroStep(MacroAction.KeyDown, 0x04)).ToList() };
        Check.Throws<InvalidOperationException>(() => MacroCodec.Encode([big], out _), "more steps than the keyboard holds");
        Check.Throws<InvalidOperationException>(() => MacroCodec.Encode(Enumerable.Range(0, 101).Select(_ => new Macro()).ToList(), out _), "101 macros");
    }

    private static void RealtimeData()
    {
        var data = RealtimeFrame.Encode([new(5, ((byte)255, (byte)128, (byte)0)), new(2, ((byte)10, (byte)20, (byte)30)), new(300, ((byte)1, (byte)1, (byte)1))], factor: 128);
        Check.Eq(512, data.Length, "length");
        Check.Bytes(Hex.Bytes("05 7F 40 00 02 05 0A 0F", 512), data, "value × 128 / 256, LED 300 skipped, zero-filled");
        Check.Bytes(Hex.Bytes("04 20 00 00 00 00 00 00 08", 64), RealtimeFrame.Header(), "header");
        Check.Bytes(Hex.Bytes("04 02", 64), RealtimeFrame.Commit(), "commit");
        Check.Throws<ArgumentException>(() => RealtimeFrame.Encode(Enumerable.Range(0, 129).Select(i => new KeyValuePair<int, (byte, byte, byte)>(i, (1, 1, 1)))), "129 LEDs");
    }

    private static void LcdBlob()
    {
        using var anim = new LcdAnimation(new LcdGeometry());
        var red = new System.Drawing.Bitmap(240, 135);
        using (var g = System.Drawing.Graphics.FromImage(red)) g.Clear(System.Drawing.Color.FromArgb(255, 0, 0));
        anim.Frames.Add(new LcdFrame(red, 100));
        var blue = new System.Drawing.Bitmap(240, 135);
        using (var g = System.Drawing.Graphics.FromImage(blue)) g.Clear(System.Drawing.Color.FromArgb(0, 0, 255));
        anim.Frames.Add(new LcdFrame(blue, 1000));
        var blob = anim.Encode();

        int frameBytes = 240 * 135 * 2;
        Check.Eq(anim.PageCount * 4096, blob.Length, "whole 4 KiB pages");
        Check.Eq((256 + 2 * frameBytes + 4095) / 4096, anim.PageCount, "page count");
        Check.Bytes(Hex.Bytes("02 32 FF FF"), blob.AsSpan(0, 4), "2 frames; 100 ms = 50 × 2 ms; 1000 ms capped at 255; rest of header FF");
        Check.Bytes(Hex.Bytes("00 F8 00 F8"), blob.AsSpan(256, 4), "red in RGB565 little-endian");
        Check.Bytes(Hex.Bytes("1F 00 1F 00"), blob.AsSpan(256 + frameBytes, 4), "blue in RGB565 little-endian");
        Check.True(blob.AsSpan(256 + 2 * frameBytes).ToArray().All(b => b == 0xFF), "padding is FF");
    }

    // ------------------------------------------------------------ whole commands through a fake keyboard

    private static (SonixKeyboard Kb, FakeHid Hid) Fake(KeyboardModel? model = null)
    {
        var hid = new FakeHid();
        return (new SonixKeyboard(model ?? KeyboardModel.F108Pro, ConnectionKind.Usb, hid, null) { CommandDelayMs = 0 }, hid);
    }

    private static void Sequence(FakeHid hid, string[] expected, string what) =>
        Check.Eq(string.Join(" | ", expected), string.Join(" | ", hid.Sequence()), what);

    private static void SetLightingSequence()
    {
        var (kb, hid) = Fake();
        var light = new LightSettings { Mode = 1, R = 0x10, G = 0x20, B = 0x30 };
        kb.SetLighting(light);
        Sequence(hid,
        [
            "set 04 18", "get",                              // begin
            "set 04 13 00 00 00 00 00 00 01", "get",         // lighting, 1 data packet
            "set " + Hex.Of(light.ToPacket()),               // data, no read-back
            "set 04 02", "get",                              // commit
            "set 04 F0",                                     // apply, no read-back
        ], "begin, 13, data, commit, apply");
    }

    private static void SetOptionsSequence()
    {
        var (kb, hid) = Fake();
        var o = new KeyboardOptions { FnSwitch = true };
        kb.SetOptions(o);
        Sequence(hid, ["set 04 18", "get", "set 04 17 01 00 00 00 00 00 01", "get", "set " + Hex.Of(o.ToPacket()), "set 04 02", "get"], "begin, 17 01, data, commit");
    }

    private static void SetKeyMapSequence()
    {
        foreach (var (layer, op) in new[] { (KeyMapLayer.Top, "11"), (KeyMapLayer.Fn, "27") })
        {
            var (kb, hid) = Fake();
            var map = new Dictionary<int, KeyAction> { [20] = new() { Kind = KeyActionKind.Disabled } };
            kb.SetKeyMap(layer, map);
            var seq = hid.Sequence();
            Check.Eq(string.Join(" | ", new[] { "set 04 18", "get", $"set 04 {op} 00 00 00 00 00 00 09", "get" }), string.Join(" | ", seq.Take(4)), $"{layer}: begin and op {op} with 9 packets");
            Check.Eq(string.Join(" | ", new[] { "set 04 02", "get", "set 04 F0", "get" }), string.Join(" | ", seq.Skip(13)), $"{layer}: commit, apply (read back)");
            var data = hid.Sent().Skip(2).Take(9).SelectMany(p => p).ToArray();
            Check.Bytes(KeyMap.EncodeLayer(map), data, $"{layer}: the 9 data packets are the layer table");
        }
    }

    private static void SetMacrosSequence()
    {
        var (kb, hid) = Fake();
        var macros = new List<Macro> { TapA() };
        var image = MacroCodec.Encode(macros, out int pages);
        kb.SetMacros(macros);
        var seq = hid.Sequence();
        Check.Eq($"set 04 19 | get | set 04 15 00 00 00 00 00 00 {pages:X2} | get", string.Join(" | ", seq.Take(4)), "19, then 15 with the page count, no 04 18");
        Check.Eq("set 04 02 | get", string.Join(" | ", seq.Skip(4 + pages)), "commit");
        Check.Eq($"1 macros, {pages} packets; 19: 01, 15: 01, 02: FF", kb.LastMacroReplies, "the keyboard's replies are kept for the log");
        Check.Bytes(image, hid.Sent().Skip(2).Take(pages).SelectMany(p => p).ToArray(), "data packets are the macro image");
    }

    private static void SetCustomColorsSequence()
    {
        var (kb, hid) = Fake();
        kb.SetCustomColors(new Dictionary<int, (byte, byte, byte)> { [5] = (1, 2, 3) }, brightness: 3);
        var seq = hid.Sequence();
        var mode = Hex.Bytes("80 00 00 00 00 00 00 00 00 03 00 00 00 00 AA 55", 64);
        Check.Eq(string.Join(" | ", new[] { "set 04 18", "get", "set 04 13 00 00 00 00 00 00 01", "get", "set " + Hex.Of(mode), "set 04 02", "get", "set 04 F0" }),
            string.Join(" | ", seq.Take(8)), "per-key mode 80 with brightness 3");
        Check.Eq(string.Join(" | ", new[] { "set 04 18", "get", "set 04 23 00 00 00 00 00 00 09", "get" }), string.Join(" | ", seq.Skip(8).Take(4)), "then op 23 with 9 packets");
        var table = hid.Sent().Skip(7).Take(9).SelectMany(p => p).ToArray(); // after 5 packets of the mode change and 04 18, 04 23
        Check.Bytes(Hex.Bytes("05 01 02 03"), table.AsSpan(20, 4), "[idx R G B] at idx × 4");
        Check.Bytes(Hex.Bytes("AA 55"), table.AsSpan(574, 2), "table terminator");
        Check.Eq("set 04 02 | get | set 04 F0", string.Join(" | ", seq.Skip(21)), "commit, apply");
    }

    private static void RealtimeSequence()
    {
        var (kb, hid) = Fake();
        var data = RealtimeFrame.Encode([new(7, ((byte)200, (byte)100, (byte)50))]);
        Check.True(kb.SendRealtimeFrame(data), "frame accepted");
        var seq = hid.Sequence();
        Check.Eq("set 04 20 00 00 00 00 00 00 08 | get", string.Join(" | ", seq.Take(2)), "header read back");
        Check.Eq(8, seq.Skip(2).TakeWhile(s => s.StartsWith("set") && s != "set 04 02").Count(), "8 data packets without read-back");
        Check.Bytes(data, hid.Sent().Skip(1).Take(8).SelectMany(p => p).ToArray(), "data packets are the frame");
        // The F108 Pro answers the commit with status FF; the stock transport sends it once more, then stops.
        Check.Eq("set 04 02 | get | set 04 02 | get", string.Join(" | ", seq.Skip(10)), "commit, resent once on FF");
    }

    private static void RealtimeStallHeader()
    {
        var (kb, hid) = Fake();
        hid.StallGetCall = 1;
        Check.True(!kb.SendRealtimeFrame(new byte[512]), "frame reported as not taken");
        Check.Eq("set 04 20 00 00 00 00 00 00 08", string.Join(" | ", hid.Sequence()), "nothing after the unanswered header");
        Check.True(kb.LastStreamTiming.Stalled?.StartsWith("header (reply)") == true, $"log names the header reply ({kb.LastStreamTiming.Stalled})");
        hid.Log.Clear();
        Check.True(kb.SendRealtimeFrame(new byte[512]), "the next frame starts over and goes through");
    }

    private static void RealtimeStallData()
    {
        var (kb, hid) = Fake();
        hid.StallSetCall = 4; // header is set call 1, data packets are 2..9: the 3rd data packet goes unanswered
        Check.True(!kb.SendRealtimeFrame(new byte[512]), "frame reported as not taken");
        var seq = hid.Sequence();
        Check.Eq(4, seq.Count, "header, its reply, 2 data packets; then nothing");
        Check.True(!seq.Contains("set 04 02"), "no commit for an incomplete frame");
        Check.True(kb.LastStreamTiming.Stalled?.StartsWith("data packet 3") == true, $"log names data packet 3 ({kb.LastStreamTiming.Stalled})");
    }

    private static void RealtimeOnlyVerified()
    {
        var (kb, hid) = Fake(KeyboardModel.Ak980);
        Check.Throws<NotSupportedException>(() => kb.SendRealtimeFrame(new byte[512]), "AK980");
        Check.Eq(0, hid.Log.Count, "nothing sent");
    }
}
