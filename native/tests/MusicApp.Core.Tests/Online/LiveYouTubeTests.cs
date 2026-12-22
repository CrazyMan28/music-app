using MusicApp.Core.Online;

namespace MusicApp.Core.Tests.Online;

/// <summary>Runs only when MUSICAPP_LIVE_YT=1: the single test that talks to the real YouTube.</summary>
public sealed class LiveYouTubeFactAttribute : FactAttribute
{
    public LiveYouTubeFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("MUSICAPP_LIVE_YT") != "1") Skip = "Live YouTube test; set MUSICAPP_LIVE_YT=1 to run it.";
    }
}

public class LiveYouTubeTests
{
    [LiveYouTubeFact]
    public async Task SearchesAndResolvesARealSong()
    {
        var client = new YoutubeExplodeClient();
        var results = await new YouTubeMusicSearch(client).SearchAsync("Linkin Park Numb");
        Assert.NotEmpty(results);
        var stream = await new YouTubeAudioResolver(client).ResolveAsync(results[0].VideoId, results[0].Title, results[0].Artist);
        Assert.StartsWith("https://", stream.Url);
        Assert.Contains(stream.FileExtension, new[] { "m4a", "webm", "mp3", "ogg", "audio" });

        using var temp = new Fakes.TempDirectory();
        await using var downloads = new DownloadService(new global::MusicApp.Core.Platform.AppPaths(temp.Path), new YouTubeAudioResolver(client), new Fakes.FakeLibraryStore());
        var song = await downloads.DownloadAsync(results[0]);
        Assert.True(new FileInfo(song.LocalPath).Length > 100_000);
    }
}
