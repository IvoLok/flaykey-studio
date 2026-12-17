using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Sonix.Keyboard.Hid;

/// <summary>One HID top-level collection (one Windows device path).</summary>
public sealed record HidDeviceInfo(
    string Path,
    ushort VendorId,
    ushort ProductId,
    int Interface,
    ushort UsagePage,
    ushort Usage,
    int InputLength,
    int OutputLength,
    int FeatureLength,
    string Product);

/// <summary>Thin wrapper around a Windows HID handle: feature reports + overlapped interrupt I/O.</summary>
public sealed class HidDevice : IDisposable
{
    private readonly SafeFileHandle _handle;
    private readonly FileStream? _stream;

    public HidDeviceInfo Info { get; }

    private HidDevice(HidDeviceInfo info, SafeFileHandle handle)
    {
        Info = info;
        _handle = handle;
        if (info.InputLength > 0 || info.OutputLength > 0)
            _stream = new FileStream(handle, FileAccess.ReadWrite, 0, isAsync: true);
    }

    public static HidDevice Open(HidDeviceInfo info)
    {
        var h = Native.CreateFile(info.Path, Native.GENERIC_READ | Native.GENERIC_WRITE,
            Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, IntPtr.Zero, Native.OPEN_EXISTING,
            Native.FILE_FLAG_OVERLAPPED, IntPtr.Zero);
        if (h.IsInvalid)
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"Cannot open HID device {info.Path}");
        return new HidDevice(info, h);
    }

    /// <summary>Sends a feature report. <paramref name="report"/>[0] is the report ID; it is padded to the feature length.</summary>
    public void SetFeature(ReadOnlySpan<byte> report)
    {
        var buf = new byte[Info.FeatureLength];
        report[..Math.Min(report.Length, buf.Length)].CopyTo(buf);
        if (!Native.HidD_SetFeature(_handle, buf, buf.Length))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "HidD_SetFeature failed");
    }

    /// <summary>Reads a feature report for <paramref name="reportId"/>; the result includes the report ID byte.</summary>
    public byte[] GetFeature(byte reportId = 0)
    {
        var buf = new byte[Info.FeatureLength];
        buf[0] = reportId;
        if (!Native.HidD_GetFeature(_handle, buf, buf.Length))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "HidD_GetFeature failed");
        return buf;
    }

    /// <summary>
    /// <see cref="SetFeature"/> that gives up after <paramref name="timeoutMs"/>: same request (IOCTL_HID_SET_FEATURE),
    /// but if the device doesn't take it in time, the request is cancelled on the PC side and false is returned,
    /// instead of Windows waiting its full 5 s USB timeout.
    /// </summary>
    public bool TrySetFeature(ReadOnlySpan<byte> report, int timeoutMs)
    {
        var buf = new byte[Info.FeatureLength];
        report[..Math.Min(report.Length, buf.Length)].CopyTo(buf);
        return FeatureRequest(Native.IOCTL_HID_SET_FEATURE, buf, read: false, timeoutMs);
    }

    /// <summary><see cref="GetFeature"/> that gives up after <paramref name="timeoutMs"/> (see <see cref="TrySetFeature"/>); null on timeout.</summary>
    public byte[]? TryGetFeature(byte reportId, int timeoutMs)
    {
        var buf = new byte[Info.FeatureLength];
        buf[0] = reportId;
        return FeatureRequest(Native.IOCTL_HID_GET_FEATURE, buf, read: true, timeoutMs) ? buf : null;
    }

    private const int ERROR_OPERATION_ABORTED = 995;

    /// <summary>Why the last <see cref="TrySetFeature"/>/<see cref="TryGetFeature"/> gave up, for diagnostics.</summary>
    public string? LastTimeout { get; private set; }

    private bool FeatureRequest(uint code, byte[] buf, bool read, int timeoutMs)
    {
        string what = read ? "HID get feature" : "HID set feature";
        LastTimeout = null;
        var mem = Marshal.AllocHGlobal(buf.Length);
        var ov = Marshal.AllocHGlobal(Marshal.SizeOf<NativeOverlapped>());
        var done = new ManualResetEvent(false);
        var gate = new object();
        bool finished = false, cancelled = false, release = true;
        var started = System.Diagnostics.Stopwatch.StartNew();
        // The watchdog cancels the request when time is up. It runs on another thread because the HID driver can hold
        // the DeviceIoControl call itself (not just leave it pending) until the USB transfer ends, up to 5 s.
        using var watchdog = new System.Threading.Timer(_ =>
        {
            lock (gate)
            {
                if (finished) return;
                cancelled = true;
                Native.CancelIoEx(_handle, ov);
            }
        }, null, timeoutMs, Timeout.Infinite);
        try
        {
            Marshal.Copy(buf, 0, mem, buf.Length);
            // Low bit set on the event: Windows then signals only the event and doesn't post the completion to the I/O
            // completion port. The handle is bound to .NET's thread pool (FileStream isAsync) when the interface has
            // input/output reports, and the pool would take this OVERLAPPED for one of its own and crash
            // (AccessViolationException). Documented under GetQueuedCompletionStatus.
            Marshal.StructureToPtr(new NativeOverlapped { EventHandle = done.SafeWaitHandle.DangerousGetHandle() | 1 }, ov, false);
            // Reads pass the same buffer in and out, like the stock transport (report ID in byte 0).
            bool ok = Native.DeviceIoControl(_handle, code, mem, buf.Length, read ? mem : IntPtr.Zero, read ? buf.Length : 0, out _, ov);
            int err = ok ? 0 : Marshal.GetLastWin32Error();
            if (!ok && err != Native.ERROR_IO_PENDING)
            {
                if (cancelled && err == ERROR_OPERATION_ABORTED) return TimedOut($"{what} held by the driver, cancelled after {started.ElapsedMilliseconds} ms");
                throw new Win32Exception(err, $"{what} failed after {started.ElapsedMilliseconds} ms (Windows error {err})");
            }
            // Pending (or already done): the watchdog cancels it at the time limit; give the cancel 2 s to land.
            if (!done.WaitOne(timeoutMs + 2000))
            {
                // The buffers belong to Windows until the request is really over; if even the cancel hangs,
                // leave them allocated rather than free memory the driver may still write to.
                release = false;
                return TimedOut($"{what} didn't end even after cancelling ({started.ElapsedMilliseconds} ms)");
            }
            if (!Native.GetOverlappedResult(_handle, ov, out _, false))
            {
                err = Marshal.GetLastWin32Error();
                if (cancelled && err == ERROR_OPERATION_ABORTED) return TimedOut($"{what} cancelled after {started.ElapsedMilliseconds} ms");
                throw new Win32Exception(err, $"{what} failed after {started.ElapsedMilliseconds} ms (Windows error {err})");
            }
            if (read) Marshal.Copy(mem, buf, 0, buf.Length);
            return true;
        }
        finally
        {
            // After this the watchdog can no longer touch the OVERLAPPED.
            lock (gate) finished = true;
            if (release)
            {
                Marshal.FreeHGlobal(mem);
                Marshal.FreeHGlobal(ov);
                done.Dispose();
            }
        }
    }

    private bool TimedOut(string why)
    {
        LastTimeout = why;
        return false;
    }

    /// <summary>Writes an output report. <paramref name="report"/>[0] is the report ID; it is padded to the output length.</summary>
    public void Write(ReadOnlySpan<byte> report, int timeoutMs = 2000)
    {
        if (_stream is null) throw new InvalidOperationException("Device has no output reports");
        var buf = new byte[Info.OutputLength];
        report[..Math.Min(report.Length, buf.Length)].CopyTo(buf);
        using var cts = new CancellationTokenSource(timeoutMs);
        _stream.WriteAsync(buf, cts.Token).AsTask().GetAwaiter().GetResult();
    }

    /// <summary>Reads one input report, or returns null on timeout.</summary>
    public byte[]? Read(int timeoutMs = 1000)
    {
        if (_stream is null) throw new InvalidOperationException("Device has no input reports");
        var buf = new byte[Info.InputLength];
        using var cts = new CancellationTokenSource(timeoutMs);
        try
        {
            int n = _stream.ReadAsync(buf, cts.Token).AsTask().GetAwaiter().GetResult();
            return n > 0 ? buf : null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        _stream?.Dispose();
        _handle.Dispose();
    }

    public static List<HidDeviceInfo> Enumerate(ushort vendorId)
    {
        var result = new List<HidDeviceInfo>();
        foreach (var path in Paths($"vid_{vendorId:x4}"))
        {
            var info = Describe(path);
            if (info is not null) result.Add(info);
        }
        return result;
    }

    /// <summary>
    /// Whether a device with these IDs is plugged in, from Windows' device list alone (the IDs are in the path).
    /// Unlike <see cref="Enumerate"/> it opens nothing and asks the device nothing: Enumerate reads each interface's
    /// product string, a USB request to the keyboard, and the 2-second presence check shouldn't put 8 of those
    /// between live-lighting frames.
    /// </summary>
    public static bool IsPresent(ushort vendorId, ushort productId) =>
        Paths($"vid_{vendorId:x4}&pid_{productId:x4}").Any();

    private static List<string> Paths(string idFilter)
    {
        var result = new List<string>();
        Native.HidD_GetHidGuid(out var guid);
        var set = Native.SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, Native.DIGCF_PRESENT | Native.DIGCF_DEVICEINTERFACE);
        if (set == new IntPtr(-1)) return result;
        try
        {
            var ifData = new Native.SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<Native.SP_DEVICE_INTERFACE_DATA>() };
            for (int i = 0; Native.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref ifData); i++)
            {
                var path = GetDevicePath(set, ref ifData);
                if (path is not null && path.Contains(idFilter, StringComparison.OrdinalIgnoreCase)) result.Add(path);
            }
        }
        finally
        {
            Native.SetupDiDestroyDeviceInfoList(set);
        }
        return result;
    }

    private static string? GetDevicePath(IntPtr set, ref Native.SP_DEVICE_INTERFACE_DATA ifData)
    {
        Native.SetupDiGetDeviceInterfaceDetail(set, ref ifData, IntPtr.Zero, 0, out int size, IntPtr.Zero);
        if (size <= 0) return null;
        var mem = Marshal.AllocHGlobal(size);
        try
        {
            // SP_DEVICE_INTERFACE_DETAIL_DATA_W.cbSize: 8 on x64, 6 on x86 (DWORD + WCHAR, packed).
            Marshal.WriteInt32(mem, IntPtr.Size == 8 ? 8 : 6);
            if (!Native.SetupDiGetDeviceInterfaceDetail(set, ref ifData, mem, size, out _, IntPtr.Zero))
                return null;
            return Marshal.PtrToStringUni(mem + 4);
        }
        finally
        {
            Marshal.FreeHGlobal(mem);
        }
    }

    private static HidDeviceInfo? Describe(string path)
    {
        // Zero-access open is enough to query attributes/caps, even for keyboards Windows holds exclusively.
        using var h = Native.CreateFile(path, 0, Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, IntPtr.Zero, Native.OPEN_EXISTING, 0, IntPtr.Zero);
        if (h.IsInvalid) return null;
        var attrs = new Native.HIDD_ATTRIBUTES { Size = Marshal.SizeOf<Native.HIDD_ATTRIBUTES>() };
        if (!Native.HidD_GetAttributes(h, ref attrs)) return null;
        if (!Native.HidD_GetPreparsedData(h, out var pp)) return null;
        Native.HIDP_CAPS caps;
        try { Native.HidP_GetCaps(pp, out caps); }
        finally { Native.HidD_FreePreparsedData(pp); }

        var name = new char[128];
        string product = Native.HidD_GetProductString(h, name, name.Length * 2) ? new string(name).TrimEnd('\0') : "";
        int mi = -1;
        int idx = path.IndexOf("&mi_", StringComparison.OrdinalIgnoreCase);
        if (idx >= 0) int.TryParse(path.AsSpan(idx + 4, 2), System.Globalization.NumberStyles.HexNumber, null, out mi);

        return new HidDeviceInfo(path, attrs.VendorID, attrs.ProductID, mi, caps.UsagePage, caps.Usage,
            caps.InputReportByteLength, caps.OutputReportByteLength, caps.FeatureReportByteLength, product);
    }
}
