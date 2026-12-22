namespace MusicApp.Core.Playback;

/// <summary>What a keyboard shortcut does. Player actions run in <see cref="PlayerShortcuts"/>; the rest go to the app.</summary>
public enum ShortcutAction
{
    PlayPause, Next, Previous, SeekForward10, SeekBack10, VolumeUp, VolumeDown, Mute,
    ToggleShuffle, CycleRepeat,
    /// <summary>App actions: <see cref="PlayerShortcuts.AppActionRequested"/>.</summary>
    LikeCurrent, Search, ToggleMiniPlayer, Library, Settings,
}

/// <summary>Ctrl is Control on Windows and Linux.</summary>
[Flags]
public enum KeyModifiers { None = 0, Ctrl = 1, Shift = 2, Alt = 4 }

/// <summary>The keys shortcuts use, independent of WinUI's VirtualKey and GDK's keyvals (the apps map them).</summary>
public enum ShortcutKey
{
    Space, Left, Right, Up, Down, Comma,
    A, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z,
    D0, D1, D2, D3, D4, D5, D6, D7, D8, D9,
}

/// <summary>A key with modifiers, written like menus show it: "Ctrl+Right", "Alt+Shift+B", "Space".</summary>
public readonly record struct KeyChord(ShortcutKey Key, KeyModifiers Modifiers)
{
    /// <summary>Has Ctrl or Alt: not a key that types or that a focused button, switch or slider uses alone.</summary>
    public bool HasCommandModifier => (Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt)) != 0;

    /// <summary>
    /// Whether the app may take this chord while a text box has focus. Not a key without Ctrl or Alt (Space, M,
    /// Shift+M type text), not an arrow with any modifier (Ctrl+Left/Right jump words, Ctrl+Shift+Down selects),
    /// not Ctrl+A/C/V/X/Y/Z (select all, copy, paste, cut, redo, undo), and not Ctrl+Alt (AltGr, which types
    /// characters on many keyboards). App chords such as Ctrl+F, Ctrl+K, Ctrl+M, Ctrl+, and Alt+Shift+… still work.
    /// </summary>
    public bool WorksWhileTyping =>
        HasCommandModifier
        && Key is not (ShortcutKey.Left or ShortcutKey.Right or ShortcutKey.Up or ShortcutKey.Down)
        && (Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt)) != (KeyModifiers.Ctrl | KeyModifiers.Alt)
        && !(Modifiers.HasFlag(KeyModifiers.Ctrl) && Key is ShortcutKey.A or ShortcutKey.C or ShortcutKey.V or ShortcutKey.X or ShortcutKey.Y or ShortcutKey.Z);

    public override string ToString()
    {
        var parts = new List<string>(4);
        if (Modifiers.HasFlag(KeyModifiers.Ctrl)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(KeyModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(KeyModifiers.Shift)) parts.Add("Shift");
        parts.Add(KeyName(Key));
        return string.Join('+', parts);
    }

    public static bool TryParse(string? text, out KeyChord chord)
    {
        chord = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        // "Ctrl+," ends in the separator itself.
        var keyPart = text.EndsWith("++", StringComparison.Ordinal) ? "+" : text[(text.LastIndexOf('+') + 1)..];
        var modsPart = text[..^keyPart.Length].TrimEnd('+');
        var mods = KeyModifiers.None;
        foreach (var m in modsPart.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (m.ToUpperInvariant())
            {
                case "CTRL" or "CONTROL": mods |= KeyModifiers.Ctrl; break;
                case "SHIFT": mods |= KeyModifiers.Shift; break;
                case "ALT": mods |= KeyModifiers.Alt; break;
                default: return false;
            }
        }
        if (!TryKey(keyPart.Trim(), out var key)) return false;
        chord = new KeyChord(key, mods);
        return true;
    }

    private static string KeyName(ShortcutKey key) => key switch
    {
        ShortcutKey.Comma => ",",
        >= ShortcutKey.D0 and <= ShortcutKey.D9 => ((int)(key - ShortcutKey.D0)).ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => key.ToString(),
    };

    private static bool TryKey(string name, out ShortcutKey key)
    {
        key = default;
        if (name == ",") { key = ShortcutKey.Comma; return true; }
        if (name.Length == 1 && char.IsAsciiDigit(name[0])) { key = ShortcutKey.D0 + (name[0] - '0'); return true; }
        if (name.Length == 1 && char.IsAsciiLetter(name[0])) { key = ShortcutKey.A + (char.ToUpperInvariant(name[0]) - 'A'); return true; }
        return name.Length > 1 && !name.StartsWith('D') && Enum.TryParse(name, ignoreCase: true, out key) && Enum.IsDefined(key);
    }
}

