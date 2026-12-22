using Sonix.Keyboard;

namespace KeyboardStudio.Services.Layers;

/// <summary>A real key event from the hook. <see cref="Code"/> is the HID usage of the physical key.</summary>
public readonly record struct LayerKeyEvent(int Vk, int Scan, bool Extended, bool Down, int Code, uint Time);

/// <summary>Something to send to Windows instead of (or as well as) the real key.</summary>
public abstract record LayerOutput;
/// <summary>The real key event, sent again (so it lands after outputs made for it, in the right order).</summary>
public sealed record RawKey(int Vk, int Scan, bool Extended, bool Down) : LayerOutput;
/// <summary>Press or release what an action stands for (a key with modifiers, a mouse button, a media key…).</summary>
public sealed record ActionKey(KeyAction Action, bool Down) : LayerOutput;
/// <summary>Turns a flare (Live lighting feature) on or off.</summary>
public sealed record FlareKey(string Id) : LayerOutput;
/// <summary>An app action (see <see cref="AppActions"/>): pressed, then released.</summary>
public sealed record AppActionKey(string Spec, bool Down) : LayerOutput;

/// <summary>What to do with a hooked key: keep it from Windows or let it through, and what to send.</summary>
public readonly record struct LayerDecision(bool Swallow, IReadOnlyList<LayerOutput> Outputs);

/// <summary>
/// The software layers as a state machine with no Windows calls, so the tests can drive it.
/// <para>Layer key: held = <see cref="LayerSettings.HoldLayer"/> while held. Tapped alone = armed: then 1–5 stays on that
/// layer, 0 / Esc / the layer key again goes back to normal; anything else or two seconds disarm it. Shift + layer key
/// is the key itself (so Shift + Caps Lock still toggles caps).</para>
/// <para>Double tap a layer's hold key (or the layer key): the layer stays on; one tap of it goes back to normal.</para>
/// <para>Fn + 1…5 arrive as F13…F17: they switch to that layer, or back to normal if it's already on.</para>
/// <para>Tap/hold keys wait <see cref="LayerSettings.HoldMs"/>: released sooner = tap; held longer, or another key
/// pressed meanwhile = hold.</para>
/// A key's release always undoes what its press did, even if the layer changed in between, so nothing gets stuck.
/// </summary>
public sealed class LayerCore
{
    public const int ArmMs = 2000;
    /// <summary>Two taps of a layer's hold key this close together (ms, release to press) lock the layer on.</summary>
    public const int DoubleTapMs = 400;
    private const int FakeCtrlScan = 0x21D; // AltGr sends a fake Left Ctrl before Right Alt

    private abstract record Held;
    private sealed record Passed : Held;
    private sealed record Swallowed : Held;
    private sealed record Bound(SoftKey Key) : Held;
    private sealed record Pending(SoftKey Key, LayerKeyEvent Press) : Held;
    private sealed record HoldOn(SoftKey Key) : Held;
    private sealed record LayerKeyDown : Held
    {
        public bool Used { get; set; }
    }

    private readonly Dictionary<int, Held> _held = new();
    private readonly List<(int Code, int Layer)> _momentary = new();
    private (int Code, uint Due)? _pending;
    private uint? _armedUntil;
    /// <summary>When the layer key was tapped alone (hook time), for a double tap; null after a tap that unlocked.</summary>
    private uint? _armedAt;
    /// <summary>The last plain tap of a hold-only key (a key whose only job is holding a layer), for a double tap.</summary>
    private (int Code, uint Time)? _lastTap;
    private bool _shift;
    private bool _fakeCtrlSwallowed;
    private LayerSettings _cfg;

    public LayerCore(LayerSettings settings)
    {
        _cfg = settings;
    }

    public LayerSettings Settings
    {
        get => _cfg;
        set => _cfg = value;
    }

    /// <summary>The layer stayed on with the layer key + number or Fn + number (0 = normal).</summary>
    public int LockedLayer { get; private set; }

    /// <summary>The layer keys act on right now: a held layer, else the locked one.</summary>
    public int ActiveLayer => _momentary.Count > 0 ? _momentary[^1].Layer : LockedLayer;

    /// <summary>The layer key was tapped: the next 1–5 picks a layer.</summary>
    public bool Armed => _armedUntil is not null;

    /// <summary>When <see cref="OnTimer"/> should be called next (hook time, ms), or null.</summary>
    public uint? TimerDue => (_pending?.Due, _armedUntil) switch
    {
        (uint a, uint b) => Math.Min(a, b),
        (uint a, null) => a,
        (null, uint b) => b,
        _ => null,
    };

