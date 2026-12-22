using MusicApp.Core.Playback;

namespace MusicApp.Linux.Platform;

/// <summary>What MPRIS can change on the player beyond the media buttons. <see cref="PlayerForMpris"/> adapts the engine's player.</summary>
public interface IMprisPlayer
{
    bool Shuffle { get; set; }
    RepeatMode Repeat { get; set; }
    double Volume { get; set; }
    void Seek(TimeSpan position);
    void Next();
}

public sealed class PlayerForMpris(IPlaybackController player) : IMprisPlayer
{
    public bool Shuffle { get => player.Shuffle; set => player.Shuffle = value; }
    public RepeatMode Repeat { get => player.Repeat; set => player.Repeat = value; }
    public double Volume { get => player.Volume; set => player.Volume = value; }
    public void Seek(TimeSpan position) => player.Seek(position);
    public void Next() => player.Next();
}
