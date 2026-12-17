namespace Sonix.Keyboard.Hid;

/// <summary>
/// What <see cref="SonixKeyboard"/> needs from a HID interface. <see cref="HidDevice"/> is the real one; the tests use a
/// fake that records every report, so the exact packets of each command can be checked without a keyboard.
/// </summary>
public interface IHidDevice : IDisposable
{
    HidDeviceInfo Info { get; }
    void SetFeature(ReadOnlySpan<byte> report);
    byte[] GetFeature(byte reportId = 0);
    bool TrySetFeature(ReadOnlySpan<byte> report, int timeoutMs);
    byte[]? TryGetFeature(byte reportId, int timeoutMs);
    string? LastTimeout { get; }
    void Write(ReadOnlySpan<byte> report, int timeoutMs = 2000);
    byte[]? Read(int timeoutMs = 1000);
}
