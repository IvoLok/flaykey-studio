using System.Runtime.InteropServices;

namespace KeyboardStudio.Services.Live;

/// <summary>
/// Opens a capture of only what one process (and the processes it started) plays: Windows' process loopback
/// (Windows 10 2004 and later). Used to hear Discord's voice chat alone: sound Discord merely listens to (its echo
/// cancellation hears the whole PC) isn't played by it, so it never shows up here. Only levels are computed from it.
/// </summary>
internal static class ProcessAudio
{
    private const string ProcessLoopbackDevice = "VAD\\Process_Loopback";
    private const int ActivationTypeProcessLoopback = 1;
    private const int IncludeTargetProcessTree = 0;
    private const ushort VtBlob = 65;

    [StructLayout(LayoutKind.Sequential)]
    private struct ActivationParams
    {
        public int ActivationType;
        public uint TargetProcessId;
        public int ProcessLoopbackMode;
    }

    /// <summary>A PROPVARIANT holding a BLOB (64-bit layout: the blob's size at 8, its pointer at 16).</summary>
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariantBlob
    {
        [FieldOffset(0)] public ushort Vt;
        [FieldOffset(8)] public uint Size;
        [FieldOffset(16)] public IntPtr Data;
    }

    /// <summary>An audio client for <paramref name="pid"/>'s sound, not initialized yet; null where Windows can't do it.</summary>
    public static IAudioClient? Open(uint pid)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) return null;
        var p = new ActivationParams { ActivationType = ActivationTypeProcessLoopback, TargetProcessId = pid, ProcessLoopbackMode = IncludeTargetProcessTree };
        IntPtr pParams = Marshal.AllocHGlobal(Marshal.SizeOf<ActivationParams>());
        IntPtr pVariant = Marshal.AllocHGlobal(Marshal.SizeOf<PropVariantBlob>());
        try
        {
            Marshal.StructureToPtr(p, pParams, false);
            Marshal.StructureToPtr(new PropVariantBlob { Vt = VtBlob, Size = (uint)Marshal.SizeOf<ActivationParams>(), Data = pParams }, pVariant, false);
            var done = new Completion();
            var iid = typeof(IAudioClient).GUID;
            if (ActivateAudioInterfaceAsync(ProcessLoopbackDevice, ref iid, pVariant, done, out var operation) != 0) return null;
            if (!done.Finished.Wait(TimeSpan.FromSeconds(3))) return null;
            return operation.GetActivateResult(out int result, out var client) == 0 && result == 0 ? client as IAudioClient : null;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or EntryPointNotFoundException or DllNotFoundException)
        {
            return null;
        }
        finally
        {
            Marshal.FreeHGlobal(pVariant);
            Marshal.FreeHGlobal(pParams);
        }
    }

    [ComVisible(true)]
    private sealed class Completion : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        public readonly ManualResetEventSlim Finished = new();
        public int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation)
        {
            Finished.Set();
            return 0;
        }
    }

    [DllImport("Mmdevapi.dll", ExactSpelling = true, PreserveSig = true)]
    private static extern int ActivateAudioInterfaceAsync([MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath, ref Guid riid,
        IntPtr activationParams, IActivateAudioInterfaceCompletionHandler completionHandler, out IActivateAudioInterfaceAsyncOperation operation);
}

[ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IActivateAudioInterfaceCompletionHandler
{
    [PreserveSig] int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation);
}

[ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IActivateAudioInterfaceAsyncOperation
{
    [PreserveSig] int GetActivateResult(out int activateResult, [MarshalAs(UnmanagedType.IUnknown)] out object activatedInterface);
}

/// <summary>Marks the completion handler as callable from any thread (Windows calls it from its own).</summary>
[ComImport, Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAgileObject;