    public LayerDecision OnKey(LayerKeyEvent e)
    {
        var outs = new List<LayerOutput>();
        bool swallow = Handle(e, outs);
        if (outs.Count > 0 && !swallow)
        {
            // Outputs were made (e.g. a tap/hold key turned into a hold): send this key after them, in order.
            outs.Add(new RawKey(e.Vk, e.Scan, e.Extended, e.Down));
            swallow = true;
        }
        return new LayerDecision(swallow, outs);
    }

    /// <summary>Time passed: a waiting tap/hold key becomes a hold, an armed layer key gives up.</summary>
    public IReadOnlyList<LayerOutput> OnTimer(uint now)
    {
        var outs = new List<LayerOutput>();
        if (_pending is { } p && Due(now, p.Due)) ResolveHold(outs);
        if (_armedUntil is uint until && Due(now, until)) _armedUntil = null;
        return outs;
    }

    /// <summary>Lets go of everything held (layers turned off or paused). The locked layer stays.</summary>
    public IReadOnlyList<LayerOutput> ReleaseAll()
    {
        var outs = new List<LayerOutput>();
        foreach (var held in _held.Values)
        {
            if (held is Bound { Key.Tap: { } tap }) outs.Add(new ActionKey(tap, false));
            else if (held is HoldOn { Key.Hold: { } hold }) outs.Add(new ActionKey(hold, false));
        }
        _held.Clear();
        _momentary.Clear();
        _pending = null;
        _armedUntil = null;
        _armedAt = null;
        _lastTap = null;
        _fakeCtrlSwallowed = false;
        return outs;
    }

    public void SetLocked(int layer) => LockedLayer = Math.Clamp(layer, 0, LayerSettings.Count);

    /// <summary>The knob's job right now: the active layer's, else the normal layer's; null leaves the volume alone.</summary>
    public string? KnobJob
    {
        get
        {
            var layers = _cfg.Layers;
            int layer = ActiveLayer;
            string? job = layer > 0 && layer < layers.Count ? layers[layer].Knob : null;
            return job ?? (layers.Count > 0 ? layers[0].Knob : null);
        }
    }

    private static bool Due(uint now, uint due) => unchecked((int)(now - due)) >= 0;

    private bool Handle(LayerKeyEvent e, List<LayerOutput> outs)
    {
        int code = e.Code;
        if (code is 0xE1 or 0xE5) _shift = e.Down;

        // AltGr's fake Left Ctrl: kept away while Right Alt is the layer key, or a held layer would act as Ctrl+key.
        if (e.Vk == 0xA2 && e.Scan == FakeCtrlScan)
        {
            if (e.Down && _cfg.UsesLayerKey && _cfg.LayerKey == 0xE6 && !_shift) _fakeCtrlSwallowed = true;
            bool keep = _fakeCtrlSwallowed;
            if (!e.Down) _fakeCtrlSwallowed = false;
            return keep;
        }

        if (!e.Down)
        {
            if (!_held.Remove(code, out var h)) return false;
            return Release(code, h, e, outs);
        }

        if (_held.TryGetValue(code, out var repeat)) return Repeat(repeat, outs);

        // A new key went down while a tap/hold key waits: that key is being held.
        if (_pending is { } p && p.Code != code) ResolveHold(outs);

        if (_armedUntil is not null)
        {
            _armedUntil = null;
            // The layer key tapped twice quickly: its layer stays on (slower, it goes back to normal as before).
            bool doubleTap = code == _cfg.LayerKey && _armedAt is uint at && unchecked((int)(e.Time - at)) <= DoubleTapMs;
            _armedAt = null;
            int? pick = doubleTap ? _cfg.HoldLayer
                : code == _cfg.LayerKey || code is 0x27 or 0x62 or 0x29 ? 0 // layer key again, 0, Num 0, Esc
                : code is >= 0x1E and <= 0x22 ? code - 0x1D                       // 1..5
                : code is >= 0x59 and <= 0x5D ? code - 0x58                       // Num 1..5
                : null;
            if (pick is int layer)
            {
                LockedLayer = layer;
                _held[code] = new Swallowed();
                return true;
            }
        }

        if (_cfg.UsesLayerKey && code == _cfg.LayerKey && !_shift)
        {
            _held[code] = new LayerKeyDown();
            _momentary.Add((code, _cfg.HoldLayer));
            return true;
        }

        if (_cfg.UsesFn && code is >= 0x68 and < 0x68 + LayerSettings.Count) // F13..F17 from Fn + 1..5
        {
            int layer = code - 0x67;
            LockedLayer = LockedLayer == layer ? 0 : layer;
            _held[code] = new Swallowed();
            return true;
        }

        foreach (var lk in _held.Values.OfType<LayerKeyDown>()) lk.Used = true;

        var key = Lookup(ActiveLayer, code);
        if (key is null || key.HasNoJob)
        {
            _held[code] = new Passed();
            return false;
        }
        if (key.IsTapHold)
        {
            _held[code] = new Pending(key, e);
            _pending = (code, unchecked(e.Time + (uint)_cfg.HoldMs));
            return true;
        }
        _held[code] = new Bound(key);
        Press(key, outs);
        return true;
    }

