using MusicApp.Core;
using MusicApp.Core.Library;
using MusicApp.Core.Online;
using MusicApp.Core.Playback;
using MusicApp.Core.Platform;
using MusicApp.Core.Presence;
using MusicApp.Core.Settings;

namespace MusicApp.Linux.Demo;

/// <summary>
/// <c>musicapp --demo</c>: the real UI on made-up data, for trying the app and for screenshots before
/// (or without) the engine. Nothing is read from or written to the real library; the "songs" are
/// short tones generated in a temp folder, and search and download are simulated.
/// </summary>
public static class DemoCore
{
    public static AppPaths CreatePaths() => new(Path.Combine(Path.GetTempPath(), $"musicapp-demo-{Environment.ProcessId}"));

    public static CoreServices Create(AppPaths paths, IAudioOutput audio, ISystemMediaControls media)
    {
        Directory.CreateDirectory(paths.MusicDirectory);
        var library = new DemoLibrary(paths.MusicDirectory);
        var settings = new DemoSettings();
        var player = new DemoPlayer(audio, media, settings);
        return new CoreServices
        {
            Paths = paths,
            Library = library,
            Settings = settings,
            Secrets = new DemoSecrets(),
            Search = new DemoSearch(),
            Downloads = new DemoDownloads(library),
            Player = player,
            Discord = new DemoDiscord(),
            StartupReport = new LibraryStartupReport(null, library.Count, 0, null),
        };
    }

    public static void Dispose(CoreServices core) => core.Player.Dispose();

    /// <summary>A sine tone as WAV, so playback in the demo is real.</summary>
    internal static string Tone(string dir, string id, int seconds, double hz)
    {
        var path = Path.Combine(dir, id + ".wav");
        if (File.Exists(path)) return path;
        const int rate = 8000;
        var samples = seconds * rate;
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8); w.Write(36 + samples * 2); w.Write("WAVEfmt "u8); w.Write(16);
        w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(samples * 2);
        for (var i = 0; i < samples; i++) w.Write((short)(Math.Sin(2 * Math.PI * hz * i / rate) * 3000 * Math.Min(1, (samples - i) / 2000.0)));
        return path;
    }
}

internal sealed class DemoLibrary : ILibraryStore
{
    private static readonly (string Title, string Artist, int Seconds)[] Seed =
    [
        ("Golden Hour", "Lumen Fields", 214), ("Paper Planes at Dawn", "The Quiet Arcade", 187),
        ("Neon Rain", "Kaito Mirage", 243), ("Slow Tide", "Harbor Lights", 301), ("Satellite Heart", "Nova Lane", 199),
        ("Wildflower Road", "Maple & Iron", 226), ("Midnight Train", "Echo Valley", 275), ("Glass Garden", "Ivy Sato", 168),
    ];

    private readonly object _gate = new();
    private readonly string _dir;
    private readonly List<Song> _songs = new();
    private readonly List<(Playlist P, List<long> Songs)> _playlists = new();
    private long _nextId = 1;

    public DemoLibrary(string dir)
    {
        _dir = dir;
        foreach (var (title, artist, seconds) in Seed)
        {
            var id = $"demo{_nextId}";
            _songs.Add(new Song(_nextId++, title, artist, id, Path.Combine(dir, id + ".wav"), seconds * 1000L, DateTimeOffset.Now, null));
        }
        _playlists.Add((new Playlist(_nextId++, Playlist.LikedName, DateTimeOffset.Now, 0), [1, 3]));
        _playlists.Add((new Playlist(_nextId++, "Road trip", DateTimeOffset.Now, 0), [2, 6, 7]));
    }

    public event EventHandler? Changed;
    public int Count => _songs.Count;
    internal string Directory => _dir;

    private Task<T> Locked<T>(Func<T> read) { lock (_gate) return Task.FromResult(read()); }

