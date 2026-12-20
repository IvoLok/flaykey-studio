using Sonix.Keyboard;

namespace KeyboardStudio.Services.Layers;

/// <summary>
/// Plays the keyboard's macros from a layer key in the app (the keyboard can only play them from its own keys): the
/// recorded steps go out through SendInput with their pauses, on a thread of their own so typing never waits.
/// Modes follow the keyboard's: once, a number of times, while held, or until the key is pressed again.
/// </summary>
internal static class MacroPlayer
{
    /// <summary>The macros of the connected keyboard, refreshed by <see cref="SoftLayers"/> on the UI thread.</summary>
    public static volatile IReadOnlyList<Macro> Macros = [];

    private static readonly object Gate = new();
    private static readonly Dictionary<int, CancellationTokenSource> Playing = new();

    /// <summary>A macro key went down (<paramref name="down"/>) or up: start, stop or leave it, depending on its mode.</summary>
    public static void OnKey(KeyAction a, bool down)
    {
        int slot = a.MacroIndex;
        lock (Gate)
        {
            bool playing = Playing.ContainsKey(slot);
            switch (a.MacroMode)
            {
                case MacroPlayMode.Hold:
                    if (down && !playing) Start(slot, int.MaxValue);
                    else if (!down) Stop(slot);
                    break;
                case MacroPlayMode.Toggle:
                    if (!down) break;
                    if (playing) Stop(slot);
                    else Start(slot, int.MaxValue);
                    break;
                case MacroPlayMode.Repeat:
                    if (down && !playing) Start(slot, Math.Clamp(a.MacroCount, 1, 255));
                    break;
                default: // Once, Click
                    if (down && !playing) Start(slot, 1);
                    break;
            }
        }
    }

    public static void StopAll()
    {
        lock (Gate)
            foreach (var slot in Playing.Keys.ToList()) Stop(slot);
    }

    private static void Start(int slot, int times)
    {
        var macros = Macros;
        if (slot < 0 || slot >= macros.Count || macros[slot].Steps.Count == 0) return;
        var steps = macros[slot].Steps.ToList();
        var cts = new CancellationTokenSource();
        Playing[slot] = cts;
        var thread = new Thread(() => Run(slot, steps, times, cts)) { IsBackground = true, Name = "Layer macro", Priority = ThreadPriority.AboveNormal };
        thread.Start();
    }

    private static void Stop(int slot)
    {
        if (Playing.Remove(slot, out var cts)) cts.Cancel();
    }

    private static void Run(int slot, List<MacroStep> steps, int times, CancellationTokenSource cts)
    {
        // What this run holds down, so stopping halfway never leaves a key or button stuck.
        var downKeys = new List<byte>();
        var downButtons = new List<byte>();
        try
        {
            for (int n = 0; n < times && !cts.IsCancellationRequested; n++)
            {
                foreach (var step in steps)
                {
                    if (cts.IsCancellationRequested) break;
                    switch (step.Action)
                    {
                        case MacroAction.KeyDown:
                            KeyOutput.SendKey(step.Code, true);
                            downKeys.Add(step.Code);
                            break;
                        case MacroAction.KeyUp:
                            KeyOutput.SendKey(step.Code, false);
                            downKeys.Remove(step.Code);
                            break;
                        case MacroAction.MouseDown:
                            KeyOutput.SendButton(step.Code, true);
                            downButtons.Add(step.Code);
                            break;
                        case MacroAction.MouseUp:
                            KeyOutput.SendButton(step.Code, false);
                            downButtons.Remove(step.Code);
                            break;
                    }
                    cts.Token.WaitHandle.WaitOne(Math.Max(1, step.DelayMs));
                }
            }
        }
        catch (Exception)
        {
            // A macro must never take the app down.
        }
        finally
        {
            foreach (var code in Enumerable.Reverse(downKeys)) KeyOutput.SendKey(code, false);
            foreach (var button in downButtons) KeyOutput.SendButton(button, false);
            lock (Gate)
                if (Playing.TryGetValue(slot, out var current) && current == cts) Playing.Remove(slot);
            cts.Dispose();
        }
    }
}
