using System.IO;
using System.Text.Json;
using Sonix.Keyboard;

namespace KeyboardStudio.Services;

/// <summary>
/// A file of macros only (.kbmacros), to keep a library or share macros. Macros store key codes, not key positions,
/// so a file works on every supported keyboard. Reading checks every value the way a setup file is checked.
/// </summary>
public sealed class MacroFile
{
    public const string FormatName = "keyboard-studio-macros";
    public const string Extension = ".kbmacros";

    public string Format { get; set; } = FormatName;
    public int Version { get; set; } = 1;
    public DateTime Exported { get; set; } = DateTime.Now;
    public List<Macro> Macros { get; set; } = new();

    public static string Filter => $"Keyboard Studio macros (*{Extension})|*{Extension}|All files (*.*)|*.*";

    public void Write(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, KeyboardSetup.Json));

    public static MacroFile Read(string path)
    {
        MacroFile? f;
        try
        {
            if (new FileInfo(path).Length > 4 * 1024 * 1024) throw new InvalidDataException("The file is too big to be a macro file.");
            f = JsonSerializer.Deserialize<MacroFile>(File.ReadAllText(path), KeyboardSetup.Json);
        }
        catch (JsonException)
        {
            throw new InvalidDataException("This isn't a Keyboard Studio macro file.");
        }
        if (f is null || f.Format != FormatName) throw new InvalidDataException("This isn't a Keyboard Studio macro file.");
        if (f.Version > 1) throw new InvalidDataException("This file was made by a newer version of Keyboard Studio.");
        f.Macros ??= new();
        var errors = new List<string>();
        foreach (var m in f.Macros)
        {
            if (m is null || m.Steps is null) { errors.Add("an empty entry"); continue; }
            m.Name = string.IsNullOrWhiteSpace(m.Name) ? "Macro" : m.Name.Trim()[..Math.Min(m.Name.Trim().Length, 64)];
            if (m.Steps.Any(s => s is null || !Enum.IsDefined(s.Action))) errors.Add($"'{m.Name}' has unknown steps");
            else if (m.Steps.Any(s => s.DelayMs is < MacroCodec.MinDelayMs or > MacroCodec.MaxDelayMs)) errors.Add($"'{m.Name}' has pauses out of range");
            else if (m.Steps.Any(s => s.Action is MacroAction.MouseDown or MacroAction.MouseUp && s.Code is not (1 or 2 or 4 or 8 or 16)))
                errors.Add($"'{m.Name}' presses an unknown mouse button");
        }
        if (errors.Count > 0) throw new InvalidDataException("The file has values Keyboard Studio wouldn't send: " + string.Join("; ", errors.Distinct().Take(5)) + ".");
        return f;
    }

    /// <summary>
    /// Why <paramref name="adding"/> can't be appended to <paramref name="current"/> (too many macros, or not enough
    /// keyboard memory), or null if it fits.
    /// </summary>
    public static string? WhyNotFits(IReadOnlyList<Macro> current, IReadOnlyList<Macro> adding)
    {
        var all = current.Concat(adding).ToList();
        if (all.Count > MacroCodec.MaxMacros)
            return $"That would make {all.Count} macros; the keyboard holds {MacroCodec.MaxMacros}.";
        if (MacroCodec.Used(all) > MacroCodec.BudgetBytes)
            return $"Together they need {MacroCodec.Used(all)} of {MacroCodec.BudgetBytes} bytes of keyboard memory. Remove some macros or steps first.";
        return null;
    }
}