    private Task Write(Action change)
    {
        lock (_gate) change();
        Changed?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<Song>> GetSongsAsync(CancellationToken ct = default) => Locked<IReadOnlyList<Song>>(() => _songs.ToList());
    public Task<Song?> FindByVideoIdAsync(string videoId, CancellationToken ct = default) => Locked(() => _songs.FirstOrDefault(s => s.SourceVideoId == videoId));

    public async Task<Song> AddSongAsync(NewSong song, CancellationToken ct = default)
    {
        Song? added = null;
        await Write(() =>
        {
            added = _songs.FirstOrDefault(s => s.SourceVideoId == song.SourceVideoId)
                ?? new Song(_nextId++, song.Title, song.Artist, song.SourceVideoId, song.LocalPath, song.DurationMs, DateTimeOffset.Now, song.ThumbnailUrl);
            if (!_songs.Contains(added)) _songs.Add(added);
        });
        return added!;
    }

    public Task DeleteSongAsync(long songId, bool deleteFile, CancellationToken ct = default) => Write(() =>
    {
        _songs.RemoveAll(s => s.Id == songId);
        foreach (var p in _playlists) p.Songs.Remove(songId);
    });

    public Task<IReadOnlyList<Playlist>> GetPlaylistsAsync(CancellationToken ct = default) =>
        Locked<IReadOnlyList<Playlist>>(() => _playlists.Select(p => p.P with { SongCount = p.Songs.Count }).ToList());

    public Task<IReadOnlyList<Song>> GetPlaylistSongsAsync(long playlistId, CancellationToken ct = default) =>
        Locked<IReadOnlyList<Song>>(() => _playlists.First(p => p.P.Id == playlistId).Songs.Select(id => _songs.First(s => s.Id == id)).ToList());

    public async Task<Playlist> CreatePlaylistAsync(string name, CancellationToken ct = default)
    {
        var p = new Playlist(0, name, DateTimeOffset.Now, 0);
        await Write(() => { p = p with { Id = _nextId++ }; _playlists.Add((p, [])); });
        return p;
    }

    public Task RenamePlaylistAsync(long playlistId, string name, CancellationToken ct = default) => Write(() =>
    {
        var i = _playlists.FindIndex(p => p.P.Id == playlistId);
        _playlists[i] = (_playlists[i].P with { Name = name }, _playlists[i].Songs);
    });

    public Task DeletePlaylistAsync(long playlistId, CancellationToken ct = default) => Write(() => _playlists.RemoveAll(p => p.P.Id == playlistId));
    public Task AddToPlaylistAsync(long playlistId, long songId, CancellationToken ct = default) =>
        Write(() => { var l = _playlists.First(p => p.P.Id == playlistId).Songs; if (!l.Contains(songId)) l.Add(songId); });
    public Task RemoveFromPlaylistAsync(long playlistId, long songId, CancellationToken ct = default) => Write(() => _playlists.First(p => p.P.Id == playlistId).Songs.Remove(songId));
    public Task<bool> IsLikedAsync(long songId, CancellationToken ct = default) => Locked(() => _playlists.Any(p => p.P.IsLiked && p.Songs.Contains(songId)));

    public async Task<bool> ToggleLikeAsync(long songId, CancellationToken ct = default)
    {
        var liked = false;
        await Write(() =>
        {
            var l = _playlists.First(p => p.P.IsLiked).Songs;
            liked = !l.Remove(songId);
            if (liked) l.Add(songId);
        });
        return liked;
    }
}

internal sealed class DemoSettings : ISettingsStore
{
    public event EventHandler<AppSettings>? Changed;
    public AppSettings Current { get; private set; } = new();

    public void Update(Func<AppSettings, AppSettings> change)
    {
        Current = change(Current);
        Changed?.Invoke(this, Current);
    }
}

internal sealed class DemoSecrets : ISecretStore
{
    private readonly Dictionary<string, string> _values = new();
    public string? Get(string name) => _values.GetValueOrDefault(name);
    public void Set(string name, string? value) { if (value is null) _values.Remove(name); else _values[name] = value; }
}

internal sealed class DemoSearch : IMusicSearch
{
    public async Task<IReadOnlyList<SearchResult>> SearchAsync(string query, CancellationToken ct = default)
    {
        await Task.Delay(400, ct);
        return Enumerable.Range(1, 8)
            .Select(i => new SearchResult($"search-{query.GetHashCode():x}-{i}", $"{query} ({(i == 1 ? "Official Audio" : $"Live {i}")})", $"Demo Artist {i}", TimeSpan.FromSeconds(150 + i * 17), null))
            .ToList();
    }
}

internal sealed class DemoDownloads(DemoLibrary library) : IDownloadService
{
    private readonly Dictionary<string, DownloadProgress> _active = new();
    public event EventHandler<DownloadProgress>? ProgressChanged;
    public IReadOnlyList<DownloadProgress> Active { get { lock (_active) return _active.Values.ToList(); } }

    public async Task<Song> DownloadAsync(SearchResult result, long? addToPlaylistId = null, CancellationToken ct = default)
    {
        for (var i = 0; i <= 10; i++)
        {
            Report(new DownloadProgress(result.VideoId, result.Title, DownloadState.Downloading, i / 10.0, null));
            await Task.Delay(150, ct);
        }
        var path = DemoCore.Tone(library.Directory, result.VideoId, 20, 523);
        var song = await library.AddSongAsync(new NewSong(result.Title, result.Artist, result.VideoId, path, (long)(result.Duration ?? TimeSpan.Zero).TotalMilliseconds, null), ct);
        if (addToPlaylistId is { } id) await library.AddToPlaylistAsync(id, song.Id, ct);
        Report(new DownloadProgress(result.VideoId, result.Title, DownloadState.Done, 1, null));
        return song;
    }

