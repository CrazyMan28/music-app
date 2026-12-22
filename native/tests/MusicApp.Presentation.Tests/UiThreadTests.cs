using System.Collections.Concurrent;
using System.Collections.Specialized;
using System.ComponentModel;
using MusicApp.Core.Online;
using MusicApp.Core.Presence;
using MusicApp.Core.Platform;
using MusicApp.Presentation.Tests.Fakes;

namespace MusicApp.Presentation.Tests;

/// <summary>
/// WinUI throws when a bound property or collection changes off the UI thread. These run each screen's
/// work with a real single-threaded "UI thread" and engine events from other threads, and check every
/// change notification happened on the UI thread.
/// </summary>
public sealed class UiThreadTests : IDisposable
{
    private readonly UiThread _ui = new();
    private readonly ConcurrentBag<string> _offThread = [];

    public void Dispose() => _ui.Dispose();

    private void Watch(INotifyPropertyChanged source, string name)
    {
        source.PropertyChanged += (_, e) =>
        {
            if (!_ui.IsCurrent) _offThread.Add($"{name}.{e.PropertyName}");
        };
    }

    private void WatchCollection(INotifyCollectionChanged source, string name)
    {
        source.CollectionChanged += (_, _) =>
        {
            if (!_ui.IsCurrent) _offThread.Add($"{name} (collection)");
        };
    }

    [Fact]
    public async Task Playlists_screen_changes_only_on_the_UI_thread()
    {
        var library = new FakeLibrary();
        var song = library.Add("A", "x");
        var vm = await _ui.Run(() => new PlaylistsViewModel(library, new FakePlayer(), _ui));
        Watch(vm, "vm");
        WatchCollection(vm.Playlists, "Playlists");
        vm.Playlists.CollectionChanged += (_, e) =>
        {
            foreach (var item in e.NewItems?.OfType<PlaylistItem>() ?? []) Watch(item, "PlaylistItem");
        };

        await _ui.Run(vm.LoadAsync);
        await _ui.Run(() => vm.CreateAsync("Mix"));
        await Task.Run(() => library.AddToPlaylistAsync(vm.Playlists[0].Id, song.Id));
        await vm.PendingReload;
        await _ui.Run(() => vm.RenameSelectedAsync("Mix 2"));
        await _ui.Run(vm.DeleteSelectedAsync);
        await _ui.Idle();

        Assert.Empty(_offThread);
    }

    [Fact]
    public async Task Library_screen_changes_only_on_the_UI_thread()
    {
        var library = new FakeLibrary();
        library.Add("A", "x");
        var vm = await _ui.Run(() => new LibraryViewModel(library, new FakePlayer(), _ui, new FakeShell(), null));
        Watch(vm, "vm");

        await _ui.Run(vm.LoadAsync);
        foreach (var row in vm.Songs) Watch(row, "SongItem");
        await _ui.Run(() => vm.ToggleLikeAsync(vm.Songs[0]));
        await Task.Run(() => { library.Add("B", "y"); library.RaiseChanged(); });
        await vm.PendingReload;
        await _ui.Idle();

        Assert.Empty(_offThread);
        Assert.Equal(2, vm.Songs.Count);
    }

    [Fact]
    public async Task Search_screen_changes_only_on_the_UI_thread()
    {
        var library = new FakeLibrary();
        var search = new FakeSearch
        {
            Handler = (_, _) => Task.FromResult<IReadOnlyList<SearchResult>>([new SearchResult("v1", "One", "A", null, null)]),
        };
        var downloads = new FakeDownloads();
        var vm = await _ui.Run(() => new SearchViewModel(search, downloads, library, new FakePlayer(), _ui));
        Watch(vm, "vm");
        WatchCollection(vm.Results, "Results");
        WatchCollection(vm.Downloads, "Downloads");

        await _ui.Run(() => { vm.Query = "one"; return vm.SearchAsync(); });
        Watch(vm.Results[0], "SearchResultItem");
        var download = await _ui.Run<Task>(() => vm.DownloadAsync(vm.Results[0]));
        await Task.Run(() => downloads.Report(new DownloadProgress("v1", "One", DownloadState.Downloading, 0.5, null)));
        await Task.Run(() => downloads.Complete("v1", library.Add("One", "A", videoId: "v1")));
        await download;
        await _ui.Idle();

        Assert.Empty(_offThread);
    }