public sealed record ShortcutBinding(ShortcutAction Action, KeyChord Chord);

/// <summary>
/// Which keys run which <see cref="ShortcutAction"/>. Immutable; <see cref="Default"/> follows Spotify's
/// desktop keys where it has one (Space, Ctrl+Left/Right, Shift+Left/Right, Ctrl+Up/Down, Ctrl+S, Ctrl+R,
/// Alt+Shift+B to like, Ctrl+K, Alt+Shift+0, Ctrl+,). Ctrl+L is left free: it is "go to address/search" in
/// most apps, so like uses Spotify's Alt+Shift+B.
/// </summary>
public sealed class ShortcutMap
{
    private static KeyChord C(ShortcutKey k, KeyModifiers m = KeyModifiers.None) => new(k, m);
    private const KeyModifiers Ctrl = KeyModifiers.Ctrl, Shift = KeyModifiers.Shift, Alt = KeyModifiers.Alt;

    public static ShortcutMap Default { get; } = new([
        new(ShortcutAction.PlayPause, C(ShortcutKey.Space)),
        new(ShortcutAction.Next, C(ShortcutKey.Right, Ctrl)),
        new(ShortcutAction.Previous, C(ShortcutKey.Left, Ctrl)),
        new(ShortcutAction.SeekForward10, C(ShortcutKey.Right, Shift)),
        new(ShortcutAction.SeekBack10, C(ShortcutKey.Left, Shift)),
        new(ShortcutAction.VolumeUp, C(ShortcutKey.Up, Ctrl)),
        new(ShortcutAction.VolumeDown, C(ShortcutKey.Down, Ctrl)),
        new(ShortcutAction.Mute, C(ShortcutKey.M)),
        new(ShortcutAction.Mute, C(ShortcutKey.Down, Ctrl | Shift)),
        new(ShortcutAction.ToggleShuffle, C(ShortcutKey.S, Ctrl)),
        new(ShortcutAction.CycleRepeat, C(ShortcutKey.R, Ctrl)),
        new(ShortcutAction.LikeCurrent, C(ShortcutKey.B, Alt | Shift)),
        new(ShortcutAction.Search, C(ShortcutKey.F, Ctrl)),
        new(ShortcutAction.Search, C(ShortcutKey.K, Ctrl)),
        new(ShortcutAction.ToggleMiniPlayer, C(ShortcutKey.M, Ctrl)),
        new(ShortcutAction.Library, C(ShortcutKey.D0, Alt | Shift)),
        new(ShortcutAction.Settings, C(ShortcutKey.Comma, Ctrl)),
    ]);

    private readonly IReadOnlyList<ShortcutBinding> _bindings;

    public ShortcutMap(IEnumerable<ShortcutBinding> bindings)
    {
        // One action per key: a later binding of the same key wins.
        var list = new List<ShortcutBinding>();
        foreach (var b in bindings)
        {
            list.RemoveAll(x => x.Chord == b.Chord);
            list.Add(b);
        }
        _bindings = list;
    }

    public IReadOnlyList<ShortcutBinding> Bindings => _bindings;

    public ShortcutAction? Find(KeyChord chord)
    {
        foreach (var b in _bindings) if (b.Chord == chord) return b.Action;
        return null;
    }

