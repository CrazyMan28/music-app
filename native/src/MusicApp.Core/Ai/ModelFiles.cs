using System.Globalization;
using System.Text.RegularExpressions;

namespace MusicApp.Core.Ai;

/// <summary>Checks on model files (ModelFiles.kt), so a bad file is caught with a reason before the engine loads it.</summary>
public static partial class ModelFiles
{
    /// <summary>Extensions of phone (MediaPipe) model files, refused here with a hint.</summary>
    private const int MaxFileName = 120;

    private static readonly string[] PhoneExtensions = ["task", "litertlm"];

    /// <summary>
    /// Null when a finished download is the size the catalog promised (or the size is unknown, <paramref name="expected"/> &lt;= 0);
    /// otherwise what to tell the user.
    /// </summary>
    public static string? SizeProblem(string name, long actual, long expected) =>
        expected <= 0 || actual == expected
            ? null
            : $"The {name} download is incomplete ({FormatBytes(actual)} of {FormatBytes(expected)}). Try downloading it again.";

    /// <summary>Null for a GGUF file; otherwise why not and what to pick instead.</summary>
    public static string? FileProblem(string fileName)
    {
        var dot = fileName.LastIndexOf('.');
        var extension = dot < 0 ? "" : fileName[(dot + 1)..].ToLowerInvariant();
        if (extension == "gguf") return null;
        return PhoneExtensions.Contains(extension)
            ? "That's a MediaPipe model for phones. On a computer, pick a GGUF model file (.gguf) - for example from huggingface.co."
            : "Pick a GGUF (.gguf) model file.";
    }

    /// <summary>A file name safe to store in the models folder: no path parts, no leading dots.</summary>
    public static string SanitizeFileName(string name)
    {
        var clean = UnsafeChars().Replace(name, "_").TrimStart('.');
        if (string.IsNullOrWhiteSpace(clean)) clean = "model";
        if (clean.Length <= MaxFileName) return clean;
        // Shorten the name, not the extension: "<long name>.gguf" must stay a .gguf file.
        var dot = clean.LastIndexOf('.');
        var extension = dot > 0 && clean.Length - dot <= 16 ? clean[dot..] : "";
        return clean[..(MaxFileName - extension.Length)] + extension;
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes >= 1_000_000_000L)
        {
            var tenths = (long)Math.Round(bytes / 100_000_000.0, MidpointRounding.AwayFromZero);
            return string.Create(CultureInfo.InvariantCulture, $"{tenths / 10}.{tenths % 10} GB");
        }
        if (bytes >= 1_000_000L) return string.Create(CultureInfo.InvariantCulture, $"{bytes / 1_000_000L} MB");
        if (bytes >= 1_000L) return string.Create(CultureInfo.InvariantCulture, $"{bytes / 1_000L} KB");
        return string.Create(CultureInfo.InvariantCulture, $"{bytes} B");
    }

    [GeneratedRegex("[^A-Za-z0-9._-]")]
    private static partial Regex UnsafeChars();
}
