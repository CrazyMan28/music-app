namespace MusicApp.Core.Library;

public sealed record LibraryBootstrapOptions
{
    public ILikedPlaylistPreference? LikedPlaylist { get; init; }
    public Func<DateTimeOffset>? Clock { get; init; }
    public IAudioTagReader? Tags { get; init; }
    public int BackupsToKeep { get; init; } = 5;
}

public static class LibraryBootstrap
{
    public static Task<(SqliteLibraryStore Store, LibraryStartupReport Report)> OpenAsync(Platform.AppPaths paths, LibraryBootstrapOptions? options = null, CancellationToken ct = default) =>
        throw new NotImplementedException();
}