    private bool Repeat(Held h, List<LayerOutput> outs)
    {
        switch (h)
        {
            case Passed:
                return false;
            case Bound { Key.Tap: { } tap } when tap.Kind is KeyActionKind.Key or KeyActionKind.Media
                                                 || tap is { Kind: KeyActionKind.Mouse, Mouse: MouseFunction.WheelUp or MouseFunction.WheelDown }:
                outs.Add(new ActionKey(tap, true)); // keep repeating like the real key would
                return true;
            case HoldOn { Key.Hold: { Kind: KeyActionKind.Key } hold }:
                outs.Add(new ActionKey(hold, true));
                return true;
            default:
                return true;
        }
    }

    private bool Release(int code, Held h, LayerKeyEvent e, List<LayerOutput> outs)
    {
        switch (h)
        {
            case Passed:
                return false;
            case Bound { Key.Tap: { } tap }:
                outs.Add(new ActionKey(tap, false));
                return true;
            case Bound { Key.TapAction: { } action }:
                outs.Add(new AppActionKey(action, false));
                return true;
            case Pending(var key, var press):
                // Let go before it counted as held: a tap.
                _pending = null;
                if (key.TapLayer is int layer) LockedLayer = LockedLayer == layer ? 0 : layer;
                else if (key.TapFlare is { } flare) outs.Add(new FlareKey(flare));
                else if (key.TapAction is { } action)
                {
                    outs.Add(new AppActionKey(action, true));
                    outs.Add(new AppActionKey(action, false));
                }
                else if (key.Tap is { } tap)
                {
                    outs.Add(new ActionKey(tap, true));
                    outs.Add(new ActionKey(tap, false));
                }
                else if (key.HoldLayer is int own && LockedLayer == own)
                {
                    // Its layer is locked on: one tap goes back to normal (and types nothing).
                    LockedLayer = 0;
                    _lastTap = null;
                }
                else
                {
                    // A tap types the key itself. The second of two quick taps types it again (so a key that toggles,
                    // like Win's Start menu or Caps Lock, ends as it was) and locks the layer on.
                    bool second = key.HoldLayer is not null && _lastTap is (int c, uint t) && c == code && unchecked((int)(press.Time - t)) <= DoubleTapMs;
                    outs.Add(new RawKey(press.Vk, press.Scan, press.Extended, true));
                    outs.Add(new RawKey(e.Vk, e.Scan, e.Extended, false));
                    if (second)
                    {
                        LockedLayer = key.HoldLayer!.Value;
                        _lastTap = null;
                    }
                    else _lastTap = key.HoldLayer is not null ? (code, e.Time) : null;
                }
                return true;
            case HoldOn(var key):
                if (key.Hold is { } hold) outs.Add(new ActionKey(hold, false));
                _momentary.RemoveAll(m => m.Code == code);
                return true;
            case LayerKeyDown lk:
                _momentary.RemoveAll(m => m.Code == code);
                if (!lk.Used)
                {
                    _armedUntil = unchecked(e.Time + ArmMs);
                    // One tap while a layer is locked: back to normal (still armed, so tap + number picks another).
                    if (LockedLayer != 0)
                    {
                        LockedLayer = 0;
                        _armedAt = null;
                    }
                    else _armedAt = e.Time;
                }
                return true;
            default:
                return true;
        }
    }

    private void Press(SoftKey key, List<LayerOutput> outs)
    {
        if (key.TapLayer is int layer) LockedLayer = LockedLayer == layer ? 0 : layer;
        else if (key.TapFlare is { } flare) outs.Add(new FlareKey(flare));
        else if (key.TapAction is { } action) outs.Add(new AppActionKey(action, true));
        else if (key.Tap is { } tap) outs.Add(new ActionKey(tap, true));
    }

    private void ResolveHold(List<LayerOutput> outs)
    {
        if (_pending is not { } p) return;
        _pending = null;
        if (!_held.TryGetValue(p.Code, out var h) || h is not Pending(var key, _)) return;
        _held[p.Code] = new HoldOn(key);
        if (key.Hold is { } hold) outs.Add(new ActionKey(hold, true));
        else if (key.HoldLayer is int layer) _momentary.Add((p.Code, layer));
    }

    /// <summary>The key's binding on <paramref name="layer"/>, else on the normal layer (so tap/hold keys work everywhere).</summary>
    private SoftKey? Lookup(int layer, int code)
    {
        var layers = _cfg.Layers;
        if (layer > 0 && layer < layers.Count && layers[layer].Keys.TryGetValue(code, out var k)) return k;
        return layers.Count > 0 && layers[0].Keys.TryGetValue(code, out var n) ? n : null;
    }
}
