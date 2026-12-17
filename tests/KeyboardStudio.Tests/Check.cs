namespace KeyboardStudio.Tests;

/// <summary>Tiny assertion helpers: each failure throws with a readable message.</summary>
internal static class Check
{
    public static void Eq<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new CheckFailed($"{what}: expected {expected}, got {actual}");
    }

    public static void True(bool condition, string what)
    {
        if (!condition) throw new CheckFailed(what);
    }

    /// <summary>Compares bytes and names the first difference.</summary>
    public static void Bytes(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual, string what)
    {
        if (expected.SequenceEqual(actual)) return;
        int i = 0;
        while (i < Math.Min(expected.Length, actual.Length) && expected[i] == actual[i]) i++;
        throw new CheckFailed($"{what}: differs at byte {i} (length {expected.Length} vs {actual.Length})\n      expected {Hex.Of(expected.ToArray())}\n      actual   {Hex.Of(actual.ToArray())}");
    }

    public static void Throws<TException>(Action action, string what) where TException : Exception
    {
        try { action(); }
        catch (TException) { return; }
        throw new CheckFailed($"{what}: expected {typeof(TException).Name}");
    }
}

internal sealed class CheckFailed(string message) : Exception(message);

internal static class Hex
{
    /// <summary>"04 18 ..": the given bytes, zero-padded to <paramref name="length"/>.</summary>
    public static byte[] Bytes(string hex, int length = 0)
    {
        var parts = hex.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => Convert.ToByte(p, 16)).ToArray();
        var b = new byte[Math.Max(length, parts.Length)];
        parts.CopyTo(b, 0);
        return b;
    }

    /// <summary>Hex up to the last non-zero byte (packets are mostly zero padding).</summary>
    public static string Of(byte[] b)
    {
        int end = b.Length;
        while (end > 0 && b[end - 1] == 0) end--;
        return end == 0 ? "(zeros)" : string.Join(' ', b.Take(end).Select(x => x.ToString("X2")));
    }
}
