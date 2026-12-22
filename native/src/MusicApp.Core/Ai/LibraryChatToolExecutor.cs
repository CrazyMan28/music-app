#pragma warning disable CS9113 // stub
using MusicApp.Core.Library;
using MusicApp.Core.Online;

namespace MusicApp.Core.Ai;

public sealed class LibraryChatToolExecutor(ILibraryStore library, ILabelStore labels, IMusicSearch search, IDownloadService downloads)
{
    public Task<string> ExecuteAsync(string name, string argumentsJson, CancellationToken ct = default) => throw new NotImplementedException();
}
