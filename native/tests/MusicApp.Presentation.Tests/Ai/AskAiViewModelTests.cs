using MusicApp.Core.Ai;
using MusicApp.Core.Online;
using MusicApp.Presentation.Ai;
using MusicApp.Presentation.Tests.Fakes;

namespace MusicApp.Presentation.Tests.Ai;

public class AskAiViewModelTests
{
    private readonly FakeAi _ai = new();
    private readonly FakeLibrary _library = new();
    private readonly FakeDownloads _downloads = new();
    private readonly FakePlayer _player = new();
    private readonly QueueDispatcher _ui = new();

    private AskAiViewModel Create() => new(_ai, _library, _downloads, _player, _ui);

    private static SearchResult Result(string id, string title = "T", string artist = "A") => new(id, title, artist, TimeSpan.FromSeconds(200), null);

    [Fact]
    public void Shows_readiness_and_follows_changes_on_the_ui_thread()
    {
        _ai.Ready = AiReadiness.MissingKey(AiProvider.Mistral);
        var vm = Create();
        _ui.RunAll();
        Assert.True(vm.HasProblem);
        Assert.Equal("Add your Mistral API key in Settings > AI to use this.", vm.StatusText);

        _ai.Ready = AiReadiness.Ready(AiEngine.Cloud, null, AiProvider.Mistral);
        _ai.RaiseReadinessChanged();
        Assert.True(vm.HasProblem); // not until the UI thread runs it
        _ui.RunAll();
        Assert.False(vm.HasProblem);
        Assert.Equal("Answers come from Mistral.", vm.StatusText);
    }

    [Fact]
    public void Open_settings_asks_the_shell()
    {
        var vm = Create();
        var asked = 0;
        vm.AiSettingsRequested += (_, _) => asked++;
        vm.OpenAiSettingsCommand.Execute(null);
        Assert.Equal(1, asked);
    }

    [Fact]
    public async Task Name_that_song_shows_the_guess_and_candidates_marking_ones_in_the_library()
    {
        _library.Add("Dancing Queen", "ABBA", videoId: "have1");
        _ai.NameThatSong = text => Task.FromResult(AiResult<NameThatSongResult>.Success(new NameThatSongResult(
            new SongQuery("Dancing Queen", "ABBA", [], "Dancing Queen ABBA"), [Result("have1", "Dancing Queen", "ABBA"), Result("new1", "Dancing Queen (Live)", "ABBA")])));
        var vm = Create();
        vm.SongDescription = "  you can dance, you can jive  ";

        await vm.IdentifyAsync().DrainingUi(_ui);

        Assert.Equal("Probably “Dancing Queen” by ABBA", vm.GuessText);
        Assert.Equal(["have1", "new1"], vm.Candidates.Select(c => c.VideoId));
        Assert.True(vm.Candidates[0].IsDownloaded);
        Assert.True(vm.Candidates[1].CanDownload);
        Assert.False(vm.IsIdentifying);
        Assert.Null(vm.IdentifyError);
    }

    [Fact]
    public async Task Name_that_song_ignores_blank_text_and_shows_failures()
    {
        var vm = Create();
        vm.SongDescription = "   ";
        await vm.IdentifyAsync().DrainingUi(_ui);
        Assert.Null(vm.GuessText);

        _ai.NameThatSong = _ => Task.FromResult(AiResult<NameThatSongResult>.Failure("Mistral rejected the API key."));
        vm.SongDescription = "la la";
        await vm.IdentifyAsync().DrainingUi(_ui);
        Assert.Equal("Mistral rejected the API key.", vm.IdentifyError);
        Assert.Empty(vm.Candidates);
    }

    [Fact]
    public async Task A_request_that_could_not_be_built_never_shows_the_key()
    {
        _ai.NameThatSong = _ => throw new FormatException("The format of value 'Bearer sk-a,b' is invalid.");
        _ai.Recommend = _ => throw new FormatException("The format of value 'Bearer sk-a,b' is invalid.");
        var vm = Create();
        vm.SongDescription = "la la";
        await vm.IdentifyAsync().DrainingUi(_ui);
        Assert.DoesNotContain("sk-a,b", vm.IdentifyError);
        Assert.Contains("characters an API key can't have", vm.IdentifyError);

        vm.RecommendPrompt = "sunny";
        await vm.RecommendAsync().DrainingUi(_ui);
        Assert.DoesNotContain("sk-a,b", vm.RecommendError);
    }

