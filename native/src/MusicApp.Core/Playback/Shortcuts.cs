namespace MusicApp.Core.Playback;

public enum ShortcutAction
{
    PlayPause, Next, Previous, SeekForward10, SeekBack10, VolumeUp, VolumeDown, Mute,
    ToggleShuffle, CycleRepeat, LikeCurrent, Search, ToggleMiniPlayer, Library, Settings,
}

[Flags]
public enum KeyModifiers { None = 0, Ctrl = 1, Shift = 2, Alt = 4 }

public enum ShortcutKey
{
    Space, Left, Right, Up, Down, Comma,
    A, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z,
    D0, D1, D2, D3, D4, D5, D6, D7, D8, D9,
}

public readonly record struct KeyChord(ShortcutKey Key, KeyModifiers Modifiers)
{
    public bool WorksWhileTyping => false;
    public static bool TryParse(string text, out KeyChord chord) { chord = default; return false; }
}

public sealed record ShortcutBinding(ShortcutAction Action, KeyChord Chord);

public sealed class ShortcutMap
{
    public static ShortcutMap Default { get; } = new();
    public IReadOnlyList<ShortcutBinding> Bindings => [];
    public ShortcutAction? Find(KeyChord chord) => null;
    public IReadOnlyList<KeyChord> ChordsFor(ShortcutAction action) => [];
    public ShortcutMap Rebind(ShortcutAction action, KeyChord chord) => this;
}

public sealed class PlayerShortcuts(IPlaybackController player)
{
    public const double UnmuteVolume = 0.5;
    public event EventHandler<ShortcutAction>? AppActionRequested;
    public IPlaybackController Player { get; } = player;
    public bool Execute(ShortcutAction action) { AppActionRequested?.Invoke(this, action); return false; }
    public bool Handle(KeyChord chord, bool typing = false) => false;
}
