namespace MusicApp.Core.Ai;

/// <summary>Checks on model files (ModelFiles.kt), so a bad file is caught with a reason before the engine loads it.</summary>
public static class ModelFiles
{
    public static string? SizeProblem(string name, long actual, long expected) => throw new NotImplementedException();

    public static string? FileProblem(string fileName) => throw new NotImplementedException();

    public static string SanitizeFileName(string name) => throw new NotImplementedException();

    public static string FormatBytes(long bytes) => throw new NotImplementedException();
}