    private void Report(DownloadProgress p)
    {
        lock (_active)
        {
            if (p.State is DownloadState.Downloading or DownloadState.Queued) _active[p.VideoId] = p;
            else _active.Remove(p.VideoId);
        }
        ProgressChanged?.Invoke(this, p);
    }
}

/// <summary>A bare-bones queue over the real audio output; the engine's controller replaces it.</summary>
internal sealed class DemoPlayer : IPlaybackController
{
    private readonly IAudioOutput _audio;
    private readonly ISystemMediaControls _media;
    private readonly DemoSettings _settings;
    private List<Song> _queue = new();
    private int _index = -1;
    private bool _playing;

    public DemoPlayer(IAudioOutput audio, ISystemMediaControls media, DemoSettings settings)
    {
        (_audio, _media, _settings) = (audio, media, settings);
        _audio.Volume = settings.Current.Volume;
        _audio.Ended += (_, _) => { if (Repeat == RepeatMode.One) Load(_index); else Next(); };
        _audio.Failed += (_, e) => App.AppLog.Warn($"Demo playback failed: {e}");
        _media.ButtonPressed += (_, b) =>
        {
            switch (b)
            {
                case MediaButton.Play: Play(); break;
                case MediaButton.Pause: Pause(); break;
                case MediaButton.PlayPause: TogglePlayPause(); break;
                case MediaButton.Next: Next(); break;
                case MediaButton.Previous: Previous(); break;
                case MediaButton.Stop: Stop(); break;
            }
        };
    }

    public event EventHandler? Changed;
    public NowPlaying? Current => _index >= 0 && _index < _queue.Count ? new NowPlaying(_queue[_index], _playing, _audio.Position, _audio.Duration) : null;
    public IReadOnlyList<Song> Queue => _queue;
    public int QueueIndex => _index;
    public bool Shuffle { get => _settings.Current.Shuffle; set { _settings.Update(s => s with { Shuffle = value }); Notify(); } }
    public RepeatMode Repeat { get => _settings.Current.Repeat; set { _settings.Update(s => s with { Repeat = value }); Notify(); } }
    public double Volume { get => _audio.Volume; set { _audio.Volume = value; _settings.Update(s => s with { Volume = value }); Notify(); } }

    public void PlayQueue(IReadOnlyList<Song> songs, int startIndex) { _queue = songs.ToList(); Load(startIndex); }
    public void PlayNext(Song song) { _queue.Insert(Math.Max(0, _index + 1), song); if (_index < 0) Load(0); else Notify(); }
    public void AddToQueue(Song song) { _queue.Add(song); if (_index < 0) Load(0); else Notify(); }
    public void TogglePlayPause() { if (_playing) Pause(); else Play(); }
    public void Play() { if (Current is null) return; _audio.Play(); _playing = true; Notify(); }
    public void Pause() { _audio.Pause(); _playing = false; Notify(); }
    public void Previous() { if (_audio.Position > TimeSpan.FromSeconds(3) || _index <= 0) { _audio.Seek(TimeSpan.Zero); Notify(); } else Load(_index - 1); }
    public void Next()
    {
        if (_queue.Count == 0) return;
        if (Shuffle) Load(Random.Shared.Next(_queue.Count));
        else if (_index + 1 < _queue.Count) Load(_index + 1);
        else if (Repeat == RepeatMode.All) Load(0);
        else Stop();
    }
    public void Seek(TimeSpan position) { _audio.Seek(position); Notify(); }
    public void Stop() { _audio.Pause(); _audio.Seek(TimeSpan.Zero); _playing = false; Notify(); }
    public void Dispose() { }

    private void Load(int index)
    {
        if (index < 0 || index >= _queue.Count) return;
        _index = index;
        var song = _queue[index];
        var file = File.Exists(song.LocalPath) ? song.LocalPath
            : DemoCore.Tone(Path.GetDirectoryName(song.LocalPath)!, song.SourceVideoId, 30, 330 + 40 * (song.Id % 8));
        _audio.Open(file);
        _audio.Play();
        _playing = true;
        Notify();
    }

    private void Notify()
    {
        _media.Update(Current);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

internal sealed class DemoDiscord : IDiscordPresence
{
    public event EventHandler<DiscordStatus>? StatusChanged;
    public DiscordStatus Status { get; private set; } = new(DiscordState.Off);

    public async Task ConnectAsync(CancellationToken ct = default)
    {
        Set(new DiscordStatus(DiscordState.Connecting));
        await Task.Delay(800, ct);
        Set(Directory.Exists(Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") ?? "/nonexistent") &&
            Directory.EnumerateFileSystemEntries(Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR")!, "discord-ipc-*").Any()
            ? new DiscordStatus(DiscordState.Connected, "demo-user")
            : new DiscordStatus(DiscordState.DiscordNotRunning));
    }

    public Task SetActivityAsync(ListeningActivity activity, CancellationToken ct = default) => Task.CompletedTask;
    public Task ClearActivityAsync(CancellationToken ct = default) => Task.CompletedTask;
    public Task DisconnectAsync() { Set(new DiscordStatus(DiscordState.Off)); return Task.CompletedTask; }
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private void Set(DiscordStatus s) { Status = s; StatusChanged?.Invoke(this, s); }
}