    public IReadOnlyList<KeyChord> ChordsFor(ShortcutAction action) => _bindings.Where(b => b.Action == action).Select(b => b.Chord).ToList();

    /// <summary>A copy where <paramref name="action"/> has only <paramref name="chord"/>, taken from whatever had it.</summary>
    public ShortcutMap Rebind(ShortcutAction action, KeyChord chord) =>
        new(_bindings.Where(b => b.Action != action && b.Chord != chord).Append(new ShortcutBinding(action, chord)));
}

/// <summary>
/// Runs shortcut actions on the player; the app actions (like, search, mini player, library, settings) are
/// raised as <see cref="AppActionRequested"/>. The apps turn a native key event into a <see cref="KeyChord"/>
/// and call <see cref="Handle"/>.
/// </summary>
public sealed class PlayerShortcuts(IPlaybackController player, ShortcutMap? map = null)
{
    public static readonly TimeSpan SeekStep = TimeSpan.FromSeconds(10);
    public const double VolumeStep = 0.1;
    /// <summary>Unmuting when the volume was already zero.</summary>
    public const double UnmuteVolume = 0.5;

    private readonly Lock _gate = new();
    private double? _beforeMute;

    /// <summary>An action the app carries out (it has the window, the library, the liked playlist).</summary>
    public event EventHandler<ShortcutAction>? AppActionRequested;

    public ShortcutMap Map { get; set; } = map ?? ShortcutMap.Default;

    /// <summary>Runs the action bound to <paramref name="chord"/>. With <paramref name="typing"/> (a text box has focus) plain keys are left alone.</summary>
    /// <returns>True when the key was used (the app should mark the key event handled).</returns>
    public bool Handle(KeyChord chord, bool typing = false)
    {
        if (typing && !chord.WorksWhileTyping) return false;
        return Map.Find(chord) is { } action && Execute(action);
    }

    public bool Execute(ShortcutAction action)
    {
        switch (action)
        {
            case ShortcutAction.PlayPause: player.TogglePlayPause(); return true;
            case ShortcutAction.Next: player.Next(); return true;
            case ShortcutAction.Previous: player.Previous(); return true;
            case ShortcutAction.SeekForward10: SeekBy(SeekStep); return true;
            case ShortcutAction.SeekBack10: SeekBy(-SeekStep); return true;
            case ShortcutAction.VolumeUp: StepVolume(+VolumeStep); return true;
            case ShortcutAction.VolumeDown: StepVolume(-VolumeStep); return true;
            case ShortcutAction.Mute: ToggleMute(); return true;
            case ShortcutAction.ToggleShuffle: player.Shuffle = !player.Shuffle; return true;
            case ShortcutAction.CycleRepeat:
                player.Repeat = player.Repeat switch { RepeatMode.Off => RepeatMode.All, RepeatMode.All => RepeatMode.One, _ => RepeatMode.Off };
                return true;
            default:
                var handler = AppActionRequested;
                if (handler is null) return false;
                handler(this, action);
                return true;
        }
    }

    private void SeekBy(TimeSpan delta)
    {
        if (player.Current is not { } now) return;
        var target = now.Position + delta;
        if (target < TimeSpan.Zero) target = TimeSpan.Zero;
        if (now.Duration > TimeSpan.Zero && target > now.Duration) target = now.Duration;
        player.Seek(target);
    }

    private void StepVolume(double step)
    {
        lock (_gate) _beforeMute = null;
        player.Volume = Math.Clamp(Math.Round(player.Volume + step, 2), 0, 1);
    }

    private void ToggleMute()
    {
        double next;
        lock (_gate)
        {
            var volume = player.Volume;
            if (volume > 0)
            {
                _beforeMute = volume;
                next = 0;
            }
            else
            {
                next = _beforeMute is > 0 ? _beforeMute.Value : UnmuteVolume;
                _beforeMute = null;
            }
        }
        player.Volume = next;
    }
}