    [Fact]
    public async Task Recommendations_show_reasons_and_their_youtube_matches()
    {
        var a = new SongRecommendation("Song A", "Artist A", "Upbeat");
        var b = new SongRecommendation("Song B", "Artist B", "Calm");
        _ai.Recommend = _ => Task.FromResult(AiResult<AiRecommendations>.Success(new AiRecommendations("For a sunny run", [a, b])));
        _ai.Matches[a.Key] = Result("va", "Song A", "Artist A");
        var vm = Create();
        vm.RecommendPrompt = "running in the sun";

        await vm.RecommendAsync().DrainingUi(_ui);

        Assert.Equal("For a sunny run", vm.RecommendSummary);
        Assert.Equal(["Song A", "Song B"], vm.Recommendations.Select(r => r.Title));
        Assert.Equal("Upbeat", vm.Recommendations[0].Reason);
        Assert.Equal("va", vm.Recommendations[0].Match!.VideoId);
        Assert.True(vm.Recommendations[0].HasMatch);
        Assert.False(vm.Recommendations[1].HasMatch);
        Assert.Equal("Not found on YouTube", vm.Recommendations[1].MatchText);
        Assert.False(vm.Recommendations[0].IsFinding);
    }

    [Fact]
    public async Task Play_downloads_first_when_needed_then_plays()
    {
        _ai.NameThatSong = _ => Task.FromResult(AiResult<NameThatSongResult>.Success(new NameThatSongResult(
            new SongQuery("T", "A", [], "T A"), [Result("new1")])));
        var vm = Create();
        vm.SongDescription = "x";
        await vm.IdentifyAsync().DrainingUi(_ui);
        var item = vm.Candidates[0];

        var play = vm.PlayAsync(item);
        await _ui.Until(() => _downloads.IsPending("new1"));
        Assert.True(item.IsBusy);
        var song = _library.Add("T", "A", videoId: "new1");
        _downloads.Complete("new1", song);
        await play.DrainingUi(_ui);

        Assert.True(item.IsDownloaded);
        Assert.Equal(["PlayQueue(1,0)"], _player.Calls);
        Assert.Equal(song.Id, _player.Queue[0].Id);
    }

    [Fact]
    public async Task Play_of_a_song_in_the_library_plays_at_once_and_download_only_downloads()
    {
        var have = _library.Add("T", "A", videoId: "have1");
        _ai.NameThatSong = _ => Task.FromResult(AiResult<NameThatSongResult>.Success(new NameThatSongResult(
            new SongQuery("T", "A", [], "T A"), [Result("have1"), Result("new1")])));
        var vm = Create();
        vm.SongDescription = "x";
        await vm.IdentifyAsync().DrainingUi(_ui);

        await vm.PlayAsync(vm.Candidates[0]).DrainingUi(_ui);
        Assert.Equal(["PlayQueue(1,0)"], _player.Calls);
        Assert.Equal(have.Id, _player.Queue[0].Id);

        var download = vm.DownloadAsync(vm.Candidates[1]);
        await _ui.Until(() => _downloads.IsPending("new1"));
        _downloads.Complete("new1", _library.Add("T2", "A", videoId: "new1"));
        await download.DrainingUi(_ui);
        Assert.True(vm.Candidates[1].IsDownloaded);
        Assert.Single(_player.Calls);
    }

    [Fact]
    public async Task Download_progress_reaches_the_rows()
    {
        _ai.NameThatSong = _ => Task.FromResult(AiResult<NameThatSongResult>.Success(new NameThatSongResult(
            new SongQuery("T", "A", [], "T A"), [Result("new1")])));
        var vm = Create();
        vm.SongDescription = "x";
        await vm.IdentifyAsync().DrainingUi(_ui);

        _downloads.Report(new DownloadProgress("new1", "T", DownloadState.Downloading, 0.5, null));
        _ui.RunAll();

        Assert.Equal("Downloading 50%", vm.Candidates[0].StatusText);
    }
}
