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
/// <para>Double tap a layer's hold key: the layer stays on; one tap of it goes back to normal.</para>
/// <para>Menu and Win open something when tapped, so as hold keys their tap waits until no second one can follow.</para>
/// <para>Fn + 1…5 arrive as F13…F17: they switch to that layer, or back to normal if it's already on.</para>
/// <para>Tap/hold keys wait <see cref="LayerSettings.HoldMs"/>: released sooner = tap; held longer, or another key
/// pressed meanwhile = hold. For keys you type with (<see cref="LayerSettings.IsTyped"/>) fast typing overlaps, so the keys
/// pressed meanwhile wait: the tap/hold key let go first = it was typed, then they follow; one of them let go first = hold.</para>
/// A key's release always undoes what its press did, even if the layer changed in between, so nothing gets stuck.
/// </summary>
public sealed class LayerCore
{
    /// <summary>Two taps of a layer's hold key this close together (ms, release to press) lock the layer on.</summary>
    public const int DoubleTapMs = 400;
    private const int FakeCtrlScan = 0x21D; // AltGr sends a fake Left Ctrl before Right Alt

    private abstract record Held;
    private sealed record Passed : Held;
    private sealed record Swallowed : Held;
    private sealed record Bound(SoftKey Key) : Held;
    private sealed record Pending(SoftKey Key, LayerKeyEvent Press) : Held;
    private sealed record HoldOn(SoftKey Key) : Held;

    private readonly Dictionary<int, Held> _held = new();
    private readonly List<(int Code, int Layer)> _momentary = new();
    private (int Code, uint Due)? _pending;
    /// <summary>Events that wait until the pending key is known to be tapped or held, in order (kept from Windows so far).</summary>
    private readonly List<LayerKeyEvent> _queue = new();
    /// <summary>The last plain tap of a hold-only key (a key whose only job is holding a layer), for a double tap.</summary>
    private (int Code, uint Time)? _lastTap;
    /// <summary>A tap of Menu or Win kept back until <c>Due</c>: with a second tap it locks the layer and opens nothing.</summary>
    private (RawKey Down, RawKey Up, uint Due)? _heldBackTap;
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

    /// <summary>The layer stayed on by a double tap or Fn + number (0 = normal).</summary>
    public int LockedLayer { get; private set; }

    /// <summary>The layer keys act on right now: a held layer, else the locked one.</summary>
    public int ActiveLayer => _momentary.Count > 0 ? _momentary[^1].Layer : LockedLayer;

    /// <summary>When <see cref="OnTimer"/> should be called next (hook time, ms), or null.</summary>
    public uint? TimerDue => _pending is { } p
        ? _heldBackTap is { } t && unchecked((int)(t.Due - p.Due)) < 0 ? t.Due : p.Due
        : _heldBackTap?.Due;

    public LayerDecision OnKey(LayerKeyEvent e)
    {
        var outs = new List<LayerOutput>();
        bool swallow = Process(e, outs);
        if (outs.Count > 0 && !swallow)
        {
            // Outputs were made (e.g. a tap/hold key turned into a hold): send this key after them, in order.
            outs.Add(new RawKey(e.Vk, e.Scan, e.Extended, e.Down));
            swallow = true;
        }
        return new LayerDecision(swallow, outs);
    }

    /// <summary>Time passed: a waiting tap/hold key becomes a hold.</summary>
    public IReadOnlyList<LayerOutput> OnTimer(uint now)
    {
        var outs = new List<LayerOutput>();
        if (_heldBackTap is { } tap && Due(now, tap.Due)) SendHeldBackTap(outs);
        while (_pending is { } p && Due(now, p.Due))
        {
            ResolveHold(outs);
            Flush(outs); // may leave the next tap/hold key waiting
        }
        return outs;
    }

