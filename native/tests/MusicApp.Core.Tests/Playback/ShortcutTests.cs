using MusicApp.Core.Library;
using MusicApp.Core.Playback;
using MusicApp.Core.Settings;
using MusicApp.Core.Tests.Fakes;
using static MusicApp.Core.Playback.KeyModifiers;

namespace MusicApp.Core.Tests.Playback;

/// <summary>Keyboard shortcuts: Spotify-like default keys, and what each action does to the player.</summary>
public sealed class ShortcutTests : IDisposable
{
    private static Song S(int i) => new(i, $"Song {i}", "Artist", $"vid{i}", $"/music/vid{i}.m4a", 180_000, DateTimeOffset.UnixEpoch, null);

    private readonly FakeAudioOutput _audio = new();
    private readonly PlaybackController _player;
    private readonly PlayerShortcuts _shortcuts;
    private readonly List<ShortcutAction> _forwarded = [];

    public ShortcutTests()
    {
        _player = new PlaybackController(_audio, new FakeMediaControls(), new FakeSettingsStore(new AppSettings { Volume = 0.5 }), new Random(1));
        _shortcuts = new PlayerShortcuts(_player);
        _shortcuts.AppActionRequested += (_, a) => _forwarded.Add(a);
        _player.PlayQueue([S(1), S(2), S(3)], 1);
    }

    public void Dispose() => _player.Dispose();

    private static KeyChord K(ShortcutKey key, KeyModifiers mods = None) => new(key, mods);

    [Theory]
    [InlineData(ShortcutAction.PlayPause, ShortcutKey.Space, None)]
    [InlineData(ShortcutAction.Next, ShortcutKey.Right, Ctrl)]
    [InlineData(ShortcutAction.Previous, ShortcutKey.Left, Ctrl)]
    [InlineData(ShortcutAction.SeekForward10, ShortcutKey.Right, Shift)]
    [InlineData(ShortcutAction.SeekBack10, ShortcutKey.Left, Shift)]
    [InlineData(ShortcutAction.VolumeUp, ShortcutKey.Up, Ctrl)]
    [InlineData(ShortcutAction.VolumeDown, ShortcutKey.Down, Ctrl)]
    [InlineData(ShortcutAction.Mute, ShortcutKey.M, None)]
    [InlineData(ShortcutAction.Mute, ShortcutKey.Down, Ctrl | Shift)]
    [InlineData(ShortcutAction.ToggleShuffle, ShortcutKey.S, Ctrl)]
    [InlineData(ShortcutAction.CycleRepeat, ShortcutKey.R, Ctrl)]
    [InlineData(ShortcutAction.LikeCurrent, ShortcutKey.B, Alt | Shift)]
    [InlineData(ShortcutAction.Search, ShortcutKey.F, Ctrl)]
    [InlineData(ShortcutAction.Search, ShortcutKey.K, Ctrl)]
    [InlineData(ShortcutAction.ToggleMiniPlayer, ShortcutKey.M, Ctrl)]
    [InlineData(ShortcutAction.Library, ShortcutKey.D0, Alt | Shift)]
    [InlineData(ShortcutAction.Settings, ShortcutKey.Comma, Ctrl)]
    public void DefaultKeys(ShortcutAction action, ShortcutKey key, KeyModifiers mods)
    {
        Assert.Equal(action, ShortcutMap.Default.Find(K(key, mods)));
        Assert.Contains(K(key, mods), ShortcutMap.Default.ChordsFor(action));
    }

    [Fact]
    public void EveryActionHasAKeyAndNoKeyIsUsedTwice()
    {
        var all = ShortcutMap.Default.Bindings;
        Assert.Equal(all.Count, all.Select(b => b.Chord).Distinct().Count());
        foreach (var action in Enum.GetValues<ShortcutAction>()) Assert.NotEmpty(ShortcutMap.Default.ChordsFor(action));
    }

    [Fact]
    public void AnUnboundKeyIsNothing() => Assert.Null(ShortcutMap.Default.Find(K(ShortcutKey.Q, Ctrl)));

    [Fact]
    public void PlainKeysMustNotFireWhileTyping()
    {
        Assert.False(K(ShortcutKey.Space).WorksWhileTyping);
        Assert.False(K(ShortcutKey.M, Shift).WorksWhileTyping);
        Assert.True(K(ShortcutKey.F, Ctrl).WorksWhileTyping);
        Assert.True(K(ShortcutKey.B, Alt | Shift).WorksWhileTyping);
    }

