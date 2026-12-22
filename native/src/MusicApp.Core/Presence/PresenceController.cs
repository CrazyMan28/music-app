using MusicApp.Core.Playback;
using MusicApp.Core.Settings;

namespace MusicApp.Core.Presence;

/// <summary>
/// Mirrors what is playing to Discord while <see cref="AppSettings.ShareOnDiscord"/> is on. Ported from
/// shared/src/commonMain/.../presence/DiscordPresenceController.kt (the PC has no account link, so the
/// setting alone decides). Turning the setting off clears the status and disconnects; stopping playback
/// clears it. At most one update per <see cref="DefaultMinInterval"/>, the changes in between folded
/// together. A fresh connection (Discord started later, or came back) re-sends the current song.
/// Every Discord call runs one at a time in the background inside a guard: Discord being missing or
/// broken never reaches the player, and the player never waits for Discord.
/// </summary>
public sealed class PresenceController : IAsyncDisposable
{
    public static readonly TimeSpan DefaultMinInterval = TimeSpan.FromSeconds(1);

    private readonly IPlaybackController _player;
    private readonly ISettingsStore _settings;
    private readonly IDiscordPresence _discord;
    private readonly TimeProvider _time;
    private readonly TimeSpan _minInterval;
    private readonly PresenceDecider _decider = new();
    private readonly Lock _gate = new();

    private Task _chain = Task.CompletedTask;
    private bool _started;
    private bool _disposed;
    private bool _share;
    private bool _updateQueued;
    private bool _wasConnected;
    private bool _lostSinceUpdate;
    /// <summary>Like Spotify, nothing is shown until the user has played something since launch (a resumed session starts paused).</summary>
    private volatile bool _hasPlayed;
    private DateTimeOffset _quietUntil = DateTimeOffset.MinValue;
    private ITimer? _timer;

    /// <param name="time">The clock for the rate limit (tests pass a fake one).</param>
    public PresenceController(IPlaybackController player, ISettingsStore settings, IDiscordPresence discord, TimeProvider? time = null, TimeSpan? minInterval = null)
    {
        _player = player;
        _settings = settings;
        _discord = discord;
        _time = time ?? TimeProvider.System;
        _minInterval = minInterval ?? DefaultMinInterval;
    }

    /// <summary>Discord's status, for the Settings screen.</summary>
    public DiscordStatus Status => _discord.Status;

    /// <summary>Starts following the player and the setting. Connects now when sharing is on.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_started || _disposed) return;
            _started = true;
            _share = _settings.Current.ShareOnDiscord;
        }
        _player.Changed += OnPlayerChanged;
        _settings.Changed += OnSettingsChanged;
        _discord.StatusChanged += OnStatusChanged;
        if (_share) Enqueue(() => _discord.ConnectAsync());
        Signal();
    }

    /// <summary>Completes when the queued Discord work is done (rate-limited updates still waiting are not included).</summary>
    public Task WhenIdleAsync()
    {
        lock (_gate) return _chain;
    }

    private void OnPlayerChanged(object? sender, EventArgs e)
    {
        // Noted here too: a short play between two rate-limited updates still counts.
        if (_player.Current is { IsPlaying: true }) _hasPlayed = true;
        Signal();
    }

    private void OnStatusChanged(object? sender, DiscordStatus status)
    {
        // A drop and a reconnect can both happen between two updates (or during a send): remember the drop,
        // or the update would think Discord still shows what it showed before.
        if (status.State != DiscordState.Connected)
        {
            lock (_gate) _lostSinceUpdate = true;
        }
        Signal();
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        lock (_gate)
        {
            if (_disposed || settings.ShareOnDiscord == _share) return;
            _share = settings.ShareOnDiscord;
        }
        if (settings.ShareOnDiscord)
        {
            Enqueue(() => _discord.ConnectAsync());
            Signal();
        }
        else
        {
            Enqueue(async () =>
            {
                _decider.Forget();
                try
                {
                    await _discord.ClearActivityAsync().ConfigureAwait(false);
                }
                finally
                {
                    await _discord.DisconnectAsync().ConfigureAwait(false);
                }
            });
        }
    }

    /// <summary>Something changed: update Discord now, or once the rate limit allows.</summary>
    private void Signal()
    {
        lock (_gate)
        {
            if (_disposed || !_started || _updateQueued || _timer is not null) return;
            var wait = _quietUntil - _time.GetUtcNow();
            if (wait > TimeSpan.Zero)
            {
                _timer = _time.CreateTimer(_ => OnQuietOver(), null, wait, Timeout.InfiniteTimeSpan);
                return;
            }
            _updateQueued = true;
        }
        Enqueue(UpdateAsync);
    }

    private void OnQuietOver()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
        }
        Signal();
    }

    private async Task UpdateAsync()
    {
        bool share;
        bool lost;
        lock (_gate)
        {
            _updateQueued = false;
            share = _share;
            lost = _lostSinceUpdate;
            _lostSinceUpdate = false;
        }
        var connected = _discord.Status.State == DiscordState.Connected;
        var fresh = connected && (!_wasConnected || lost);
        _wasConnected = connected;
        if (!connected) return;
        if (fresh) _decider.Forget(); // a fresh connection shows nothing yet

        var now = _time.GetUtcNow();
        if (now < _quietUntil)
        {
            Signal();
            return;
        }
        var current = _player.Current;
        if (current is { IsPlaying: true }) _hasPlayed = true;
        var desired = share && _hasPlayed ? PresenceMapper.Map(current, now) : null;
        var action = _decider.Next(desired);
        if (action is PresenceAction.Nothing) return;
        lock (_gate) _quietUntil = now + _minInterval;
        switch (action)
        {
            case PresenceAction.Show show:
                await _discord.SetActivityAsync(show.Activity).ConfigureAwait(false);
                break;
            case PresenceAction.Clear:
                await _discord.ClearActivityAsync().ConfigureAwait(false);
                break;
        }
        _decider.Applied(action);
    }

    /// <summary>Runs <paramref name="step"/> after everything queued before it; failures are swallowed.</summary>
    private void Enqueue(Func<Task> step)
    {
        lock (_gate)
        {
            if (_disposed) return;
            _chain = _chain.ContinueWith(_ => Guarded(step), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
        }
    }

    private static async Task Guarded(Func<Task> step)
    {
        try
        {
            await step().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Discord problems never reach the player; IDiscordPresence reports them in its status.
        }
    }

    /// <summary>Stops following. Does not dispose the <see cref="IDiscordPresence"/>, which the app owns.</summary>
    public async ValueTask DisposeAsync()
    {
        Task chain;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _timer?.Dispose();
            _timer = null;
            chain = _chain;
        }
        _player.Changed -= OnPlayerChanged;
        _settings.Changed -= OnSettingsChanged;
        _discord.StatusChanged -= OnStatusChanged;
        await chain.ConfigureAwait(false);
    }
}