    /// <summary>
    /// Lets go of everything held (layers turned off or paused, or the PC locked or slept: Windows then never reports the
    /// keys' releases, and the next press would look like a repeat). The locked layer stays.
    /// </summary>
    public IReadOnlyList<LayerOutput> ReleaseAll()
    {
        var outs = new List<LayerOutput>();
        foreach (var held in _held.Values)
        {
            if (held is Bound { Key.Tap: { } tap }) outs.Add(new ActionKey(tap, false));
            else if (held is Bound { Key.TapAction: { } action }) outs.Add(new AppActionKey(action, false)); // push-to-talk
            else if (held is HoldOn { Key.Hold: { } hold }) outs.Add(new ActionKey(hold, false));
        }
        // Keys still waiting go through as they are, so no release is lost and nothing stays stuck.
        outs.AddRange(_queue.Select(Raw));
        _queue.Clear();
        _held.Clear();
        _momentary.Clear();
        _pending = null;
        _lastTap = null;
        _heldBackTap = null; // Windows saw neither its press nor its release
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

    private static RawKey Raw(LayerKeyEvent e) => new(e.Vk, e.Scan, e.Extended, e.Down);

    private static bool Due(uint now, uint due) => unchecked((int)(now - due)) >= 0;

    /// <summary>One event, or its place in the queue while a typed tap/hold key waits. True: keep it from Windows.</summary>
    private bool Process(LayerKeyEvent e, List<LayerOutput> outs)
    {
        if (_pending is { } p && p.Code != e.Code && LayerSettings.IsTyped(p.Code))
        {
            int seen = _queue.FindLastIndex(q => q.Code == e.Code);
            if (e.Down && seen < 0 && _held.ContainsKey(e.Code)) return Handle(e, outs); // an older key repeating
            if (e.Down && seen >= 0 && _queue[seen].Down) return true;                    // a waiting key repeating
            _queue.Add(e);
            if (!e.Down && seen >= 0 && _queue[seen].Down)
            {
                // Pressed and let go while the tap/hold key stayed down: that one is being held.
                ResolveHold(outs);
                Flush(outs);
            }
            return true;
        }
        bool swallow = Handle(e, outs);
        if (_pending is null && _queue.Count > 0) Flush(outs);
        return swallow;
    }

    /// <summary>Handles the waiting events in order (a tap/hold key among them makes the rest wait again).</summary>
    private void Flush(List<LayerOutput> outs)
    {
        var waiting = _queue.ToList();
        _queue.Clear();
        foreach (var e in waiting)
            if (!Process(e, outs)) outs.Add(Raw(e));
    }

    private bool Handle(LayerKeyEvent e, List<LayerOutput> outs)
    {
        int code = e.Code;
        // AltGr's fake Left Ctrl: kept away while Right Alt is a hold key, or a held layer would act as Ctrl+key.
        if (e.Vk == 0xA2 && e.Scan == FakeCtrlScan)
        {
            if (e.Down && Lookup(ActiveLayer, 0xE6) is { IsTapHold: true }) _fakeCtrlSwallowed = true;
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

        // The same key again in time: a double tap (or a tap and a hold), so the first tap opens nothing. Otherwise it goes out before this key.
        if (_heldBackTap is { } tapped)
        {
            if (_lastTap?.Code == code && !Due(e.Time, tapped.Due)) _heldBackTap = null;
            else SendHeldBackTap(outs);
        }
        // Two taps with another key in between (typing "nan") are no double tap.
        if (_lastTap is { } last && last.Code != code) _lastTap = null;

        // A new key went down while a tap/hold key waits: that key is being held.
        if (_pending is { } p && p.Code != code) ResolveHold(outs);

        if (_cfg.UsesFn && code is >= 0x68 and < 0x68 + LayerSettings.Count) // F13..F17 from Fn + 1..5
        {
            int layer = code - 0x67;
            LockedLayer = LockedLayer == layer ? 0 : layer;
            _held[code] = new Swallowed();
            return true;
        }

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
                    bool second = key.HoldLayer is not null && _lastTap is (int c, uint t) && c == code && unchecked((int)(press.Time - t)) < DoubleTapMs;
                    var down = new RawKey(press.Vk, press.Scan, press.Extended, true);
                    var up = new RawKey(e.Vk, e.Scan, e.Extended, false);
                    // Menu and Win would open their menu on the first tap already. Together with another held key (Shift + Menu) it goes out at once.
                    bool opensMenu = key.HoldLayer is not null && code is 0x65 or 0xE3 or 0xE7;
                    if (opensMenu && !second && _held.Count == 0) _heldBackTap = (down, up, unchecked(e.Time + DoubleTapMs));
                    else if (!opensMenu || !second)
                    {
                        outs.Add(down);
                        outs.Add(up);
                    }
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
            default:
                return true;
        }
    }

    private void SendHeldBackTap(List<LayerOutput> outs)
    {
        if (_heldBackTap is not { } t) return;
        _heldBackTap = null;
        _lastTap = null;
        outs.Add(t.Down);
        outs.Add(t.Up);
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