    [Theory]
    [InlineData(ShortcutKey.Left, KeyModifiers.Ctrl)]   // word left
    [InlineData(ShortcutKey.Right, KeyModifiers.Ctrl)]  // word right
    [InlineData(ShortcutKey.Up, KeyModifiers.Ctrl)]     // paragraph up
    [InlineData(ShortcutKey.Down, KeyModifiers.Ctrl)]
    [InlineData(ShortcutKey.Down, KeyModifiers.Ctrl | KeyModifiers.Shift)] // select to paragraph end
    [InlineData(ShortcutKey.Left, KeyModifiers.Ctrl | KeyModifiers.Shift)]
    [InlineData(ShortcutKey.Left, KeyModifiers.Alt)]
    [InlineData(ShortcutKey.A, KeyModifiers.Ctrl)]
    [InlineData(ShortcutKey.C, KeyModifiers.Ctrl)]
    [InlineData(ShortcutKey.V, KeyModifiers.Ctrl)]
    [InlineData(ShortcutKey.X, KeyModifiers.Ctrl)]
    [InlineData(ShortcutKey.Z, KeyModifiers.Ctrl)]
    [InlineData(ShortcutKey.Z, KeyModifiers.Ctrl | KeyModifiers.Shift)] // redo
    [InlineData(ShortcutKey.Y, KeyModifiers.Ctrl)]
    [InlineData(ShortcutKey.Q, KeyModifiers.Ctrl | KeyModifiers.Alt)]   // AltGr+Q types @ on a German keyboard
    public void TextEditingChordsStayWithATextBox(ShortcutKey key, KeyModifiers modifiers) =>
        Assert.False(K(key, modifiers).WorksWhileTyping, $"{K(key, modifiers)} edits text");

    [Theory]
    [InlineData(ShortcutKey.F, KeyModifiers.Ctrl)]
    [InlineData(ShortcutKey.K, KeyModifiers.Ctrl)]
    [InlineData(ShortcutKey.M, KeyModifiers.Ctrl)]
    [InlineData(ShortcutKey.Comma, KeyModifiers.Ctrl)]
    [InlineData(ShortcutKey.B, KeyModifiers.Alt | KeyModifiers.Shift)]
    [InlineData(ShortcutKey.D0, KeyModifiers.Alt | KeyModifiers.Shift)]
    public void AppChordsWorkWhileTyping(ShortcutKey key, KeyModifiers modifiers) =>
        Assert.True(K(key, modifiers).WorksWhileTyping);

    [Fact]
    public void WhileTypingCtrlArrowsAreLeftToTheTextBox()
    {
        Assert.False(_shortcuts.Handle(K(ShortcutKey.Right, Ctrl), typing: true));
        Assert.False(_shortcuts.Handle(K(ShortcutKey.Down, Ctrl | KeyModifiers.Shift), typing: true));
        Assert.Equal(S(2), _player.Current!.Song);
    }

    [Fact]
    public void RebindingMovesTheKeyFromWhereItWas()
    {
        var map = ShortcutMap.Default.Rebind(ShortcutAction.LikeCurrent, K(ShortcutKey.S, Ctrl));
        Assert.Equal(ShortcutAction.LikeCurrent, map.Find(K(ShortcutKey.S, Ctrl)));
        Assert.Equal([K(ShortcutKey.S, Ctrl)], map.ChordsFor(ShortcutAction.LikeCurrent));
        Assert.Empty(map.ChordsFor(ShortcutAction.ToggleShuffle));
        Assert.Equal(ShortcutAction.ToggleShuffle, ShortcutMap.Default.Find(K(ShortcutKey.S, Ctrl))); // the default is untouched
    }

    [Theory]
    [InlineData("Ctrl+Right", ShortcutKey.Right, Ctrl)]
    [InlineData("Alt+Shift+B", ShortcutKey.B, Alt | Shift)]
    [InlineData("Space", ShortcutKey.Space, None)]
    [InlineData("Ctrl+,", ShortcutKey.Comma, Ctrl)]
    [InlineData("Alt+Shift+0", ShortcutKey.D0, Alt | Shift)]
    public void ChordsReadAndPrintTheWayMenusShowThem(string text, ShortcutKey key, KeyModifiers mods)
    {
        Assert.Equal(text, K(key, mods).ToString());
        Assert.True(KeyChord.TryParse(text, out var parsed));
        Assert.Equal(K(key, mods), parsed);
    }

    [Fact]
    public void GarbageDoesNotParse() => Assert.False(KeyChord.TryParse("Ctrl+Banana", out _));

    [Fact]
    public void PlayPauseToggles()
    {
        Assert.True(_shortcuts.Execute(ShortcutAction.PlayPause));
        Assert.False(_player.Current!.IsPlaying);
        _shortcuts.Execute(ShortcutAction.PlayPause);
        Assert.True(_player.Current!.IsPlaying);
    }

    [Fact]
    public void NextAndPrevious()
    {
        _shortcuts.Execute(ShortcutAction.Next);
        Assert.Equal(S(3), _player.Current!.Song);
        _shortcuts.Execute(ShortcutAction.Previous);
        Assert.Equal(S(2), _player.Current!.Song);
    }