    [Fact]
    public async Task Settings_screen_changes_only_on_the_UI_thread()
    {
        var dir = Directory.CreateTempSubdirectory("musicapp-ui-thread-").FullName;
        try
        {
            var settings = new FakeSettings();
            var discord = new FakeDiscord();
            var vm = await _ui.Run(() => new SettingsViewModel(settings, discord, new AppPaths(dir), new FakeShell(), _ui, "1.0.0"));
            Watch(vm, "vm");

            await _ui.Run(vm.InitializeAsync);
            await Task.Run(() => discord.SetStatus(new DiscordStatus(DiscordState.Connected, "me")));
            await Task.Run(() => settings.Update(s => s with { ShareOnDiscord = true }));
            await _ui.Idle();

            Assert.Empty(_offThread);
            Assert.Equal("Connected as me", vm.DiscordStatusText);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task Sync_screen_changes_only_on_the_UI_thread()
    {
        var sync = new FakeSync { Pair = _ => Task.FromResult<MusicApp.Core.Sync.Engine.PairResult>(new MusicApp.Core.Sync.Engine.PairResult.Failure("Bad link")) };
        var vm = await _ui.Run(() => new MusicApp.Presentation.Sync.SyncViewModel(sync, _ui));
        Watch(vm, "vm");
        WatchCollection(vm.Devices, "Devices");

        await _ui.Run(() => { vm.PairLink = "musicapp://pair?x"; return vm.PairAsync(); });
        await _ui.Run(() => { vm.IsHosting = true; return vm.PendingHostAction; });
        await Task.Run(() => sync.Status = new MusicApp.Core.Sync.SyncStatus
        {
            Hub = FakeSync.Hub("This PC", here: true),
            Running = true,
            Host = new MusicApp.Core.Sync.HostState
            {
                Enabled = true,
                Running = true,
                Devices = [new MusicApp.Core.Sync.PairedDevice("p1", "Pixel", "android", 0, false)],
            },
        });
        await _ui.Idle();
        await _ui.Run(vm.ShowPairingCodeAsync);
        await _ui.Run(vm.TickAsync);
        await _ui.Run(() => vm.RevokeAsync(vm.Devices[0]));
        await _ui.Run(vm.UnpairAsync);
        await _ui.Idle();

        Assert.Empty(_offThread);
        Assert.Equal("Bad link", vm.PairError);
        Assert.Equal("This PC", vm.HubName);
    }

    /// <summary>A dedicated thread that runs posted work in order, like a window's dispatcher.</summary>
    private sealed class UiThread : IUiDispatcher, IDisposable
    {
        private readonly BlockingCollection<Action> _queue = [];
        private readonly Thread _thread;

        public UiThread()
        {
            _thread = new Thread(() =>
            {
                foreach (var action in _queue.GetConsumingEnumerable()) action();
            }) { IsBackground = true, Name = "test UI thread" };
            _thread.Start();
        }

        public bool IsCurrent => Thread.CurrentThread == _thread;

        public void Post(Action action) => _queue.Add(action);

        public Task<T> Run<T>(Func<T> func)
        {
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            Post(() =>
            {
                try { done.SetResult(func()); }
                catch (Exception ex) { done.SetException(ex); }
            });
            return done.Task;
        }

        public async Task Run(Func<Task> func) => await (await Run<Task>(func));

        /// <summary>Waits until everything posted so far has run.</summary>
        public Task Idle() => Run(() => 0);

        public void Dispose() => _queue.CompleteAdding();
    }
}
