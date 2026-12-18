using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using KeyboardStudio.Services;
using Sonix.Keyboard.Layout;

namespace KeyboardStudio.Pages;

/// <summary>
/// Key tester: every key turns green when pressed and shows its count; chatter (a second press right after release)
/// turns it red. Keys are read with a low-level hook, only while this page is shown and the app is in front.
/// </summary>
public partial class TesterPage : UserControl
{
    private static readonly (byte R, byte G, byte B) Tested = (0x2F, 0x8A, 0x5A), Held = (0xEE, 0xF0, 0xF4), Bad = (0xE0, 0x4F, 0x4F);
    private const int FnCode = 0xAF;

    private readonly KeyTester _tester = new();
    private readonly Dictionary<int, LayoutKey> _byCode;
    private readonly List<string> _others = [];
    private readonly DispatcherTimer _focusTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private KeyboardHook? _hook;
    private bool _refreshQueued;

    public TesterPage()
    {
        InitializeComponent();
        _byCode = Board.Layout.Keys.GroupBy(k => k.Code).ToDictionary(g => g.Key, g => g.First());
        ChatterSlider.Value = _tester.ChatterMs;
        _focusTimer.Tick += (_, _) => FocusHint.Visibility = InFront() ? Visibility.Collapsed : Visibility.Visible;
        Loaded += (_, _) => Start();
        Unloaded += (_, _) => Stop();
        FocusHint.MouseLeftButtonDown += (_, _) => Window.GetWindow(this)?.Activate();
        Refresh();
    }

    private void Start()
    {
        if (_hook is not null) return;
        try
        {
            _hook = new KeyboardHook { Swallow = () => CatchBox.IsChecked == true && InFront() };
            _hook.Key += OnKey;
        }
        catch (InvalidOperationException ex)
        {
            Summary.Text = ex.Message;
        }
        _focusTimer.Start();
    }

    private void Stop()
    {
        _focusTimer.Stop();
        _hook?.Dispose();
        _hook = null;
    }

    /// <summary>Whether this app's main window is the one getting the keys.</summary>
    private bool InFront()
    {
        var w = Window.GetWindow(this);
        return w is not null && IsVisible && GetForegroundWindow() == new WindowInteropHelper(w).Handle;
    }

    private void OnKey(int vk, int scan, bool extended, bool down, uint time)
    {
        if (!InFront()) return;
        int code = KeyTester.CodeFromHook(vk, scan, extended);
        if (code != 0 && _byCode.ContainsKey(code))
        {
            if (down) _tester.Down(code, time);
            else _tester.Up(code, time);
        }
        else if (down && KeyTester.OtherKeyName(vk) is { } name)
        {
            _others.Remove(name);
            _others.Insert(0, name);
        }
        else if (down) LastKey.Text = $"A key that isn't on this layout (code {vk:X2})";
        // The hook must return quickly: draw after it.
        if (_refreshQueued) return;
        _refreshQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            _refreshQueued = false;
            Refresh();
        });
    }

    private void Refresh()
    {
        var colors = new Dictionary<int, (byte, byte, byte)>();
        foreach (var (code, key) in _byCode)
        {
            int count = _tester.Counts.GetValueOrDefault(code);
            if (_tester.Held.Contains(code)) colors[key.Led] = Held;
            else if (_tester.Chattered(code)) colors[key.Led] = Bad;
            else if (count > 0) colors[key.Led] = Tested;
            Board.SetDetail(key.Led, count > 0 ? count.ToString() : null);
        }
        Board.SetColors(colors);

        var testable = _byCode.Where(kv => kv.Key != FnCode).ToList();
        int done = testable.Count(kv => _tester.Counts.ContainsKey(kv.Key));
        int presses = _tester.Counts.Values.Sum();
        Summary.Text = done == 0 ? $"Press any key. {testable.Count} keys to test."
            : done == testable.Count ? $"All {done} keys tested ({presses} presses)."
            : $"Tested {done} of {testable.Count} keys ({presses} presses).";

        if (_tester.Last is var (lastCode, heldMs) && _byCode.TryGetValue(lastCode, out var last))
            LastKey.Text = $"{last.Name}, held {heldMs} ms";
        OtherKeys.Text = _others.Count == 0 ? "The knob and media keys show here too." : "Also pressed: " + string.Join(", ", _others);

        var untested = testable.Where(kv => !_tester.Counts.ContainsKey(kv.Key)).Select(kv => kv.Value)
            .OrderBy(k => k.Y).ThenBy(k => k.X).Select(k => k.Name).ToList();
        Untested.Text = untested.Count == 0 ? "Every key works." : string.Join("  ", untested);

        ChatterList.Text = _tester.Chatter.Count == 0
            ? "None so far"
            : string.Join("\n", _tester.Chatter.GroupBy(c => c.Code).Select(g =>
                $"{(_byCode.TryGetValue(g.Key, out var k) ? k.Name : $"key {g.Key:X2}")}: {g.Count()}× ({string.Join(", ", g.Select(c => $"{c.GapMs} ms"))})"));
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        _tester.Reset();
        _others.Clear();
        LastKey.Text = "Press a key";
        Refresh();
    }

    private void Chatter_Changed(object sender, RoutedEventArgs e) => _tester.ChatterMs = (int)ChatterSlider.Value;

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
}