    [Fact]
    public void SeekingTenSecondsStaysInsideTheSong()
    {
        _audio.Position = TimeSpan.FromSeconds(30);
        _shortcuts.Execute(ShortcutAction.SeekForward10);
        Assert.Equal(TimeSpan.FromSeconds(40), _audio.Position);
        _shortcuts.Execute(ShortcutAction.SeekBack10);
        _shortcuts.Execute(ShortcutAction.SeekBack10);
        Assert.Equal(TimeSpan.FromSeconds(20), _audio.Position);
        _audio.Position = TimeSpan.FromSeconds(4);
        _shortcuts.Execute(ShortcutAction.SeekBack10);
        Assert.Equal(TimeSpan.Zero, _audio.Position);
        _audio.Position = TimeSpan.FromSeconds(175);
        _shortcuts.Execute(ShortcutAction.SeekForward10);
        Assert.Equal(TimeSpan.FromSeconds(180), _audio.Position);
    }

    [Fact]
    public void VolumeStepsByTenPercent()
    {
        _shortcuts.Execute(ShortcutAction.VolumeUp);
        Assert.Equal(0.6, _player.Volume, 6);
        for (var i = 0; i < 10; i++) _shortcuts.Execute(ShortcutAction.VolumeUp);
        Assert.Equal(1.0, _player.Volume, 6);
        _shortcuts.Execute(ShortcutAction.VolumeDown);
        Assert.Equal(0.9, _player.Volume, 6);
        for (var i = 0; i < 20; i++) _shortcuts.Execute(ShortcutAction.VolumeDown);
        Assert.Equal(0.0, _player.Volume, 6);
    }

    [Fact]
    public void MuteRemembersTheVolume()
    {
        _shortcuts.Execute(ShortcutAction.Mute);
        Assert.Equal(0.0, _player.Volume);
        _shortcuts.Execute(ShortcutAction.Mute);
        Assert.Equal(0.5, _player.Volume, 6);
        _player.Volume = 0;
        _shortcuts.Execute(ShortcutAction.Mute); // at zero with nothing remembered: a sensible volume
        Assert.Equal(PlayerShortcuts.UnmuteVolume, _player.Volume, 6);
    }

    [Fact]
    public void ThePlayerKeepsTheMuteMemoryForEveryCaller()
    {
        _player.Volume = 0.7;
        _player.ToggleMute();
        Assert.Equal(0.0, _player.Volume);
        _shortcuts.Execute(ShortcutAction.Mute); // another caller unmutes: back to 0.7, not a default
        Assert.Equal(0.7, _player.Volume, 6);

        _shortcuts.Execute(ShortcutAction.Mute);
        _player.Volume = 0.3; // moved by hand meanwhile: that is the volume now
        _player.ToggleMute();
        _player.ToggleMute();
        Assert.Equal(0.3, _player.Volume, 6);
    }

    [Fact]
    public void ShuffleTogglesAndRepeatCyclesOffAllOne()
    {
        _shortcuts.Execute(ShortcutAction.ToggleShuffle);
        Assert.True(_player.Shuffle);
        _shortcuts.Execute(ShortcutAction.ToggleShuffle);
        Assert.False(_player.Shuffle);
        _shortcuts.Execute(ShortcutAction.CycleRepeat);
        Assert.Equal(RepeatMode.All, _player.Repeat);
        _shortcuts.Execute(ShortcutAction.CycleRepeat);
        Assert.Equal(RepeatMode.One, _player.Repeat);
        _shortcuts.Execute(ShortcutAction.CycleRepeat);
        Assert.Equal(RepeatMode.Off, _player.Repeat);
    }

    [Theory]
    [InlineData(ShortcutAction.LikeCurrent)]
    [InlineData(ShortcutAction.Search)]
    [InlineData(ShortcutAction.ToggleMiniPlayer)]
    [InlineData(ShortcutAction.Library)]
    [InlineData(ShortcutAction.Settings)]
    public void AppActionsGoToTheApp(ShortcutAction action)
    {
        Assert.True(_shortcuts.Execute(action));
        Assert.Equal([action], _forwarded);
    }

    [Fact]
    public void AnAppActionNobodyHandlesIsNotHandled() =>
        Assert.False(new PlayerShortcuts(_player).Execute(ShortcutAction.Search));

    [Fact]
    public void PlayerActionsWithNothingLoadedAreHarmless()
    {
        _player.Stop();
        foreach (var action in new[] { ShortcutAction.PlayPause, ShortcutAction.Next, ShortcutAction.SeekForward10, ShortcutAction.SeekBack10 })
            _shortcuts.Execute(action);
        Assert.Null(_player.Current);
    }

    [Fact]
    public void AKeyRunsItsAction()
    {
        Assert.True(_shortcuts.Handle(K(ShortcutKey.Right, Ctrl)));
        Assert.Equal(S(3), _player.Current!.Song);
        Assert.False(_shortcuts.Handle(K(ShortcutKey.Q, Ctrl)));
        Assert.False(_shortcuts.Handle(K(ShortcutKey.Space), typing: true)); // a space in the search box
        Assert.True(_player.Current!.IsPlaying);
        Assert.True(_shortcuts.Handle(K(ShortcutKey.Space)));
        Assert.False(_player.Current!.IsPlaying);
    }
}
